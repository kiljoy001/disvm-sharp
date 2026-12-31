namespace DisVM;

/// <summary>
/// Interpreter core. Instruction semantics follow purgatorio-64/libinterp/xec.c
/// (arithmetic/load/store: lines 37-137; branches: 90-119; frames/calls:
/// 340-396 and 657-725; allocation: 303-456; indirect indexing: 222-276).
/// Operand addressing follows libinterp/dec.c (D00-D3F direct modes,
/// D40+ middle-immediate modes) and include/isa.h:191-204.
///
/// Frames and module data are byte arrays because Dis operands are byte
/// offsets. Pointer slots hold pointer-sized heap handles; -1 is H.
/// </summary>
public sealed partial class DisVm
{
    private const int Nreg = 5; // REGLINK, REGFRAME, REGMOD, REGTYPE, REGRET (isa.h:219-224)

    private readonly Dictionary<string, DisModule> _modules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DisNativeModule> _natives = new(StringComparer.Ordinal);
    private readonly Dictionary<int, DisFrame> _frames = new();
    private int _nextGcLive = 32768;
    private readonly Dictionary<int, (byte[] Buffer, int Offset)> _addresses = new();
    internal int AddressCount => _addresses.Count;
    private readonly byte[] _immS = new byte[8];
    private readonly byte[] _immM = new byte[8];
    private int _nextAddress = 0x10000000;

    private readonly Queue<DisProcess> _ready = new();
    private readonly List<DisProcess> _sleeping = new();
    private readonly List<DisProcess> _alts = new();
    private readonly List<DisProgFaultEventArgs> _faults = new();
    private readonly Dictionary<Task, Action> _pendingIo = new();
    private readonly List<DisProcess> _processes = new();
    private readonly List<P9Mount> _mounts = new();

    private DisModule? _module;
    private byte[] _mp = Array.Empty<byte>();
    private DisFrame? _frame;
    // Frame handles must not collide with heap handles (which grow from 0)
    // or with encoded LEA addresses (0x10000000): Indirect() uses the number
    // to decide which store a pointer refers to.
    private const int FirstFrameHandle = 0x20000000;
    private int _nextFrame = FirstFrameHandle;
    private int _nextPid;
    private int _pc;
    private long _budget;
    private long _executed;
    private bool _halted;
    private int _exitCode;
    private string? _exitMessage;
    private DisProcess? _current;
    private DisProcess? _mainProcess;
    private long _clockMs;

    /// <summary>Cooperative scheduling quantum (interp.h PQUANTA = 2048).</summary>
    public int Quantum { get; set; } = 2048;

    /// <summary>
    /// How <see cref="RunAsync"/> hands control back to its host while Progs
    /// are still runnable: a browser runs the VM on its one thread, and a long
    /// run of Dis code (a game's step, a collection) would hold off its frames
    /// and audio for as long as it lasts. Null (the default) never hands back
    /// while a Prog is ready, as before.
    /// </summary>
    public Func<Task>? YieldToHost { get; set; }

    /// <summary>How long <see cref="RunAsync"/> runs Progs before it calls <see cref="YieldToHost"/>.</summary>
    public TimeSpan YieldAfter { get; set; } = TimeSpan.FromMilliseconds(8);

    /// <summary>
    /// Creates a VM in the selected 32- or 64-bit Dis mode. Images loaded by
    /// this VM must have been compiled for the same word size.
    /// </summary>
    /// <param name="wordSize">Dis pointer/word size for layouts and execution.</param>
    /// <param name="output">Host writer used by the native Sys module.</param>
    public DisVm(WordSize wordSize, TextWriter? output = null)
    {
        Layout = new WordLayout(wordSize);
        Heap = new DisHeap(wordSize);
        Output = output ?? TextWriter.Null;
    }

    /// <summary>Word-size layout used for all operand and descriptor access.</summary>
    public WordLayout Layout { get; }

    /// <summary>Heap shared by module data, frames and channel values.</summary>
    public DisHeap Heap { get; }

    /// <summary>Host writer used by the native Sys subset.</summary>
    public TextWriter Output { get; }
    public WordSize WordSize => Layout.WordSize;
    /// <summary>Modules registered by name/path for ILOAD.</summary>
    public IReadOnlyDictionary<string, DisModule> Modules => _modules;

    /// <summary>Currently executing frame (inspection/debugging).</summary>
    public DisFrame? CurrentFrame => _frame;

    /// <summary>Current instruction index (inspection/debugging).</summary>
    public int Pc => _pc;

    /// <summary>Loads a .dis file in this VM's word size and registers it by name and path.</summary>
    /// <exception cref="DisFormatException">The image is malformed or truncated.</exception>
    public DisModule LoadModule(string path)
    {
        var module = DisModule.Load(path, WordSize);
        _modules[module.Name] = module;
        _modules[path] = module;
        return module;
    }

    /// <summary>Makes an already-loaded module available to ILOAD by name.</summary>
    public void RegisterModule(DisModule module) => _modules[module.Name] = module;

    /// <summary>
    /// Makes a module available under an extra alias.  Limbo compilers that
    /// import by PATH (e.g. <c>/dis/lib/vault/data.dis</c>) put that string in
    /// the ILOAD operand instead of the module name.
    /// </summary>
    public void RegisterModule(string alias, DisModule module)
    {
        _modules[alias] = module;
        _modules[module.Name] = module;
    }

    /// <summary>Makes a native module available to ILOAD by name (e.g. SysNative.Create).</summary>
    public void RegisterNativeModule(DisNativeModule module) => _natives[module.Name] = module;

    /// <summary>Mount a connected NinePSharp client at a namespace prefix (e.g. /dom).</summary>
    public void Mount9P(string prefix, NinePSharp.Client.NinePClient client, uint? rootFid = null)
        => _mounts.Add(rootFid is { } fid ? P9Mount.From(prefix, client, fid) : P9Mount.Connect(prefix, client));

    /// <summary>Async mount for single-threaded browser hosts (no monitor wait).</summary>
    public async Task Mount9PAsync(string prefix, NinePSharp.Client.NinePClient client, uint? rootFid = null)
        => _mounts.Add(rootFid is { } fid ? P9Mount.From(prefix, client, fid) : await P9Mount.ConnectAsync(prefix, client));

    public IReadOnlyList<P9Mount> Mounts => _mounts;

    /// <summary>
    /// Host directory that stands in for the Dis namespace root when a module
    /// is loaded by an absolute path such as /dis/lib/bufio.dis.
    /// </summary>
    public string? ModuleRoot { get; set; }

    /// <summary>
    /// The host's module source (docs/HOSTING.md H7): with it set, <c>load</c> of a path that is
    /// neither a registered native nor a registered module asks it for the module's bytes and
    /// parks the Prog until the task completes; <see cref="ModuleRoot"/> and the host's disk are
    /// never read, and a load that cannot complete gives nil and sets <see cref="LastError"/>.
    /// </summary>
    public Func<string, Task<byte[]>>? ModuleSource { get; set; }

    internal P9Mount? FindMount(string path)
        => _mounts.FirstOrDefault(m => m.Under(path));

    /// <summary>Looks up a loaded module by its declared module name.</summary>
    public bool TryResolveModule(string name, out DisModule module)
        => _modules.TryGetValue(name, out module!);

    /// <summary>
    /// Runs a module from its entry point and returns the entry frame plus
    /// execution facts. The argument list becomes the Limbo init args list.
    /// </summary>
    /// <param name="module">Module loaded with this VM's word size.</param>
    /// <param name="instructionBudget">Upper bound on executed instructions.</param>
    /// <param name="args">Host argv; include the program name as the first item.</param>
    /// <exception cref="DisRuntimeException">A runtime fault or unimplemented opcode.</exception>
    public DisExecutionResult Run(DisModule module, long instructionBudget = 1_000_000, string[]? args = null)
    {
        BeginRun();
        try
        {
            return RunCore(module, instructionBudget, args);
        }
        finally
        {
            EndRun();
        }
    }

    private DisExecutionResult RunCore(DisModule module, long instructionBudget, string[]? args)
    {
        _killed = false;
        _module = module;
        _mp = CreateModuleData(module);
        _frames.Clear();
        _ready.Clear();
        _sleeping.Clear();
        _faults.Clear();
        _pendingIo.Clear();
        _ioOwners.Clear();
        _processes.Clear();
        _nextFrame = FirstFrameHandle;
        _nextPid = 0;
        _executed = 0;
        _budget = instructionBudget;
        _halted = false;
        _exitCode = 0;
        _exitMessage = null;
        _clockMs = 0;

        var entryType = module.GetType(module.EntryType)
            ?? throw new DisRuntimeException($"module {module.Name} has no entry frame type");
        if (args is { Length: > 0 } && entryType.Size < 10 * Layout.WordBytes)
            throw new DisRuntimeException(
                $"entry frame {entryType.Size} bytes is too small for a {WordSize}-bit VM " +
                "(the .dis image was probably compiled for the other word size)");
        var entryFrame = AllocateFrame(entryType, module);
        InitEntryArguments(entryFrame, args ?? Array.Empty<string>());
        _mainProcess = NewProg(null, module, _mp, entryFrame, module.EntryPc);
        _processes.Add(_mainProcess);
        _current = _mainProcess;
        _frame = entryFrame;
        _pc = module.EntryPc;
        _ready.Enqueue(_mainProcess);

        while (!_halted)
        {
            if (StopIfKilled())
                break;
            ApplyProgKills();
            if (_halted)
                break;
            if (_ready.Count == 0)
            {
                if (EndWithLastProg && EveryProgDone())
                    break;

                if (PollAlts())
                {
                    continue;
                }

                if (_pendingIo.Count > 0)
                {
                    WaitForIoOrClock();
                    continue;
                }
                if (!AdvanceClock())
                    throw new DisRuntimeException("all processes are blocked (deadlock); no runnable process or sleeper");
            }

            var p = _ready.Dequeue();
            _current = p;
            LoadProcess(p);
            p.State = ProcessState.Running;

            int quantum = Quantum;
            while (quantum-- > 0 && p.State == ProcessState.Running && !_halted)
            {
                if (_pc < 0 || _pc >= p.Module.InstructionCount)
                    throw new DisRuntimeException($"pc {_pc} outside module code");
                if (_budget-- <= 0)
                    throw new DisRuntimeException("instruction budget exceeded");

                var inst = p.Module.Instructions[_pc];
                _pc++;
                _executed++;
                try
                {
                    Execute(inst);
                }
                catch (DisRaiseException ex)
                {
                    if (TryHandleRaise(p, inst.Index, ex.Value))
                    {
                        SaveProcess(p);
                        continue;
                    }

                    var fault = new DisProgFaultEventArgs(p.Id, inst.Index, inst.Op, ex.Message);
                    _faults.Add(fault);
                    ProgFaulted?.Invoke(this, fault);
                    p.ExitStatus = ex.Value;
                    if (ReferenceEquals(p, _mainProcess))
                    {
                        // Limbo status convention: "fail:" is a failure.
                        _exitCode = ex.Value.StartsWith("fail:", StringComparison.Ordinal) ? 1 : 0;
                        _exitMessage = ex.Value;
                        _halted = true;
                    }
                    p.State = ProcessState.Done;
                }
                catch (DisRuntimeException ex)
                {
                    var fault = new DisProgFaultEventArgs(p.Id, inst.Index, inst.Op, ex.Message);
                    _faults.Add(fault);
                    ProgFaulted?.Invoke(this, fault);
                    if (ReferenceEquals(p, _mainProcess))
                        throw;
                    p.ExitStatus = ex.Message;
                    p.State = ProcessState.Done; // isolate the fault to this Prog
                }
                SaveProcess(p);
            }

            if (p.State == ProcessState.Running)
            {
                p.State = ProcessState.Ready;
                _ready.Enqueue(p);
            }

            if (Heap.LiveCount >= _nextGcLive || _frames.Count >= 4096 || _addresses.Count >= 65536)
            {
                CollectGarbage();
                _nextGcLive = Math.Max(32768, Heap.LiveCount * 2);
            }
        }

        return Result();
    }

    // emu/port/exception.c's ematch: an exact name, or a prefix ending in '*'.
    private static bool ExceptionMatch(string pattern, string value)
    {
        if (pattern == value)
            return true;
        if (string.IsNullOrEmpty(pattern) || pattern[^1] != '*')
            return false;
        return value.StartsWith(pattern[..^1], StringComparison.Ordinal);
    }

    // A string exception is caught by the default handler of the innermost
    // handler whose pc range contains the raise; named cases are for ADT
    // exceptions, which this VM does not yet construct.  Unwind frames to the
    // frame that owns the handler, as emu/port/exception.c's handler does.
    private bool TryHandleRaise(DisProcess p, int pc, string value)
    {
        DisFrame? frame = _frame;
        int at = pc;

        // The module data of the frame being searched: a frame entered by a call across modules
        // saved its caller's, which is the caller's own, as RET restores it.
        byte[] mp = _mp;
        while (frame is not null)
        {
            foreach (DisHandler h in frame.Module.Handlers)
            {
                if (at < h.Pc1 || at >= h.Pc2)
                    continue;

                int target = h.DefaultPc;
                foreach (DisExceptionCase c in h.Cases)
                {
                    if (ExceptionMatch(c.Name, value))
                    {
                        target = c.Pc;
                        break;
                    }
                }

                if (target is < 0 or int.MaxValue)
                    continue;

                _frame = frame;
                _module = frame.Module;
                _mp = mp;
                if (h.Eoff >= 0 && h.Eoff + Layout.WordBytes <= frame.Data.Length)
                    Layout.WriteHandle(frame.Data, h.Eoff, Heap.NewString(value).Handle);
                _pc = target;
                return true;
            }

            DisFrame? caller = null;
            // Stryker disable once Logical, Statement, Unary : missing caller falls through to a null frame and exits the loop; -1 and +1 both miss the frame dictionary
            if (frame.SavedFp == -1 || !_frames.TryGetValue(frame.SavedFp, out caller))
                // Stryker disable once Statement : caller is null when the condition holds, so falling through exits the loop
                break;
            at = frame.SavedPc - 1;
            if (frame.SavedMp is not null)
                mp = frame.SavedMp;
            frame = caller;
        }

        return false;
    }

    private void LoadProcess(DisProcess p)
    {
        _module = p.Module;
        _mp = p.Mp;
        _frame = p.Frame;
        _pc = p.Pc;
    }

    private void SaveProcess(DisProcess p)
    {
        p.Pc = _pc;
        p.Frame = _frame!;
        p.Mp = _mp;
        p.Module = _module!;
    }

    /// <summary>
    /// Wait for pending host I/O, but do not starve sleepers.  A program may
    /// sleep while a mouse read is outstanding (animation timers); the
    /// earliest sleeper deadline wakes the clock after that much wall time.
    /// </summary>
    private async Task WaitForIoOrClockAsync()
    {
        var pending = _pendingIo.Keys.ToArray();
        Task? delay = null;
        if (_sleeping.Count > 0)
        {
            var due = EarliestSleeperDue();
            if (due <= TimeSpan.Zero)
            {
                WakeDueSleeper(pending);
                return;
            }
            delay = Task.Delay(due);
        }
        var kill = _killSignal.Task;
        var progKill = ProgKillSignal;
        var waits = new List<Task>(pending) { kill, progKill };
        if (delay is not null) waits.Add(delay);
        if (CollectBeforeWait)
        {
            var collect = Task.Delay(FdCollectDelay);
            if (ReferenceEquals(await Task.WhenAny(Task.WhenAny(waits), collect), collect))
                CollectGarbage();
        }
        var winner = await Task.WhenAny(waits);
        if (ReferenceEquals(winner, kill) || ReferenceEquals(winner, progKill))
            return;
        if (delay is not null && ReferenceEquals(winner, delay))
        {
            AdvanceClock();
            return;
        }
        _ioOwners.Remove(winner);
        if (_pendingIo.Remove(winner, out var action))
            action();
    }

    /// <summary>Synchronous form of <see cref="WaitForIoOrClockAsync"/>.</summary>
    private void WaitForIoOrClock()
    {
        var pending = _pendingIo.Keys.ToArray();
        Task? delay = null;
        if (_sleeping.Count > 0)
        {
            var due = EarliestSleeperDue();
            if (due <= TimeSpan.Zero)
            {
                WakeDueSleeper(pending);
                return;
            }
            delay = Task.Delay(due);
        }
        var kill = _killSignal.Task;
        var progKill = ProgKillSignal;
        var waits = new List<Task>(pending) { kill, progKill };
        if (delay is not null) waits.Add(delay);
        if (CollectBeforeWait && !Task.WhenAny(waits).Wait(FdCollectDelay))
            CollectGarbage();
        var winner = Task.WhenAny(waits).GetAwaiter().GetResult();
        if (ReferenceEquals(winner, kill) || ReferenceEquals(winner, progKill))
            return;
        if (delay is not null && ReferenceEquals(winner, delay))
        {
            AdvanceClock();
            return;
        }
        _ioOwners.Remove(winner);
        if (_pendingIo.Remove(winner, out var action))
            action();
    }

    /// <summary>
    /// How long the earliest sleeper has still to wait by the host's clock, counted from when
    /// its sleep began: I/O that completes meanwhile does not begin its wait again.
    /// </summary>
    private TimeSpan EarliestSleeperDue()
    {
        var first = _sleeping.MinBy(p => p.WakeAtMs)!;
        var left = System.Diagnostics.Stopwatch.GetElapsedTime(
            System.Diagnostics.Stopwatch.GetTimestamp(), first.WakeAtTicks);
        // whole milliseconds, upward, so that a delay is not over before the sleep is
        return TimeSpan.FromMilliseconds(Math.Ceiling(left.TotalMilliseconds));
    }

    /// <summary>
    /// Wake the sleeper whose time has come. I/O that is done is taken with it, so that
    /// neither keeps the other waiting, and a run that is to end is left to end.
    /// </summary>
    private void WakeDueSleeper(Task[] pending)
    {
        if (_killSignal.Task.IsCompleted || ProgKillSignal.IsCompleted)
            return;
        var done = Array.Find(pending, t => t.IsCompleted);
        if (done is not null)
        {
            _ioOwners.Remove(done);
            if (_pendingIo.Remove(done, out var action))
                action();
        }
        AdvanceClock();
    }

    /// <summary>Advance the virtual clock to the next sleeper and wake due procs.</summary>
    private bool AdvanceClock()
    {
        if (_sleeping.Count == 0) return false;
        _clockMs = _sleeping.Min(p => p.WakeAtMs);
        for (int i = _sleeping.Count - 1; i >= 0; i--)
        {
            if (_sleeping[i].WakeAtMs <= _clockMs)
            {
                var p = _sleeping[i];
                _sleeping.RemoveAt(i);
                Wake(p);
            }
        }
        return true;
    }

    private void Wake(DisProcess p)
    {
        if (p.State == ProcessState.Done) return;
        p.State = ProcessState.Ready;
        _ready.Enqueue(p);
    }

    /// <summary>
    /// Async execution for single-threaded hosts (Blazor WASM). Pending 9P
    /// operations are awaited instead of blocking on tasks/monitors, so a
    /// render/event loop can drive the VM. The sync Run API is unchanged.
    /// </summary>
    public async Task<DisExecutionResult> RunAsync(DisModule module, long instructionBudget = 1_000_000, string[]? args = null)
    {
        BeginRun();
        try
        {
            return await RunAsyncCore(module, instructionBudget, args);
        }
        finally
        {
            EndRun();
        }
    }

    private async Task<DisExecutionResult> RunAsyncCore(DisModule module, long instructionBudget, string[]? args)
    {
        _killed = false;
        _module = module;
        _mp = CreateModuleData(module);
        _frames.Clear();
        _ready.Clear();
        _sleeping.Clear();
        _faults.Clear();
        _pendingIo.Clear();
        _ioOwners.Clear();
        _processes.Clear();
        _nextFrame = FirstFrameHandle;
        _nextPid = 0;
        _executed = 0;
        _budget = instructionBudget;
        _halted = false;
        _exitCode = 0;
        _exitMessage = null;
        _clockMs = 0;

        var entryType = module.GetType(module.EntryType)
            ?? throw new DisRuntimeException($"module {module.Name} has no entry frame type");
        if (args is { Length: > 0 } && entryType.Size < 10 * Layout.WordBytes)
            throw new DisRuntimeException(
                $"entry frame {entryType.Size} bytes is too small for a {WordSize}-bit VM");
        var entryFrame = AllocateFrame(entryType, module);
        InitEntryArguments(entryFrame, args ?? Array.Empty<string>());
        _mainProcess = NewProg(null, module, _mp, entryFrame, module.EntryPc);
        _processes.Add(_mainProcess);
        _current = _mainProcess;
        _frame = entryFrame;
        _pc = module.EntryPc;
        _ready.Enqueue(_mainProcess);

        long sliceStart = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!_halted)
        {
            if (StopIfKilled())
                break;
            ApplyProgKills();
            if (_halted)
                break;
            if (_ready.Count == 0)
            {
                if (EndWithLastProg && EveryProgDone())
                    break;

                if (PollAlts())
                {
                    continue;
                }

                if (_pendingIo.Count > 0)
                {
                    await WaitForIoOrClockAsync();
                    sliceStart = System.Diagnostics.Stopwatch.GetTimestamp();
                    continue;
                }
                if (!AdvanceClock())
                    throw new DisRuntimeException("all processes are blocked (deadlock); no runnable process or sleeper");
            }

            var p = _ready.Dequeue();
            _current = p;
            LoadProcess(p);
            p.State = ProcessState.Running;

            int quantum = Quantum;
            while (quantum-- > 0 && p.State == ProcessState.Running && !_halted)
            {
                if (_pc < 0 || _pc >= p.Module.InstructionCount)
                    throw new DisRuntimeException($"pc {_pc} outside module code");
                if (_budget-- <= 0)
                    throw new DisRuntimeException("instruction budget exceeded");
                var inst = p.Module.Instructions[_pc];
                _pc++;
                _executed++;
                try { Execute(inst); }
                catch (DisRaiseException ex)
                {
                    if (TryHandleRaise(p, inst.Index, ex.Value))
                    {
                        SaveProcess(p);
                        continue;
                    }

                    var fault = new DisProgFaultEventArgs(p.Id, inst.Index, inst.Op, ex.Message);
                    _faults.Add(fault);
                    ProgFaulted?.Invoke(this, fault);
                    p.ExitStatus = ex.Value;
                    if (ReferenceEquals(p, _mainProcess))
                    {
                        _exitCode = ex.Value.StartsWith("fail:", StringComparison.Ordinal) ? 1 : 0;
                        _exitMessage = ex.Value;
                        _halted = true;
                    }
                    p.State = ProcessState.Done;
                }
                catch (DisRuntimeException ex)
                {
                    var fault = new DisProgFaultEventArgs(p.Id, inst.Index, inst.Op, ex.Message);
                    _faults.Add(fault);
                    ProgFaulted?.Invoke(this, fault);
                    if (ReferenceEquals(p, _mainProcess)) throw;
                    p.ExitStatus = ex.Message;
                    p.State = ProcessState.Done;
                }
                SaveProcess(p);
            }

            if (p.State == ProcessState.Running)
            {
                p.State = ProcessState.Ready;
                _ready.Enqueue(p);
            }

            if (Heap.LiveCount >= _nextGcLive || _frames.Count >= 4096 || _addresses.Count >= 65536)
            {
                CollectGarbage();
                _nextGcLive = Math.Max(32768, Heap.LiveCount * 2);
            }

            // Stryker disable once Equality : the time run equals YieldAfter only to the tick, so > and >= hand back alike
            if (YieldToHost is { } yieldToHost
                && System.Diagnostics.Stopwatch.GetElapsedTime(sliceStart) >= YieldAfter)
            {
                await yieldToHost();
                sliceStart = System.Diagnostics.Stopwatch.GetTimestamp();
            }
        }

        return Result();
    }

    /// <summary>
    /// Runs a full collection with live Progs as roots: every non-Done Prog's
    /// frame chain, module data and blocked channel are scanned. Channel
    /// buffers and blocked sender values are traced by the heap.
    /// </summary>
    public void CollectGarbage()
    {
        _allocationsAtCollect = Heap.Allocations;
        var roots = new List<DisHeapObject?>();
        var raw = new List<(byte[] Data, DisTypeDescriptor Type)>();
        var liveFrames = new HashSet<int>();
        foreach (var p in _processes)
        {
            if (p.State == ProcessState.Done) continue;
            if (p.Channel is not null) roots.Add(p.Channel);

            var frame = p.Frame;
            var seen = new HashSet<int>();
            while (frame is not null && seen.Add(frame.Handle))
            {
                liveFrames.Add(frame.Handle);
                int fslots = frame.Data.Length / Layout.WordBytes;
                for (int slot = 0; slot < fslots; slot++)
                {
                    long rawVal = Layout.WordBytes == 4
                        ? Layout.ReadWord(frame.Data, slot * 4)
                        : Layout.ReadBig(frame.Data, slot * 8);
                    if (rawVal >= 0x20000000 && rawVal <= int.MaxValue && _frames.ContainsKey((int)rawVal))
                        liveFrames.Add((int)rawVal);
                }
                if (frame.SavedMp is { } smp &&
                    frame.SavedModule?.GetType(0) is { } smt)
                    raw.Add((smp, smt));
                // Stryker disable once Equality, Statement : SavedFp is -1 or a frame handle >= FirstFrameHandle, never 0, and a negative value also misses _frames on the next line
                if (frame.SavedFp < 0) break;
                // Stryker disable once Statement : a negative SavedFp is not in _frames, so the lookup breaks too
                if (!_frames.TryGetValue(frame.SavedFp, out var caller)) break;
                frame = caller;
            }

            if (p.Module.GetType(0) is { } mpType)
                raw.Add((p.Mp, mpType));
        }
        // Frames kept alive only by a handle in another frame's slot
        // (FRAME done, args written, CALL not yet executed) are in
        // liveFrames so the registry retains them; they must also be
        // marking roots, or objects referenced only from their
        // argument slots are swept under a live frame.  That was
        // "CONSP stale pointer" in History's list appends: the arg
        // adt sat in a prepared callee frame across a collection.
        foreach (int fh in liveFrames)
            if (_frames.TryGetValue(fh, out var lf))
                raw.Add((lf.Data, lf.Type));
        Heap.CollectWithRawRoots(roots, raw);
        var dead = new List<int>();
        foreach (int fh in _frames.Keys)
            if (!liveFrames.Contains(fh)) dead.Add(fh);
        foreach (int fh in dead)
            _frames.Remove(fh);
        PruneDeadAddresses(raw);
    }

    private void PruneDeadAddresses(List<(byte[] Data, DisTypeDescriptor Type)> raw)
    {
        if (_addresses.Count == 0) return;
        var liveAddrs = new HashSet<int>();
        void ScanBuffer(byte[] data, int offset, int length)
        {
            int stride = Layout.WordBytes;
            int end = Math.Min(data.Length, offset + length) - stride;
            for (int pos = offset; pos <= end; pos += stride)
            {
                long v = stride == 4
                    ? System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos, 4))
                    : System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(pos, 8));
                if (v >= 0x10000000 && v < _nextAddress && _addresses.ContainsKey((int)v))
                    liveAddrs.Add((int)v);
            }
        }
        foreach (var (data, _) in raw)
            ScanBuffer(data, 0, data.Length);
        foreach (var obj in Heap.LiveObjects())
        {
            switch (obj)
            {
                case DisAdt a:
                    ScanBuffer(a.Data, 0, a.Data.Length);
                    break;
                case DisArray a:
                    ScanBuffer(a.Data, a.Offset, a.Length * a.ElementType.Size);
                    break;
                case DisList l:
                    if (l.HeadData is not null)
                        ScanBuffer(l.HeadData, 0, l.HeadData.Length);
                    break;
            }
        }
        if (liveAddrs.Count == _addresses.Count) return;
        var deadAddrs = new List<int>(_addresses.Count - liveAddrs.Count);
        foreach (int tok in _addresses.Keys)
            if (!liveAddrs.Contains(tok)) deadAddrs.Add(tok);
        foreach (int tok in deadAddrs)
            _addresses.Remove(tok);
    }

    // A Prog numbered by the host's source, or the VM's own count, holding its spawner's host
    // object (docs/HOSTING.md H11, H12).
    private DisProcess NewProg(DisProcess? spawner, DisModule module, byte[] mp, DisFrame frame, int pc)
    {
        int id = ProgIds is { } ids ? ids() : _nextPid++;
        object? from = spawner is null ? FirstProgHost : spawner.Host;
        object? host = from is IDisProgHost shared ? shared.Share(id) : from;
        return new DisProcess(id, module, mp, frame, pc)
        {
            Host = host,
            Error = spawner is null ? _error : "",
            Group = spawner?.Group ?? id,
            Ended = static ended =>
            {
                if (ended.Host is IDisProgHost held)
                {
                    ended.Host = null;
                    held.Ended(ended.Module.Name, ended.ExitStatus);
                }
            },
        };
    }

    // A task no one else has, done when the given one is, however that ended: its completion reads
    // how. The object it gives is new, as .NET shares one completed task among equal small results.
    private static async Task<object> OwnTask(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception) { }
        return new object();
    }

    /// <summary>
    /// Park the current Prog on an asynchronous host operation (9P Tread).
    /// The scheduler waits without spinning; the continuation runs on the VM
    /// thread when the task completes and writes the native return value.
    /// </summary>
    public void BlockCurrentOn(Task task, Action onCompleted)
    {
        var p = _current ?? throw new DisRuntimeException("blocking IO outside a process");
        p.State = ProcessState.Io;

        // Each park waits on a task of its own: a host may hand two Progs one task, as .NET hands
        // out one cached task for Task.CompletedTask and for small results that complete at once,
        // and one Prog's park must not take the other's place (docs/HOSTING.md H15).
        var key = OwnTask(task);
        _ioOwners[key] = p;
        _pendingIo[key] = () =>
        {
            // The completion runs as the parked Prog, so its error string and host slot are the
            // Prog's own (docs/HOSTING.md H11.4).
            var running = _current;
            _current = p;
            try
            {
                onCompleted();
            }
            finally
            {
                _current = running;
            }
            p.State = ProcessState.Ready;
            _ready.Enqueue(p);
        };
    }

    /// <summary>
    /// Sleeps the currently running process on the virtual-time sleep queue.
    /// Intended for native module functions (Sys->sleep).
    /// </summary>
    public void SleepCurrent(int milliseconds)
    {
        milliseconds = Math.Max(0, milliseconds);
        var p = _current ?? throw new DisRuntimeException("sleep outside a process");
        p.State = ProcessState.Sleeping;
        p.WakeAtMs = _clockMs + milliseconds;
        p.WakeAtTicks = System.Diagnostics.Stopwatch.GetTimestamp() +
            milliseconds * System.Diagnostics.Stopwatch.Frequency / 1000;
        _sleeping.Add(p);
    }

    /// <summary>Virtual clock in milliseconds (advanced by sleepers, not wall time).</summary>
    public long CurrentTimeMs => _clockMs;

    /// <summary>Faults raised by spawned Progs during the last Run.</summary>
    public IReadOnlyList<DisProgFaultEventArgs> Faults => _faults;

    /// <summary>
    /// Raised when a spawned Prog faults. The Prog is terminated and sibling
    /// Progs continue; a fault in the initial Prog is rethrown after this event.
    /// </summary>
    public event EventHandler<DisProgFaultEventArgs>? ProgFaulted;

    /// <summary>
    /// Creates and initialises a module-data instance (MP) from the loader's
    /// type descriptors and data records. Pointer slots start at H.
    /// </summary>
    public byte[] CreateModuleData(DisModule module)
    {
        var mp = new byte[module.DeclaredDataSize];
        var mpType = module.GetType(0);
        if (mpType is not null)
            InitPointerSlots(mp, mpType, 0, mp.Length);

        var addrStack = new Stack<(byte[] Buffer, int Offset)>();
        byte[] cur = mp;
        int curOff = 0;

        foreach (var rec in module.DataRecords)
        {
            var payload = module.Image.AsSpan(rec.PayloadOffset, rec.PayloadLength);
            int at = curOff + rec.TargetOffset;
            switch (rec.Kind)
            {
                case 1: // DEFB
                    payload.CopyTo(cur.AsSpan(at, rec.PayloadLength));
                    break;
                case 2: // DEFW: 4-byte file words, pointer-sized slots in memory
                    for (int i = 0; i < rec.Count; i++)
                    {
                        int v = ReadBE32(payload[(i * 4)..]);
                        Ensure(cur, at + i * Layout.WordBytes, Layout.WordBytes);
                        Layout.WriteWord(cur, at + i * Layout.WordBytes, v);
                    }
                    break;
                case 3: // DEFS
                {
                    var s = Heap.NewStringBytes(payload.ToArray());
                    Ensure(cur, at, Layout.WordBytes);
                    Layout.WriteHandle(cur, at, s.Handle);
                    break;
                }
                case 4: // DEFF: two 4-byte words per value, the high half first (load.c canontod)
                    for (int i = 0; i < rec.Count; i++)
                    {
                        int hi = ReadBE32(payload[(i * 8)..]);
                        int lo = ReadBE32(payload[(i * 8 + 4)..]);
                        long bits = ((long)(uint)hi << 32) | (uint)lo;
                        Ensure(cur, at + i * 8, 8);
                        Layout.WriteReal(cur, at + i * 8, BitConverter.Int64BitsToDouble(bits));
                    }
                    break;
                case 5: // DEFA: type index + element count
                {
                    // Stryker disable once String : DisModule.Load always supplies TypeIndex for DEFA
                    int ti = rec.TypeIndex ?? throw new DisFormatException("DEFA without type");
                    // Stryker disable once String : DisModule.Load always supplies Index for DEFA
                    int n = rec.Index ?? throw new DisFormatException("DEFA without length");
                    var elem = module.GetType(ti)
                        ?? throw new DisFormatException($"DEFA unknown type {ti}");
                    var array = Heap.AllocateArray(elem, n);
                    Ensure(cur, at, Layout.WordBytes);
                    Layout.WriteHandle(cur, at, array.Handle);
                    break;
                }
                case 6: // DIND: descend into array element
                {
                    int handle = Layout.ReadHandle(cur, at);
                    if (Heap.Resolve(handle) is not DisArray array)
                        throw new DisFormatException("DIND does not reference an array");
                    // Stryker disable once String : DisModule.Load always supplies Index for DIND
                    int idx = rec.Index ?? throw new DisFormatException("DIND without index");
                    addrStack.Push((cur, curOff));
                    cur = array.Data;
                    curOff = idx * array.ElementType.Size;
                    break;
                }
                case 7: // DAPOP
                    if (addrStack.Count == 0)
                        throw new DisFormatException("DAPOP with empty address stack");
                    (cur, curOff) = addrStack.Pop();
                    break;
                case 8: // DEFL
                    for (int i = 0; i < rec.Count; i++)
                    {
                        int hi = ReadBE32(payload[(i * 8)..]);
                        int lo = ReadBE32(payload[(i * 8 + 4)..]);
                        long v = ((long)hi << 32) | (uint)lo;
                        Ensure(cur, at + i * 8, 8);
                        Layout.WriteBig(cur, at + i * 8, v);
                    }
                    break;
                default:
                    // Stryker disable once String : DisModule.Load rejects unknown kinds before building records
                    throw new DisFormatException($"unsupported data record kind {rec.Kind}");
            }
        }
        return mp;
    }

    private DisFrame AllocateFrame(DisTypeDescriptor type, DisModule module)
    {
        if (type.Size < Nreg * Layout.WordBytes)
            throw new DisRuntimeException($"frame type {type.Id} is smaller than the register area");
        var data = new byte[type.Size];
        InitPointerSlots(data, type, 0, type.Size);
        var frame = new DisFrame(_nextFrame++, type, data, module);
        _frames[frame.Handle] = frame;
        return frame;
    }

    private void InitPointerSlots(byte[] data, DisTypeDescriptor type, int baseOffset, int totalSize)
    {
        int slots = Math.Min(type.Size, totalSize) / Layout.WordBytes;
        for (int slot = 0; slot < slots; slot++)
        {
            int off = baseOffset + slot * Layout.WordBytes;
            if (Layout.IsPointerSlot(type, slot))
                Layout.WriteHandle(data, off, -1);
        }
    }

    private static int ReadBE32(ReadOnlySpan<byte> p)
        => (p[0] << 24) | (p[1] << 16) | (p[2] << 8) | p[3];

    private static void Ensure(byte[] data, int offset, int size)
    {
        if (offset < 0 || size < 0 || offset > data.Length - size)
            throw new DisFormatException("module data initialiser out of range");
    }

    // --- native-call ABI helpers --------------------------------------------

    /// <summary>
    /// First argument slot: NREG-1 saved words + the return slot + the fixed
    /// 24-byte temps area, matching the structs generated in runtimes
    /// (libinterp/runt.h: F_Sys_*).
    /// </summary>
    public int ArgumentOffset(int index)
        => 8 * Layout.WordBytes + index * Layout.WordBytes;

    /// <summary>Read native argument <paramref name="index"/> as a Dis word.</summary>
    public int ReadArgWord(DisFrame frame, int index)
        => Layout.ReadWord(frame.Data, ArgumentOffset(index));

    /// <summary>Read native argument <paramref name="index"/> as a Dis big.</summary>
    public long ReadArgBig(DisFrame frame, int index)
        => Layout.ReadBig(frame.Data, ArgumentOffset(index));

    /// <summary>Read native argument <paramref name="index"/> as a Dis real.</summary>
    public double ReadArgReal(DisFrame frame, int index)
        => Layout.ReadReal(frame.Data, ArgumentOffset(index));

    /// <summary>Read native argument <paramref name="index"/> as a heap reference.</summary>
    public DisHeapObject? ReadArgRef(DisFrame frame, int index)
        => Heap.Resolve(Layout.ReadHandle(frame.Data, ArgumentOffset(index)));

    /// <summary>Read native argument <paramref name="index"/> as a Limbo string.</summary>
    public string? ReadArgString(DisFrame frame, int index)
        => (ReadArgRef(frame, index) as DisString)?.ToString();

    private Addr ReturnAddress(DisFrame frame)
    {
        int token = Layout.ReadWord(frame.Data, 4 * Layout.WordBytes);
        if (!TryDecodeAddress(token, out var addr))
            throw new DisRuntimeException("native call has no valid return address");
        return addr;
    }

    /// <summary>
    /// Buffer and offset of the caller's return slot, for native functions
    /// that return a structured value (Sys->stat's Dir).
    /// </summary>
    public (byte[] Buffer, int Offset) ReturnStorage(DisFrame frame)
    {
        var a = ReturnAddress(frame);
        return (a.Buffer!, a.Offset);
    }

    /// <summary>Write a native function's word result through its return address.</summary>
    public void SetReturnWord(DisFrame frame, int value) => Layout.WriteWord(ReturnAddress(frame).Buffer!, ReturnAddress(frame).Offset, value);

    /// <summary>Write a native function's pointer result through its return address.</summary>
    public void SetReturnHandle(DisFrame frame, int handle) => Layout.WriteHandle(ReturnAddress(frame).Buffer!, ReturnAddress(frame).Offset, handle);

    /// <summary>Write two native handles (tuple result) through the return address.</summary>
    public void SetReturnTwoHandles(DisFrame frame, int first, int second)
    {
        var a = ReturnAddress(frame);
        Layout.WriteHandle(a.Buffer!, a.Offset, first);
        Layout.WriteHandle(a.Buffer!, a.Offset + Layout.WordBytes, second);
    }

    /// <summary>Write a native Draw Point (two WORDs) through its return address.</summary>
    public void SetReturnPoint(DisFrame frame, int x, int y)
    {
        var a = ReturnAddress(frame);
        Layout.WriteWord(a.Buffer!, a.Offset, x);
        Layout.WriteWord(a.Buffer!, a.Offset + Layout.WordBytes, y);
    }

    /// <summary>Write a native function's big result through its return address.</summary>
    public void SetReturnBig(DisFrame frame, long value) => Layout.WriteBig(ReturnAddress(frame).Buffer!, ReturnAddress(frame).Offset, value);

    /// <summary>Write a native function's real result through its return address.</summary>
    public void SetReturnReal(DisFrame frame, double value) => Layout.WriteReal(ReturnAddress(frame).Buffer!, ReturnAddress(frame).Offset, value);

    /// <summary>
    /// The running Prog's error string, used by %r formatting; each Prog has its own
    /// (docs/HOSTING.md H11.2). Outside a Prog it is the VM's.
    /// </summary>
    public string LastError
    {
        get => _current is { } p ? p.Error : _error;
        set
        {
            if (_current is { } p) p.Error = value;
            else _error = value;
        }
    }

    private string _error = "error";

    /// <summary>
    /// What the host keeps for the running Prog, such as its environment (docs/HOSTING.md H11.1).
    /// A spawned Prog starts with its spawner's, shared through <see cref="IDisProgHost.Share"/>
    /// when the object implements it. Null outside a Prog, and setting it there is ignored.
    /// </summary>
    public object? ProgHost
    {
        get => _current?.Host;
        set
        {
            if (_current is { } p) p.Host = value;
        }
    }

    /// <summary>
    /// The host object the first Prog of a run starts with (docs/HOSTING.md H11.1): what its
    /// <see cref="IDisProgHost.Share"/> gives for the first Prog's id when it implements
    /// <see cref="IDisProgHost"/>, as if it had spawned the first Prog, or else itself.
    /// </summary>
    public object? FirstProgHost { get; set; }

    /// <summary>The running Prog's Prog group, or -1 outside a Prog (docs/HOSTING.md H14).</summary>
    public int CurrentProgGroup => _current?.Group ?? -1;

    /// <summary>
    /// Makes the running Prog a group of its own, numbered by its id, as pctl(NEWPGRP) does; the
    /// Progs it spawns afterwards are in it (docs/HOSTING.md H14).
    /// </summary>
    public void NewProgGroup()
    {
        if (_current is { } p) p.Group = p.Id;
    }

    /// <summary>
    /// Ends the Prog with this id, from any thread, as a write of kill to its ctl does: before the
    /// next quantum, or at once while the run waits for host I/O. A Prog parked on the host is
    /// ended and its completion never runs. Its status is "killed". An id no running Prog has, or a
    /// kill outside a run, does nothing (docs/HOSTING.md H14).
    /// </summary>
    public void KillProg(int id) => RequestProgKill(id, group: false);

    /// <summary>Ends every Prog of this Prog group, as killgrp does (docs/HOSTING.md H14).</summary>
    public void KillProgGroup(int group) => RequestProgKill(group, group: true);

    /// <summary>
    /// Told of each <c>ref FD</c> the heap drops, as Inferno's FD destructor closes the
    /// descriptor when its last reference goes (docs/HOSTING.md H8). With it set, a run about to
    /// wait for host I/O that has allocated since its last collection collects first, once no I/O
    /// has completed within <see cref="FdCollectDelay"/>, so a dropped descriptor is closed while
    /// the Progs wait, as a pipe's reader waits for its writer's close.
    /// </summary>
    public Action<DisFd>? FdUnreachable
    {
        get => Heap.FdUnreachable;
        set => Heap.FdUnreachable = value;
    }

    /// <summary>How long a run waits for host I/O before collecting for FdUnreachable.</summary>
    public TimeSpan FdCollectDelay { get; set; } = TimeSpan.FromMilliseconds(2);

    private long _allocationsAtCollect = -1;

    // H8: a collection before a wait that outlasts FdCollectDelay, when something was allocated.
    private bool CollectBeforeWait => FdUnreachable is not null && Heap.Allocations != _allocationsAtCollect;

    /// <summary>The running Prog's id, or -1 outside a Prog (docs/HOSTING.md H12).</summary>
    public int CurrentProgId => _current?.Id ?? -1;

    /// <summary>
    /// Gives the id of each new Prog, the first included, as a kernel numbers its processes
    /// (docs/HOSTING.md H12). Null numbers them 0, 1, 2 and on, as before.
    /// </summary>
    public Func<int>? ProgIds { get; set; }

    /// <summary>
    /// When true, the first Prog's normal end ends only that Prog and the run ends with its last
    /// Prog, as a kernel host's process does (docs/HOSTING.md H2). When false, as before, the
    /// first Prog's end ends the run.
    /// </summary>
    public bool EndWithLastProg { get; set; }

    // H1: a kill from another thread. _running and _killStatus change under _killLock.
    private readonly object _killLock = new();
    private bool _running;
    private string? _killStatus;
    private TaskCompletionSource _killSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Ends the current run from any thread (docs/HOSTING.md H1): it returns a result with
    /// <c>Killed</c> set and this status before the next quantum, or at once while it waits for
    /// host I/O. The first kill of a run wins; a kill outside a run does nothing.
    /// </summary>
    public void Kill(string status)
    {
        ArgumentNullException.ThrowIfNull(status);
        lock (_killLock)
        {
            if (!_running || _killStatus is not null)
                return;
            _killStatus = status;
            _killSignal.TrySetResult();
        }
    }

    private bool KillRequested => Volatile.Read(ref _killStatus) is not null;

    private void BeginRun()
    {
        lock (_killLock)
        {
            if (_running)
                throw new InvalidOperationException("the VM is already running");
            _running = true;
            _killStatus = null;
            _killSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _progKills.Clear();
            _progKillSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private void EndRun()
    {
        lock (_killLock)
            _running = false;
    }

    // H14: kills of one Prog or a group, asked from any thread and done by the run loop.
    private readonly Queue<(int Id, bool Group)> _progKills = new();
    private TaskCompletionSource _progKillSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<Task, DisProcess> _ioOwners = new();

    private void RequestProgKill(int id, bool group)
    {
        lock (_killLock)
        {
            if (!_running)
                return;
            _progKills.Enqueue((id, group));
            _progKillSignal.TrySetResult();
        }
    }

    private Task ProgKillSignal
    {
        get
        {
            lock (_killLock)
                return _progKillSignal.Task;
        }
    }

    private void ApplyProgKills()
    {
        (int Id, bool Group)[] kills;
        lock (_killLock)
        {
            if (_progKills.Count == 0)
                return;
            kills = _progKills.ToArray();
            _progKills.Clear();
            _progKillSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        foreach (var (id, group) in kills)
            foreach (var p in _processes.ToArray())
                if (p.State != ProcessState.Done && (group ? p.Group == id : p.Id == id))
                    KillOne(p);
    }

    // killprog: the Prog leaves every queue it waits in and ends with "killed".
    private void KillOne(DisProcess p)
    {
        if (_ready.Contains(p))
        {
            var keep = _ready.Where(q => !ReferenceEquals(q, p)).ToArray();
            _ready.Clear();
            foreach (var q in keep) _ready.Enqueue(q);
        }
        _sleeping.Remove(p);
        _alts.Remove(p);
        p.Alt = null;
        if (p.Channel is { } c)
        {
            Drop(c.SendQueue, p);
            Drop(c.RecvQueue, p);
            p.Channel = null;
            p.PendingValue = null;
            p.RecvBuffer = null;
        }
        foreach (var (task, owner) in _ioOwners.ToArray())
        {
            if (ReferenceEquals(owner, p))
            {
                _ioOwners.Remove(task);
                _pendingIo.Remove(task);
            }
        }
        p.ExitStatus = "killed";
        if (ReferenceEquals(p, _mainProcess) && !EndWithLastProg)
        {
            _exitCode = 1;
            _exitMessage = "killed";
            _halted = true;
        }
        p.State = ProcessState.Done;
    }

    private static void Drop(Queue<DisProcess> queue, DisProcess p)
    {
        if (!queue.Contains(p)) return;
        var keep = queue.Where(q => !ReferenceEquals(q, p)).ToArray();
        queue.Clear();
        foreach (var q in keep) queue.Enqueue(q);
    }

    // H2: with EndWithLastProg, the run is over when no Prog is left.
    private bool EveryProgDone()
    {
        foreach (var p in _processes)
            if (p.State != ProcessState.Done)
                return false;
        return true;
    }

    // Called at the top of the run loop: true when a kill has arrived, and the loop then ends the
    // run with the kill's status.
    private bool StopIfKilled()
    {
        if (!KillRequested)
            return false;
        _killed = true;
        _exitCode = 1;
        _exitMessage = Volatile.Read(ref _killStatus);
        return true;
    }

    private bool _killed;

    private DisExecutionResult Result()
        => new(_mainProcess!.Frame, _exitCode, _exitMessage, _executed,
            _mainProcess.Mp, new Dictionary<int, DisFrame>(_frames), _killed);

    /// <summary>Stops the VM with the given host exit status/status string.</summary>
    public void RequestExit(int code, string? message = null)
    {
        _exitCode = code;
        _exitMessage = message;
        _halted = true;
    }

    /// <summary>Alias for <see cref="CurrentTimeMs"/>, used by native Sys.</summary>
    public long VirtualTimeMs => _clockMs;

    // --- module linkage and addresses ---------------------------------------

    private void InitEntryArguments(DisFrame frame, string[] args)
    {
        // Limbo module init(nil: ref Draw->Context, args: list of string).
        // The compiler places the two parameters at slots 5 and 6 after the
        // NREG register area; the context is nil, args is a list of strings.
        int w = Layout.WordBytes;
        DisList? list = null;
        for (int i = args.Length - 1; i >= 0; i--)
        {
            var s = Heap.NewString(args[i]);
            list = Heap.Cons(DisValue.FromString(s), list);
        }
        // The entry frame keeps NREG registers, then ctxt and argv.  The
        // compiler places the first parameter in slot 8 (ttffs reads ctxt at
        // byte 8*WORD); clobbering it with argv makes `ctxt.display` indirect
        // through a list.
        if (frame.Data.Length >= 10 * w)
        {
            Layout.WriteHandle(frame.Data, 8 * w, -1);                  // Draw->Context
            Layout.WriteHandle(frame.Data, 9 * w, list?.Handle ?? -1);  // list of string
        }
    }

    /// <summary>
    /// Register an allocated address so LEA/INDX can store it in a word slot
    /// (the C VM stores a raw pointer; handles cannot represent that directly).
    /// </summary>
    private int EncodeAddress(Addr addr)
    {
        if (addr.Buffer is null)
            throw new DisRuntimeException("LEA of an invalid address");
        // Stryker disable once Update : address tokens are opaque and only uniqueness matters
        int token = _nextAddress++;
        _addresses[token] = (addr.Buffer, addr.Offset);
        return token;
    }

    private bool TryDecodeAddress(int value, out Addr addr)
    {
        if (_addresses.TryGetValue(value, out var p))
        {
            addr = new Addr(p.Buffer, p.Offset);
            return true;
        }
        addr = default;
        return false;
    }

    private DisModuleRef GetModuleRef(Addr addr)
    {
        int h = RdP(addr);
        if (Heap.Resolve(h) is not DisModuleRef mr)
            throw new DisRuntimeException("operand is not a module reference");
        return mr;
    }

    /// <summary>ILOAD: bind an import group to a module instance (xec.c:726-762).</summary>
    private void LoadModuleRef(DisInstruction inst)
    {
        var caller = _frame!.Module;
        string name = Str(Source(inst)).ToString();
        int group = RdW(Middle(inst));
        if (group < 0 || group >= caller.LinkageDescriptors.Count)
            throw new DisRuntimeException($"ILOAD {name}: bad linkage descriptor index {group}");
        var ldt = caller.LinkageDescriptors[group];

        ModuleInstance instance;
        if (name == "$self")
        {
            // xec.c's iload: the running module itself, linked through the import's descriptor and
            // sharing the running instance's data (docs/HOSTING.md H13).
            var self = new List<ModuleLink>();
            foreach (var import in ldt.Imports)
            {
                var ext = caller.ExternalLinks.FirstOrDefault(l => l.Name == import.Name)
                    ?? throw new DisRuntimeException($"link failed {caller.Name}->{import.Name}() not implemented");
                var frameType = caller.GetType(ext.DescriptorIndex)
                    ?? throw new DisRuntimeException($"link {import.Name} has no frame type");
                self.Add(new ModuleLink(import.Name, frameType, caller, ext.Pc, null));
            }
            instance = new ModuleInstance(caller, _mp, self);
            WrP(Destination(inst), Heap.NewModuleRef(name, instance).Handle);
            return;
        }
        if (!_natives.TryGetValue(name, out var native) && name.StartsWith('$'))
            _natives.TryGetValue(name[1..], out native);
        if (native is null && ModuleSource is { } source && !_modules.ContainsKey(name))
        {
            LoadFromSource(source, name, ldt, Destination(inst));
            return;
        }
        if (native is not null)
        {
            var links = new List<ModuleLink>();
            foreach (var import in ldt.Imports)
            {
                if (!native.TryGet(import.Name, out var fn, out int sig))
                    throw new DisRuntimeException(
                        $"{name}->{import.Name}(): not implemented in DisVM v1");
                if (sig != 0 && import.Signature != 0 && sig != import.Signature)
                    throw new DisRuntimeException(
                        $"link typecheck {name}->{import.Name}(): {sig:x}/{import.Signature:x}");
                links.Add(new ModuleLink(import.Name, NativeFrameType(native.Name, import.Name), caller, 0, fn));
            }
            instance = new ModuleInstance(caller, _mp, links);
        }
        else
        {
            if (!_modules.TryGetValue(name, out var target))
            {
                string path = name;
                if (ModuleRoot is not null && name.StartsWith('/'))
                    path = Path.Combine(ModuleRoot, name.TrimStart('/'));
                target = DisModule.Load(path, WordSize);
                _modules[target.Name] = target;
                _modules[name] = target;
            }
            var links = new List<ModuleLink>();
            foreach (var import in ldt.Imports)
            {
                var ext = target.ExternalLinks.FirstOrDefault(l => l.Name == import.Name)
                    ?? throw new DisRuntimeException($"link failed {caller.Name}->{import.Name}() not implemented");
                var frameType = target.GetType(ext.DescriptorIndex)
                    ?? throw new DisRuntimeException($"link {import.Name} has no frame type");
                links.Add(new ModuleLink(import.Name, frameType, target, ext.Pc, null));
            }
            instance = new ModuleInstance(target, CreateModuleData(target), links);
        }
        var mr = Heap.NewModuleRef(name, instance);
        WrP(Destination(inst), mr.Handle);
    }

    // A native function's frame is the one Inferno's runtime table gives it, so its arguments are
    // marked while it is parked on host I/O, as Inferno's frame type keeps them (docs/HOSTING.md
    // H16). A function the tables do not have, such as a host's own, gets a frame wide enough for
    // any call, whose arguments a collection does not see.
    private DisTypeDescriptor NativeFrameType(string module, string function)
    {
        if (NativeFrames.Table.TryGetValue($"{module.TrimStart('$')}.{function}", out var frame))
        {
            (int size, byte[] map) = Layout.WordBytes == 4 ? (frame.Size32, frame.Map32) : (frame.Size64, frame.Map64);
            if (size > 0)
                return new DisTypeDescriptor { Id = -1, Size = size, PointerMap = map, FileOffset = 0 };
        }
        return new DisTypeDescriptor
        {
            Id = -1,
            Size = Math.Max(256, 128 * Layout.WordBytes),
            PointerMap = Array.Empty<byte>(),
            FileOffset = 0,
        };
    }

    /// <summary>IMFRAME: allocate the callee frame advertised by the link.</summary>
    private void MakeModuleFrame(DisInstruction inst)
    {
        var mr = GetModuleRef(Source(inst));
        int o = RdW(Middle(inst));
        if (mr.Instance is null || o < 0 || o >= mr.Instance.Links.Count)
            throw new DisRuntimeException("IMFRAME bad link index");
        var link = mr.Instance.Links[o];
        var frame = AllocateFrame(link.FrameType, link.Module ?? _frame!.Module);
        frame.Instance = mr.Instance;
        WrP(Destination(inst), frame.Handle);
    }

    /// <summary>MCALL: invoke a linked Dis or native function (xec.c:763-812).</summary>
    private void ModuleCall(DisInstruction inst)
    {
        var mr = GetModuleRef(Destination(inst));
        int h = RdP(Source(inst));
        if (!_frames.TryGetValue(h, out var frame))
            throw new DisRuntimeException("MCALL source is not a frame");
        int o = RdW(Middle(inst));
        if (mr.Instance is null || o < 0 || o >= mr.Instance.Links.Count)
            throw new DisRuntimeException("MCALL bad link index");
        var link = mr.Instance.Links[o];
        if (link.Native is not null)
        {
            link.Native(this, frame);
            return;
        }

        frame.SavedPc = _pc;
        frame.SavedFp = _frame!.Handle;
        frame.SavedMp = _mp;
        frame.SavedModule = _frame.Module;
        frame.Instance = mr.Instance;
        _frame = frame;
        _module = link.Module!;
        _mp = mr.Instance.Mp;
        _pc = link.Pc;
    }

    // --- channels and process communication ---------------------------------

    private void NewChannel(DisInstruction inst, DisTypeDescriptor elementType)
    {
        int capacity = (inst.Add & 0xC0) != 0 ? RdW(Middle(inst)) : 0;
        var c = Heap.NewChannel(elementType, capacity);
        WrP(Destination(inst), c.Handle);
    }

    private DisTypeDescriptor BuiltinByte() => Builtin(1, Array.Empty<byte>());
    private DisTypeDescriptor BuiltinWord() => Builtin(Layout.WordBytes, Array.Empty<byte>());
    private DisTypeDescriptor BuiltinBig() => Builtin(8, Array.Empty<byte>());
    private DisTypeDescriptor BuiltinReal() => Builtin(8, Array.Empty<byte>());
    private DisTypeDescriptor BuiltinPointer() => Builtin(Layout.WordBytes, new byte[] { 0x80 });

    private static DisTypeDescriptor Builtin(int size, byte[] map) => new()
    {
        Id = -1,
        Size = size,
        PointerMap = map,
        FileOffset = 0,
    };

    private DisChannel GetChannel(Addr addr)
    {
        int h = RdP(addr);
        if (Heap.Resolve(h) is not DisChannel c)
            throw new DisRuntimeException("operand is not a channel");
        return c;
    }

    private static byte[] CopyValue(Addr addr, int size)
    {
        var buffer = addr.Buffer!;
        if (addr.Offset < 0 || size < 0 || addr.Offset > buffer.Length - size)
            throw new DisRuntimeException("channel value out of range");
        var value = new byte[size];
        Array.Copy(buffer, addr.Offset, value, 0, size);
        return value;
    }

    private static void StoreValue(Addr addr, byte[] value)
    {
        var buffer = addr.Buffer!;
        if (addr.Offset < 0 || addr.Offset > buffer.Length - value.Length)
            throw new DisRuntimeException("channel destination out of range");
        Array.Copy(value, 0, buffer, addr.Offset, value.Length);
    }

    /// <summary>ISEND: source is the value, destination is the channel.</summary>
    // IALT/INBALT: the compiler's table is nsend, nrecv, then (channel address,
    // value address) pairs.  A case is ready when the channel can take or give
    // a value; the selected case number is written to the destination and the
    // following IGOTO dispatches.  A blocking alt parks the Prog and the
    // scheduler polls the same readiness, as Limbo's channels are cooperative.
    private void ExecuteAlt(DisInstruction inst, bool nonBlocking)
    {
        Addr table = Source(inst);
        int nsend = WordAt(table, 0);
        int nrecv = WordAt(table, Layout.WordBytes);
        int total = nsend + nrecv;
        if (nsend < 0 || nrecv < 0)
            throw new DisRuntimeException("ALT has a negative case count");

        var cases = new List<AltCase>(total);
        for (int i = 0; i < total; i++)
        {
            int at = table.Offset + (2 + 2 * i) * Layout.WordBytes;
            int channelToken = Layout.ReadWord(table.Buffer!, at);
            int valueToken = Layout.ReadWord(table.Buffer!, at + Layout.WordBytes);
            if (!TryDecodeAddress(valueToken, out Addr valueAddr))
                throw new DisRuntimeException("ALT table has an invalid value address");
            // The compiler stores the channel itself (a heap handle) in the
            // table.  Older/alternate encodings store a LEA address token;
            // accept that too.
            int handle = channelToken;
            if (TryDecodeAddress(channelToken, out Addr decodedChannel))
                handle = Layout.ReadHandle(decodedChannel.Buffer!, decodedChannel.Offset);
            if (Heap.Resolve(handle) is DisArray array)
            {
                for (int j = 0; j < array.Length; j++)
                {
                    int eh = Layout.ReadHandle(array.Data, array.Offset + j * Layout.WordBytes);
                    if (Heap.Resolve(eh) is not DisChannel channel)
                        throw new DisRuntimeException("ALT array element is not a channel");
                    cases.Add(new AltCase(channel, i < nsend, new Addr(valueAddr.Buffer!, valueAddr.Offset + Layout.WordBytes), j, valueAddr, i));
                }

                continue;
            }

            if (Heap.Resolve(handle) is not DisChannel single)
                throw new DisRuntimeException("ALT case is not a channel");
            cases.Add(new AltCase(single, i < nsend, valueAddr, -1, default, i));
        }

        int ready = -1;
        int seen = 0;
        for (int i = 0; i < cases.Count; i++)
        {
            if (cases[i].Ready)
            {
                if (Random.Shared.Next(++seen) == 0) ready = i;
            }
        }

        if (ready >= 0)
        {
            PerformAlt(cases[ready]);
            WrW(Destination(inst), cases[ready].CaseIndex);
            return;
        }

        if (nonBlocking)
        {
            WrW(Destination(inst), total);
            return;
        }

        // Stryker disable once String : RunCore sets _current before executing an instruction
        var p = _current ?? throw new DisRuntimeException("ALT outside a process");
        p.Alt = new AltWait(cases, Destination(inst));
        p.State = ProcessState.Alt;
        _alts.Add(p);
    }

    // Poll parked alts when nothing else can run.  A case that became ready is
    // performed, the result slot written, and the Prog made runnable again.
    private bool PollAlts()
    {
        for (int i = _alts.Count - 1; i >= 0; i--)
        {
            var p = _alts[i];
            if (p.State == ProcessState.Done)
            {
                _alts.RemoveAt(i);
                continue;
            }

            var alt = p.Alt as AltWait;
            if (alt is null)
            {
                _alts.RemoveAt(i);
                continue;
            }

            int ready = -1;
            int seen = 0;
            for (int at = 0; at < alt.Cases.Count; at++)
            {
                if (alt.Cases[at].Ready)
                {
                    if (Random.Shared.Next(++seen) == 0) ready = at;
                }
            }

            if (ready < 0)
            {
                continue;
            }

            PerformAlt(alt.Cases[ready]);
            Layout.WriteWord(alt.Result.Buffer!, alt.Result.Offset, alt.Cases[ready].CaseIndex);
            p.Alt = null;
            _alts.RemoveAt(i);
            Wake(p);
            return true;
        }

        return false;
    }

    private void PerformAlt(AltCase c)
    {
        if (c.ArrayIndex >= 0)
            Layout.WriteWord(c.IndexAddress.Buffer!, c.IndexAddress.Offset, c.ArrayIndex);

        DisChannel channel = c.Channel;
        if (c.Send)
        {
            byte[] value = CopyValue(c.Value, channel.ElementSize);
            if (channel.RecvQueue.Count > 0)
            {
                DisProcess r = channel.RecvQueue.Dequeue();
                // Stryker disable once Statement, String : a queued receiver always has a destination buffer
                if (r.RecvBuffer is null)
                    throw new DisRuntimeException("blocked receiver has no buffer");
                Array.Copy(value, 0, r.RecvBuffer, r.RecvOffset, value.Length);
                r.RecvBuffer = null;
                r.Channel = null;
                Wake(r);
            }
            else
            {
                channel.Buffer.Add(value);
            }

            return;
        }

        byte[] received;
        if (channel.SendQueue.Count > 0)
        {
            DisProcess s = channel.SendQueue.Dequeue();
            // Stryker disable once String : queued senders always carry a pending value
            byte[] sent = s.PendingValue ?? throw new DisRuntimeException("blocked sender has no value");
            if (channel.Buffer.Count > 0)
            {
                received = channel.Buffer[0];
                channel.Buffer.RemoveAt(0);
                channel.Buffer.Add(sent);
            }
            else received = sent;
            s.PendingValue = null;
            s.Channel = null;
            Wake(s);
        }
        else
        {
            received = channel.Buffer[0];
            channel.Buffer.RemoveAt(0);
        }

        StoreValue(c.Value, received);
    }

    private int WordAt(Addr a, int offset) => Layout.ReadWord(a.Buffer!, a.Offset + offset);

    private sealed class AltCase(DisChannel channel, bool send, Addr value, int arrayIndex, Addr indexAddress, int caseIndex)
    {
        public DisChannel Channel { get; } = channel;

        public bool Send { get; } = send;

        public Addr Value { get; } = value;

        public int ArrayIndex { get; } = arrayIndex;

        public Addr IndexAddress { get; } = indexAddress;

        public int CaseIndex { get; } = caseIndex;

        public bool Ready => Send
            ? Channel.RecvQueue.Count > 0 || Channel.Buffer.Count < Channel.Capacity
            : Channel.SendQueue.Count > 0 || Channel.Buffer.Count > 0;
    }

    private sealed class AltWait(List<AltCase> cases, Addr result)
    {
        public List<AltCase> Cases { get; } = cases;

        public Addr Result { get; } = result;
    }

    private void DoSend(Addr valueAddr, Addr channelAddr)
    {
        var c = GetChannel(channelAddr);
        var value = CopyValue(valueAddr, c.ElementSize);

        if (c.RecvQueue.Count > 0)
        {
            var r = c.RecvQueue.Dequeue();
            // Stryker disable once Statement, String : a queued receiver always has a destination buffer
            if (r.RecvBuffer is null)
                throw new DisRuntimeException("blocked receiver has no buffer");
            Array.Copy(value, 0, r.RecvBuffer, r.RecvOffset, value.Length);
            r.RecvBuffer = null;
            r.Channel = null;
            Wake(r);
            return;
        }

        if (c.Buffer.Count < c.Capacity)
        {
            c.Buffer.Add(value);
            return;
        }

        // Stryker disable once String : RunCore sets _current before executing an instruction
        var p = _current ?? throw new DisRuntimeException("send outside a process");
        p.State = ProcessState.Send;
        p.Channel = c;
        p.PendingValue = value;
        c.SendQueue.Enqueue(p);
    }

    /// <summary>IRECV: source is the channel, destination receives the value.</summary>
    private void DoRecv(Addr channelAddr, Addr destAddr)
    {
        var c = GetChannel(channelAddr);

        if (c.SendQueue.Count > 0)
        {
            var s = c.SendQueue.Dequeue();
            byte[] sent = s.PendingValue!;
            if (c.Buffer.Count > 0)
            {
                StoreValue(destAddr, c.Buffer[0]);
                c.Buffer.RemoveAt(0);
                c.Buffer.Add(sent);
            }
            else StoreValue(destAddr, sent);
            s.PendingValue = null;
            s.Channel = null;
            Wake(s);
            return;
        }

        if (c.Buffer.Count > 0)
        {
            StoreValue(destAddr, c.Buffer[0]);
            c.Buffer.RemoveAt(0);
            return;
        }

        // Stryker disable once String : RunCore sets _current before executing an instruction
        var p = _current ?? throw new DisRuntimeException("recv outside a process");
        p.State = ProcessState.Recv;
        p.Channel = c;
        p.RecvBuffer = destAddr.Buffer;
        p.RecvOffset = destAddr.Offset;
        c.RecvQueue.Enqueue(p);
    }

    /// <summary>
    /// Non-blocking ALT selection over receive cases, in declaration order.
    /// Returns the first ready case index, or -1. (Bytecode IALT needs the
    /// compiler's Alt table + LEA; that is deferred and reported as such.)
    /// </summary>
    public int TrySelectReceive(IReadOnlyList<DisChannel> channels, out byte[]? value)
    {
        for (int i = 0; i < channels.Count; i++)
        {
            var c = channels[i];
            if (c.SendQueue.Count > 0)
            {
                var s = c.SendQueue.Dequeue();
                value = s.PendingValue;
                if (c.Buffer.Count > 0)
                {
                    value = c.Buffer[0];
                    c.Buffer.RemoveAt(0);
                    c.Buffer.Add(s.PendingValue!);
                }
                s.PendingValue = null;
                s.Channel = null;
                Wake(s);
                return i;
            }
            if (c.Buffer.Count > 0)
            {
                value = c.Buffer[0];
                c.Buffer.RemoveAt(0);
                return i;
            }
        }
        value = null;
        return -1;
    }

    // --- operand addressing -------------------------------------------------

    private readonly struct Addr
    {
        public Addr(byte[] buffer, int offset) { Buffer = buffer; Offset = offset; }
        public byte[]? Buffer { get; }
        public int Offset { get; }
    }

    private byte[] FrameData => _frame?.Data
        ?? throw new DisRuntimeException("no current frame");

    private Addr Source(DisInstruction i)
    {
        // Stryker disable once Bitwise : i.Add is a byte, so >> is already a logical shift
        int mode = (i.Add >> 3) & 7;
        return mode switch
        {
            0 => new Addr(_mp, i.Source1!.Value),                       // AMP
            1 => new Addr(FrameData, i.Source1!.Value),                 // AFP
            2 => Immediate(_immS, i.Source1!.Value),                // AIMM
            4 => Indirect(_mp, i.Source1!.Value, i.Source2!.Value),     // AIND|AMP
            5 => Indirect(FrameData, i.Source1!.Value, i.Source2!.Value), // AIND|AFP
            _ => throw new DisRuntimeException($"unsupported source mode {mode}"),
        };
    }

    private Addr Destination(DisInstruction i)
    {
        int mode = i.Add & 7;
        return mode switch
        {
            0 => new Addr(_mp, i.Dest1!.Value),                         // AMP
            1 => new Addr(FrameData, i.Dest1!.Value),                   // AFP
            2 => throw new DisRuntimeException("immediate destination is a branch target"),
            4 => Indirect(_mp, i.Dest1!.Value, i.Dest2!.Value),         // AIND|AMP
            5 => Indirect(FrameData, i.Dest1!.Value, i.Dest2!.Value),   // AIND|AFP
            _ => throw new DisRuntimeException($"unsupported destination mode {mode}"),
        };
    }

    /// <summary>dec.c D00-D3F: AXNON makes the middle alias the destination.</summary>
    private Addr Middle(DisInstruction i)
    {
        return (i.Add & 0xC0) switch
        {
            0x00 => Destination(i),                     // AXNON
            0x40 => Immediate(_immM, i.Middle!.Value), // AXIMM
            0x80 => new Addr(FrameData, i.Middle!.Value),  // AXINF
            0xC0 => new Addr(_mp, i.Middle!.Value),        // AXINM
            // Stryker disable once String : add & 0xC0 only yields the four handled middle modes
            _ => throw new DisRuntimeException("bad middle mode"),
        };
    }

    private Addr Immediate(byte[] scratch, int value)
    {
        Layout.WriteWord(scratch, 0, value);
        return new Addr(scratch, 0);
    }

    /// <summary>dec.c DIND: read a pointer slot, then add the displacement.</summary>
    private Addr Indirect(byte[] buffer, int baseOffset, int displacement)
    {
        int handle = Layout.ReadHandle(buffer, baseOffset);
        if (handle < 0)
            throw new DisRaiseException("dereference of nil");
        if (TryDecodeAddress(handle, out var encoded))
            return new Addr(encoded.Buffer!, encoded.Offset + displacement);
        if (_frames.TryGetValue(handle, out var frame))
            return new Addr(frame.Data, displacement);
        if (Heap.Resolve(handle) is DisOpaque opaque && opaque.Data.Length > 0)
            return new Addr(opaque.Data, displacement);
        var obj = Heap.Resolve(handle)
            ?? throw new DisRuntimeException($"stale heap handle {handle}");
        return obj switch
        {
            DisArray a => new Addr(a.Data, a.Offset + displacement),
            DisAdt d => new Addr(d.Data, displacement),
            DisFd fd => new Addr(fd.Data, displacement),
            _ => throw new DisRuntimeException($"indirect addressing requires array/adt (got {obj.GetType().Name} at pc {_pc - 1})"),
        };
    }

    private int Target(DisInstruction i)
        => i.Dest1 ?? throw new DisRuntimeException("branch without target");

    private static byte RdB(Addr a) => a.Buffer![a.Offset];
    private static void WrB(Addr a, byte v) => a.Buffer![a.Offset] = v;
    private int RdW(Addr a) => Layout.ReadWord(a.Buffer!, a.Offset);
    private void WrW(Addr a, int v) => Layout.WriteWord(a.Buffer!, a.Offset, v);
    private long RdL(Addr a) => Layout.ReadBig(a.Buffer!, a.Offset);
    private void WrL(Addr a, long v) => Layout.WriteBig(a.Buffer!, a.Offset, v);
    private double RdF(Addr a) => Layout.ReadReal(a.Buffer!, a.Offset);
    private void WrF(Addr a, double v) => Layout.WriteReal(a.Buffer!, a.Offset, v);
    private int RdP(Addr a) => Layout.ReadHandle(a.Buffer!, a.Offset);
    private void WrP(Addr a, int v) => Layout.WriteHandle(a.Buffer!, a.Offset, v);
    private short RdS(Addr a) => BitConverter.ToInt16(a.Buffer!, a.Offset);
    private void WrS(Addr a, short v) => BitConverter.TryWriteBytes(a.Buffer!.AsSpan(a.Offset), v);

    // The frame's compiler temps: xec.c's Stmp at NREG words and Dtmp at NREG+2.
    private int TempWord(int slot) => Layout.ReadWord(FrameData, slot * Layout.WordBytes);
    private static int ShiftWord(long value, int amount)
        // Stryker disable once Equality : amount == 0 shifts by zero either way
        => amount >= 0 ? unchecked((int)(value << amount)) : unchecked((int)(value >> -amount));

    private static long ShiftLong(long value, int amount)
        // Stryker disable once Equality : amount == 0 shifts by zero either way
        => amount >= 0 ? value << amount : value >> -amount;

    private DisList? TailOf(Addr destination)
        => Heap.Resolve(RdP(destination)) as DisList;

    private DisList ListOf(Addr a)
    {
        int h = RdP(a);
        if (h < 0)
            throw new DisRaiseException("dereference of nil");
        if (Heap.Resolve(h) is not DisList l)
            throw new DisRuntimeException(
                $"list operand is not a list (handle {h}, " +
                $"{Heap.Resolve(h)?.GetType().Name ?? "nil"}, pc {_pc - 1}, {_module?.Name})");
        return l;
    }

    private static readonly DisString EmptyString = new(Array.Empty<byte>());

    private DisString Str(Addr a)
    {
        int h = RdP(a);
        // A nil string is compared as the empty string (string.c stringcmp).
        if (h == -1) return EmptyString;
        if (Heap.Resolve(h) is not DisString s)
            throw new DisRuntimeException(
                $"string operand is not a string (handle {h}, {Heap.Resolve(h)?.GetType().Name ?? "nil"})");
        return s;
    }

    // --- execution ----------------------------------------------------------

    private void Execute(DisInstruction inst)
    {
        var op = (Opcode)inst.Op;
        switch (op)
        {
            case Opcode.INOP:
            case Opcode.IRUNT:
                return;

            // loads/stores/moves: xec.c:37-53, 277-324
            case Opcode.IMOVB: WrB(Destination(inst), RdB(Source(inst))); return;
            case Opcode.IMOVW: WrW(Destination(inst), RdW(Source(inst))); return;
            case Opcode.IMOVF: WrF(Destination(inst), RdF(Source(inst))); return;
            case Opcode.IMOVL: WrL(Destination(inst), RdL(Source(inst))); return;
            case Opcode.IMOVP: WrP(Destination(inst), RdP(Source(inst))); return;
            case Opcode.IMOVM:
            {
                int n = RdW(Middle(inst));
                var src = Source(inst);
                var dst = Destination(inst);
                if (n < 0 || src.Offset + n > src.Buffer!.Length || dst.Offset + n > dst.Buffer!.Length)
                    throw new DisRuntimeException("MOVM out of bounds");
                Array.Copy(src.Buffer, src.Offset, dst.Buffer, dst.Offset, n);
                return;
            }
            case Opcode.IMOVMP:
            {
                int ti = RdW(Middle(inst));
                var t = _frame!.Module.GetType(ti)
                    ?? throw new DisRuntimeException($"MOVMP unknown type {ti}");
                var src = Source(inst);
                var dst = Destination(inst);
                if (src.Offset + t.Size > src.Buffer!.Length ||
                    dst.Offset + t.Size > dst.Buffer!.Length)
                    throw new DisRuntimeException("MOVMP out of bounds");
                Array.Copy(src.Buffer, src.Offset, dst.Buffer, dst.Offset, t.Size);
                return;
            }

            // arithmetic/logic: xec.c:54-89
            case Opcode.IADDB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) + RdB(Source(inst)))); return;
            case Opcode.IADDW: WrW(Destination(inst), RdW(Middle(inst)) + RdW(Source(inst))); return;
            case Opcode.IADDF: WrF(Destination(inst), RdF(Middle(inst)) + RdF(Source(inst))); return;
            case Opcode.IADDL: WrL(Destination(inst), RdL(Middle(inst)) + RdL(Source(inst))); return;
            case Opcode.ISUBB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) - RdB(Source(inst)))); return;
            case Opcode.ISUBW: WrW(Destination(inst), RdW(Middle(inst)) - RdW(Source(inst))); return;
            case Opcode.ISUBF: WrF(Destination(inst), RdF(Middle(inst)) - RdF(Source(inst))); return;
            case Opcode.ISUBL: WrL(Destination(inst), RdL(Middle(inst)) - RdL(Source(inst))); return;
            case Opcode.IMULB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) * RdB(Source(inst)))); return;
            case Opcode.IMULW: WrW(Destination(inst), unchecked(RdW(Middle(inst)) * RdW(Source(inst)))); return;
            case Opcode.IMULF: WrF(Destination(inst), RdF(Middle(inst)) * RdF(Source(inst))); return;
            case Opcode.IMULL: WrL(Destination(inst), RdL(Middle(inst)) * RdL(Source(inst))); return;
            case Opcode.IDIVB:
            {
                int s = RdB(Source(inst)); if (s == 0) throw new DisRaiseException("zero divide");
                WrB(Destination(inst), (byte)(RdB(Middle(inst)) / s)); return;
            }
            case Opcode.IDIVW:
            {
                int s = RdW(Source(inst)); if (s == 0) throw new DisRaiseException("zero divide");
                int m = RdW(Middle(inst));
                WrW(Destination(inst), (m == int.MinValue && s == -1) ? int.MinValue : m / s); return;
            }
            case Opcode.IDIVL:
            {
                long s = RdL(Source(inst)); if (s == 0) throw new DisRaiseException("zero divide");
                long m = RdL(Middle(inst));
                WrL(Destination(inst), (m == long.MinValue && s == -1) ? long.MinValue : m / s); return;
            }
            case Opcode.IDIVF: WrF(Destination(inst), RdF(Middle(inst)) / RdF(Source(inst))); return;
            case Opcode.IMODB:
            {
                int s = RdB(Source(inst)); if (s == 0) throw new DisRaiseException("zero divide");
                WrB(Destination(inst), (byte)(RdB(Middle(inst)) % s)); return;
            }
            case Opcode.IMODW:
            {
                int s = RdW(Source(inst)); if (s == 0) throw new DisRaiseException("zero divide");
                int m = RdW(Middle(inst));
                WrW(Destination(inst), (m == int.MinValue && s == -1) ? 0 : m % s); return;
            }
            case Opcode.IMODL:
            {
                long s = RdL(Source(inst)); if (s == 0) throw new DisRaiseException("zero divide");
                long m = RdL(Middle(inst));
                WrL(Destination(inst), (m == long.MinValue && s == -1) ? 0L : m % s); return;
            }
            case Opcode.IANDB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) & RdB(Source(inst)))); return;
            case Opcode.IANDW: WrW(Destination(inst), RdW(Middle(inst)) & RdW(Source(inst))); return;
            case Opcode.IANDL: WrL(Destination(inst), RdL(Middle(inst)) & RdL(Source(inst))); return;
            case Opcode.IORB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) | RdB(Source(inst)))); return;
            case Opcode.IORW: WrW(Destination(inst), RdW(Middle(inst)) | RdW(Source(inst))); return;
            case Opcode.IORL: WrL(Destination(inst), RdL(Middle(inst)) | RdL(Source(inst))); return;
            case Opcode.IXORB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) ^ RdB(Source(inst)))); return;
            case Opcode.IXORW: WrW(Destination(inst), RdW(Middle(inst)) ^ RdW(Source(inst))); return;
            case Opcode.IXORL: WrL(Destination(inst), RdL(Middle(inst)) ^ RdL(Source(inst))); return;
            case Opcode.ISHLB: WrB(Destination(inst), (byte)(RdB(Middle(inst)) << RdW(Source(inst)))); return;
            case Opcode.ISHLW: WrW(Destination(inst), RdW(Middle(inst)) << (RdW(Source(inst)) & 31)); return;
            default:
                ExecuteExtended(inst, op);
                return;
        }
    }

    private void ExecuteExtended(DisInstruction inst, Opcode op)
    {
        switch (op)
        {
            case Opcode.ISHRW:
                WrW(Destination(inst), RdW(Middle(inst)) >> (RdW(Source(inst)) & 31)); return;
            case Opcode.ILSRW:
                // Stryker disable once Bitwise : cast to uint makes >> a logical shift
                WrW(Destination(inst), (int)((uint)RdW(Middle(inst)) >> (RdW(Source(inst)) & 31))); return;
            case Opcode.ISHLL:
                WrL(Destination(inst), RdL(Middle(inst)) << (RdW(Source(inst)) & 63)); return;
            case Opcode.ISHRL:
                WrL(Destination(inst), RdL(Middle(inst)) >> (RdW(Source(inst)) & 63)); return;
            case Opcode.ILSRL:
                // Stryker disable once Bitwise : cast to ulong makes >> a logical shift
                WrL(Destination(inst), (long)((ulong)RdL(Middle(inst)) >> (RdW(Source(inst)) & 63))); return;

            case Opcode.INEGF: WrF(Destination(inst), -RdF(Source(inst))); return;

            case Opcode.IALT:
                ExecuteAlt(inst, nonBlocking: false);
                return;
            case Opcode.INBALT:
                ExecuteAlt(inst, nonBlocking: true);
                return;


            case Opcode.ISHRB:
                // Stryker disable once Bitwise : a byte promotes to a non-negative int, so >> is logical
                WrB(Destination(inst), (byte)(RdB(Middle(inst)) >> (RdW(Source(inst)) & 7))); return;
            case Opcode.IMULX:
            {
                int p = TempWord(7);
                long r = (long)RdW(Middle(inst)) * RdW(Source(inst));
                WrW(Destination(inst), ShiftWord(r, p));
                return;
            }

            case Opcode.IDIVX:
            {
                int p = TempWord(7);
                long n = (long)RdW(Middle(inst));
                n = ShiftLong(n, p);
                WrW(Destination(inst), (int)(n / RdW(Source(inst))));
                return;
            }

            case Opcode.ICVTXX:
            {
                int p = RdW(Middle(inst));
                WrW(Destination(inst), ShiftWord((long)RdW(Source(inst)), p));
                return;
            }

            case Opcode.IMULX0:
            {
                int x = RdW(Middle(inst)), y = RdW(Source(inst));
                int p = TempWord(7), a = TempWord(5);
                if (x == 0 || y == 0) { WrW(Destination(inst), 0); return; }
                long r = ShiftLong((long)x * y, p);
                WrW(Destination(inst), (int)(r / a));
                return;
            }

            case Opcode.IDIVX0:
            {
                int x = RdW(Middle(inst)), y = RdW(Source(inst));
                int p = TempWord(7), b = TempWord(5);
                if (x == 0) { WrW(Destination(inst), 0); return; }
                long n = ShiftLong((long)b * x, p);
                WrW(Destination(inst), (int)(n / y));
                return;
            }

            case Opcode.ICVTXX0:
            {
                int x = RdW(Source(inst));
                int p = RdW(Middle(inst)), a = TempWord(5);
                if (x == 0) { WrW(Destination(inst), 0); return; }
                WrW(Destination(inst), (int)(ShiftWord(x, p) / a));
                return;
            }

            case Opcode.IMULX1:
            {
                int x = RdW(Middle(inst)), y = RdW(Source(inst));
                int p = TempWord(7), a = TempWord(5);
                if (x == 0 || y == 0) { WrW(Destination(inst), 0); return; }
                bool vnz = (p & 2) != 0, wnz = (p & 1) != 0;
                p >>= 2;
                int sx = Math.Sign(x), sy = Math.Sign(y);
                long v = 0, w = 0;
                if (vnz)
                {
                    v = a - 1;
                    if (sx != sy) v = -v;
                }

                if (wnz && ((!vnz && sx != sy) || (vnz && sx == sy)))
                    w = (1L << -p) - 1;
                long r = ShiftLong((long)x * y + w, p);
                r += v;
                WrW(Destination(inst), (int)(r / a));
                return;
            }

            case Opcode.IDIVX1:
            {
                int x = RdW(Middle(inst)), y = RdW(Source(inst));
                int p = TempWord(7), b = TempWord(5);
                if (x == 0) { WrW(Destination(inst), 0); return; }
                bool vnz = (p & 2) != 0, wnz = (p & 1) != 0;
                p >>= 2;
                int sx = Math.Sign(x), sy = Math.Sign(y);
                long v = 0, w = 0;
                if (vnz)
                {
                    v = 1;
                    if (sx != sy) v = -v;
                }

                // Stryker disable once Equality : x == 0 already returned, so sx is never zero
                if (wnz && sx < 0) w = (1L << -p) - 1;
                long s = ShiftLong((long)b * x + w, p);
                WrW(Destination(inst), (int)(s / y) + (int)v);
                return;
            }

            case Opcode.ICVTXX1:
            {
                int x = RdW(Source(inst));
                int p = RdW(Middle(inst)), a = TempWord(5);
                if (x == 0) { WrW(Destination(inst), 0); return; }
                bool vnz = (p & 2) != 0, wnz = (p & 1) != 0;
                p >>= 2;
                int sx = Math.Sign(x);
                long v = 0, w = 0;
                if (vnz)
                {
                    v = a - 1;
                    // Stryker disable once Equality : x == 0 already returned, so sx is never zero
                    if (sx < 0) v = -v;
                }

                // Stryker disable once Equality : x == 0 already returned, so sx is never zero
                if (wnz && ((!vnz && sx < 0) || (vnz && sx > 0))) w = (1L << -p) - 1;
                long r = ShiftLong(x + w, p);
                r += v;
                WrW(Destination(inst), (int)(r / a));
                return;
            }

            case Opcode.ICVTFX:
            {
                double v = RdF(Source(inst)) * RdF(Middle(inst));
                // Stryker disable once Equality : at v == 0 both branches truncate to zero
                WrW(Destination(inst), (int)(v < 0 ? v - 0.5 : v + 0.5));
                return;
            }

            case Opcode.ICVTXF:
                WrF(Destination(inst), RdW(Source(inst)) * RdF(Middle(inst)));
                return;

            case Opcode.IEXPW:
            {
                int x = RdW(Middle(inst)), n = RdW(Source(inst));
                // Stryker disable once Equality : exponent zero yields 1 in either branch
                bool inv = n < 0;
                if (inv) n = -n;
                int r = 1;
                while (true)
                {
                    if ((n & 1) != 0) r *= x;
                    // Stryker disable once Bitwise : cast to uint makes >> a logical shift
                    n = (int)((uint)n >> 1);
                    if (n == 0) break;
                    x *= x;
                }

                WrW(Destination(inst), inv ? 1 / r : r);
                return;
            }

            case Opcode.IEXPL:
            {
                long x = RdL(Middle(inst));
                int n = RdW(Source(inst));
                // Stryker disable once Equality : exponent zero yields 1 in either branch
                bool inv = n < 0;
                if (inv) n = -n;
                long r = 1;
                while (true)
                {
                    if ((n & 1) != 0) r *= x;
                    // Stryker disable once Bitwise : cast to uint makes >> a logical shift
                    n = (int)((uint)n >> 1);
                    if (n == 0) break;
                    x *= x;
                }

                WrL(Destination(inst), inv ? 1 / r : r);
                return;
            }

            case Opcode.IEXPF:
            {
                double x = RdF(Middle(inst));
                int n = RdW(Source(inst));
                // Stryker disable once Equality : exponent zero yields 1 in either branch
                bool inv = n < 0;
                if (inv) n = -n;
                double r = 1;
                while (true)
                {
                    if ((n & 1) != 0) r *= x;
                    // Stryker disable once Bitwise : cast to uint makes >> a logical shift
                    n = (int)((uint)n >> 1);
                    if (n == 0) break;
                    x *= x;
                }

                WrF(Destination(inst), inv ? 1 / r : r);
                return;
            }


            // conversions: xec.c:47-52, 121-147
            case Opcode.ICVTBW: WrW(Destination(inst), RdB(Source(inst))); return;
            case Opcode.ICVTWB: WrB(Destination(inst), (byte)RdW(Source(inst))); return;
            case Opcode.ICVTWF: WrF(Destination(inst), RdW(Source(inst))); return;
            case Opcode.ICVTFW:
            {
                double f = RdF(Source(inst));
                // Stryker disable once Equality : at f == 0 both branches truncate to zero
                WrW(Destination(inst), (int)(f < 0 ? f - .5 : f + .5)); return;
            }
            case Opcode.ICVTWL: WrL(Destination(inst), RdW(Source(inst))); return;
            case Opcode.ICVTLW: WrW(Destination(inst), unchecked((int)RdL(Source(inst)))); return;
            case Opcode.ICVTLF: WrF(Destination(inst), RdL(Source(inst))); return;
            case Opcode.ICVTFL:
            {
                double f = RdF(Source(inst));
                // Stryker disable once Equality : at f == 0 both branches truncate to zero
                WrL(Destination(inst), (long)(f < 0 ? f - .5 : f + .5)); return;
            }
            case Opcode.ICVTWS: WrS(Destination(inst), (short)RdW(Source(inst))); return;
            case Opcode.ICVTSW: WrW(Destination(inst), RdS(Source(inst))); return;
            case Opcode.ICVTRF: WrF(Destination(inst), BitConverter.Int32BitsToSingle(RdW(Source(inst)))); return;
            case Opcode.ICVTFR: WrW(Destination(inst), BitConverter.SingleToInt32Bits((float)RdF(Source(inst)))); return;

            // comparisons/branches: xec.c:90-119
            case Opcode.IBEQB: if (RdB(Source(inst)) == RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBNEB: if (RdB(Source(inst)) != RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLTB: if (RdB(Source(inst)) < RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLEB: if (RdB(Source(inst)) <= RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGTB: if (RdB(Source(inst)) > RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGEB: if (RdB(Source(inst)) >= RdB(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBEQW: if (RdW(Source(inst)) == RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBNEW: if (RdW(Source(inst)) != RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLTW: if (RdW(Source(inst)) < RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLEW: if (RdW(Source(inst)) <= RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGTW: if (RdW(Source(inst)) > RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGEW: if (RdW(Source(inst)) >= RdW(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBEQL: if (RdL(Source(inst)) == RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBNEL: if (RdL(Source(inst)) != RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLTL: if (RdL(Source(inst)) < RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLEL: if (RdL(Source(inst)) <= RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGTL: if (RdL(Source(inst)) > RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGEL: if (RdL(Source(inst)) >= RdL(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBEQF: if (RdF(Source(inst)) == RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBNEF: if (RdF(Source(inst)) != RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLTF: if (RdF(Source(inst)) < RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBLEF: if (RdF(Source(inst)) <= RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGTF: if (RdF(Source(inst)) > RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBGEF: if (RdF(Source(inst)) >= RdF(Middle(inst))) _pc = Target(inst); return;
            case Opcode.IBEQC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) == 0) _pc = Target(inst); return;
            case Opcode.IBNEC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) != 0) _pc = Target(inst); return;
            case Opcode.IBLTC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) < 0) _pc = Target(inst); return;
            case Opcode.IBLEC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) <= 0) _pc = Target(inst); return;
            case Opcode.IBGTC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) > 0) _pc = Target(inst); return;
            case Opcode.IBGEC: if (StringCompare(Str(Source(inst)), Str(Middle(inst))) >= 0) _pc = Target(inst); return;

            // addresses, lengths, allocation: xec.c:222-276, 303-456, 813-836
            case Opcode.ILENA:
            {
                int h = RdP(Source(inst));
                var a = Heap.Resolve(h) as DisArray;
                WrW(Destination(inst), a?.Length ?? 0); return;
            }
            case Opcode.ILENC:
            {
                int h = RdP(Source(inst));
                WrW(Destination(inst), (Heap.Resolve(h) as DisString)?.Length ?? 0); return;
            }
            case Opcode.ILENL:
            {
                int h = RdP(Source(inst));
                int n = 0;
                for (var l = Heap.Resolve(h) as DisList; l is not null; l = l.Tail) n++;
                WrW(Destination(inst), n); return;
            }
            case Opcode.INEW:
            case Opcode.INEWZ:
            {
                int ti = RdW(Source(inst));
                var t = _frame!.Module.GetType(ti)
                    ?? throw new DisRuntimeException($"NEW unknown type {ti}");
                var adt = Heap.AllocateAdt(t);
                WrP(Destination(inst), adt.Handle); return;
            }
            case Opcode.INEWA:
            case Opcode.INEWAZ:
            {
                int ti = RdW(Middle(inst));
                var t = _frame!.Module.GetType(ti)
                    ?? throw new DisRuntimeException($"NEWA unknown type {ti}");
                int n = RdW(Source(inst));
                if (n < 0)
                    throw new DisRaiseException("negative array size");
                var a = Heap.AllocateArray(t, n);
                WrP(Destination(inst), a.Handle); return;
            }

            // module linkage: xec.c:726-812
            case Opcode.ILOAD: LoadModuleRef(inst); return;
            case Opcode.IMFRAME: MakeModuleFrame(inst); return;
            case Opcode.IMCALL: ModuleCall(inst); return;
            case Opcode.IMNEWZ:
            {
                var mr = GetModuleRef(Source(inst));
                if (mr.Instance is null)
                    throw new DisRuntimeException("IMNEWZ module is not loaded");
                int ti = RdW(Middle(inst));
                var type = mr.Instance.Module.GetType(ti)
                    ?? throw new DisRuntimeException($"IMNEWZ unknown type {ti}");
                WrP(Destination(inst), Heap.AllocateAdt(type).Handle);
                return;
            }
            case Opcode.IMSPAWN:
            {
                var mr = GetModuleRef(Source(inst));
                int o = RdW(Middle(inst));
                if (mr.Instance is null || o < 0 || o >= mr.Instance.Links.Count)
                    throw new DisRuntimeException("IMSPAWN bad link index");
                var link = mr.Instance.Links[o];
                if (link.Native is not null || link.Module is null)
                    throw new DisRuntimeException("IMSPAWN target is not a Dis function");
                var frame = AllocateFrame(link.FrameType, link.Module);
                frame.Instance = mr.Instance;
                var child = NewProg(_current, link.Module, mr.Instance.Mp, frame, link.Pc);
                _processes.Add(child);
                _ready.Enqueue(child);
                return;
            }

            // arrays and strings: xec.c slicea/slicela, string.c slicec
            case Opcode.ISLICEA:
            {
                int end = RdW(Middle(inst));
                int start = RdW(Source(inst));
                int h = RdP(Destination(inst));
                var source = Heap.Resolve(h) as DisArray;
                int n = end - start;
                if (source is null)
                {
                    if (n == 0) return;
                    throw new DisRaiseException("dereference of nil");
                }
                if (start < 0 || end < start || end > source.Length)
                    throw new DisRaiseException("array bounds error");
                WrP(Destination(inst), Heap.AllocateSlice(source, start, n).Handle);
                return;
            }
            case Opcode.ISLICELA:
            {
                int h = RdP(Source(inst));
                var source = Heap.Resolve(h) as DisArray;
                if (source is null) return;
                int hd = RdP(Destination(inst));
                var destination = Heap.Resolve(hd) as DisArray;
                if (destination is null)
                    throw new DisRaiseException("dereference of nil");
                int start = RdW(Middle(inst));
                if (start < 0 || start + source.Length > destination.Length)
                    throw new DisRaiseException("array bounds error");
                int size = destination.ElementType.Size;
                Array.Copy(source.Data, source.Offset, destination.Data,
                    destination.Offset + start * size, source.Length * size);
                return;
            }
            case Opcode.ISLICEC:
            {
                int start = RdW(Source(inst));
                int end = RdW(Middle(inst));
                int h = RdP(Destination(inst));
                var source = Heap.Resolve(h) as DisString;
                if (source is null)
                {
                    if (start == 0 && end == 0)
                    {
                        WrP(Destination(inst), -1);
                        return;
                    }
                    throw new DisRaiseException("array bounds error");
                }
                if (start < 0 || end < start || end > source.Length)
                    throw new DisRaiseException("array bounds error");
                int n = end - start;
                if (n == 0)
                {
                    WrP(Destination(inst), -1);
                    return;
                }
                WrP(Destination(inst), Heap.Keep(source.Slice(start, end)).Handle);
                return;
            }

            // strings and lists: xec.c:26-38, 1073-1197; string.c
            case Opcode.IADDC:
            {
                var a = Str(Middle(inst));
                var b = Str(Source(inst));
                WrP(Destination(inst), Heap.Keep(a.Append(b)).Handle);
                return;
            }
            case Opcode.ICVTCA:
            {
                var utf8 = Str(Source(inst)).Bytes;
                var a = Heap.AllocateArray(BuiltinByte(), utf8.Length);
                Array.Copy(utf8, a.Data, utf8.Length);
                WrP(Destination(inst), a.Handle);
                return;
            }
            case Opcode.ICVTAC:
            {
                int h = RdP(Source(inst));
                if (h < 0) { WrP(Destination(inst), -1); return; }
                if (Heap.Resolve(h) is not DisArray a)
                    throw new DisRuntimeException("CVTAC source is not an array");
                var bytes = new byte[a.Length];
                Array.Copy(a.Data, a.Offset, bytes, 0, a.Length);
                WrP(Destination(inst), Heap.NewStringBytes(bytes).Handle);
                return;
            }
            case Opcode.ICVTWC:
                WrP(Destination(inst), Heap.NewString(RdW(Source(inst)).ToString(
                    System.Globalization.CultureInfo.InvariantCulture)).Handle);
                return;
            case Opcode.ICVTLC:
                WrP(Destination(inst), Heap.NewString(RdL(Source(inst)).ToString(
                    System.Globalization.CultureInfo.InvariantCulture)).Handle);
                return;
            case Opcode.ICVTFC:
                WrP(Destination(inst), Heap.NewString(RdF(Source(inst)).ToString(
                    System.Globalization.CultureInfo.InvariantCulture)).Handle);
                return;
            case Opcode.ICVTCW:
            {
                int h = RdP(Source(inst));
                var s = h < 0 ? EmptyString : Heap.Resolve(h) as DisString;
                // strtol's long is 32 bits in 32-bit emu and 64 in 64-bit emu, whose word keeps
                // the low 32 bits of what it read.
                WrW(Destination(inst), s is null ? 0 : WordSize == WordSize.Bits64
                    ? unchecked((int)StringNumbers.Integer(s.ToString(), long.MinValue, long.MaxValue))
                    : (int)StringNumbers.Integer(s.ToString(), int.MinValue, int.MaxValue));
                return;
            }
            case Opcode.ICVTCL:
            {
                int h = RdP(Source(inst));
                var s = h < 0 ? EmptyString : Heap.Resolve(h) as DisString;
                WrL(Destination(inst), s is null ? 0 : StringNumbers.Integer(s.ToString(), long.MinValue, long.MaxValue, wrap: WordSize == WordSize.Bits32));
                return;
            }
            case Opcode.ICVTCF:
            {
                int h = RdP(Source(inst));
                var s = h < 0 ? EmptyString : Heap.Resolve(h) as DisString;
                WrF(Destination(inst), s is null ? 0 : StringNumbers.Real(s.ToString()));
                return;
            }
            case Opcode.ISELF:
            {
                var mr = Heap.NewModuleRef(_frame!.Module.Name, _frame.Instance);
                WrP(Destination(inst), mr.Handle);
                return;
            }
            case Opcode.IECLR:
                return;
            case Opcode.IMOVPC:
                WrP(Destination(inst), RdP(Source(inst)));
                return;
            case Opcode.ITCMP:
                return;

            case Opcode.IINDC:
            {
                int h = RdP(Source(inst));
                if (h < 0)
                    throw new DisRaiseException("dereference of nil");
                var s = Heap.Resolve(h) as DisString
                    ?? throw new DisRuntimeException("INDC source is not a string");
                int i = RdW(Middle(inst));
                if (i < 0 || i >= s.Length)
                    throw new DisRaiseException("array bounds error");
                WrW(Destination(inst), s[i]);
                return;
            }
            case Opcode.IINSC:
            {
                int di = Destination(inst).Offset;
                int dh = Layout.ReadHandle(Destination(inst).Buffer!, di);
                var s = Heap.Resolve(dh) as DisString;
                if (dh >= 0 && s is null)
                    throw new DisRuntimeException("INSC destination is not a string");
                s ??= EmptyString;
                int index = RdW(Middle(inst));
                int value = RdW(Source(inst));
                if (index < 0 || index > s.Length)
                    throw new DisRaiseException("array bounds error");
                WrP(Destination(inst), Heap.Keep(s.With(index, value)).Handle);
                return;
            }
            case Opcode.ITAIL:
            {
                int h = RdP(Source(inst));
                if (h < 0)
                    throw new DisRaiseException("dereference of nil");
                var l = Heap.Resolve(h) as DisList
                    ?? throw new DisRuntimeException("TAIL source is not a list");
                WrP(Destination(inst), l.Tail?.Handle ?? -1);
                return;
            }
            case Opcode.IHEADP:
            {
                var l = ListOf(Source(inst));
                if (l.HeadData is not null)
                {
                    WrP(Destination(inst), Layout.ReadHandle(l.HeadData, 0));
                    return;
                }
                if (l.Head.Reference is null)
                {
                    WrP(Destination(inst), -1);
                    return;
                }
                WrP(Destination(inst), l.Head.Reference.Handle);
                return;
            }
            case Opcode.IHEADB:
            {
                var l = ListOf(Source(inst));
                WrB(Destination(inst), l.HeadData is { Length: > 0 } raw
                    ? raw[0] : l.Head.AsByte);
                return;
            }
            case Opcode.IHEADW:
            {
                var l = ListOf(Source(inst));
                WrW(Destination(inst), l.HeadData is { Length: >= 4 } raw
                    ? Layout.ReadWord(raw, 0) : l.Head.AsInt);
                return;
            }
            case Opcode.IHEADL:
            {
                var l = ListOf(Source(inst));
                WrL(Destination(inst), l.HeadData is { Length: >= 8 } raw
                    ? Layout.ReadBig(raw, 0) : l.Head.AsBig);
                return;
            }
            case Opcode.IHEADF:
            {
                var l = ListOf(Source(inst));
                WrF(Destination(inst), l.HeadData is { Length: >= 8 } raw
                    ? Layout.ReadReal(raw, 0) : l.Head.AsReal);
                return;
            }
            case Opcode.IHEADM:
            {
                int n = RdW(Middle(inst));
                var l = ListOf(Source(inst));
                if (l.HeadData is null || n < 0 || n > l.HeadData.Length)
                    throw new DisRuntimeException("HEADM of non-raw head");
                var d = Destination(inst);
                Array.Copy(l.HeadData, 0, d.Buffer!, d.Offset, n);
                return;
            }
            case Opcode.IHEADMP:
            {
                int ti = RdW(Middle(inst));
                var t = _frame!.Module.GetType(ti)
                    ?? throw new DisRuntimeException($"HEADMP unknown type {ti}");
                var l = ListOf(Source(inst));
                if (l.HeadData is null || t.Size > l.HeadData.Length)
                    throw new DisRuntimeException("HEADMP of non-raw head");
                var d = Destination(inst);
                Array.Copy(l.HeadData, 0, d.Buffer!, d.Offset, t.Size);
                return;
            }
            case Opcode.ICONSB:
            {
                var tail = TailOf(Destination(inst));
                WrP(Destination(inst), Heap.Cons(DisValue.FromByte(RdB(Source(inst))),
                    tail, BuiltinByte()).Handle);
                return;
            }
            case Opcode.ICONSW:
            {
                var tail = TailOf(Destination(inst));
                WrP(Destination(inst), Heap.Cons(DisValue.FromInt(RdW(Source(inst))),
                    tail, BuiltinWord()).Handle);
                return;
            }
            case Opcode.ICONSL:
            {
                var tail = TailOf(Destination(inst));
                WrP(Destination(inst), Heap.Cons(DisValue.FromBig(RdL(Source(inst))),
                    tail, BuiltinBig()).Handle);
                return;
            }
            case Opcode.ICONSF:
            {
                var tail = TailOf(Destination(inst));
                WrP(Destination(inst), Heap.Cons(DisValue.FromReal(RdF(Source(inst))),
                    tail, BuiltinReal()).Handle);
                return;
            }
            case Opcode.ICONSM:
            {
                int n = RdW(Middle(inst));
                var src = Source(inst);
                if (n < 0 || src.Buffer is null || src.Offset + n > src.Buffer.Length)
                    throw new DisRuntimeException("CONSM of invalid head");
                var raw = new byte[n];
                Array.Copy(src.Buffer, src.Offset, raw, 0, n);
                WrP(Destination(inst), Heap.ConsRaw(raw, null,
                    TailOf(Destination(inst))).Handle);
                return;
            }
            case Opcode.ICONSMP:
            {
                int ti = RdW(Middle(inst));
                var t = _frame!.Module.GetType(ti)
                    ?? throw new DisRuntimeException($"CONSMP unknown type {ti}");
                var src = Source(inst);
                if (src.Buffer is null || src.Offset + t.Size > src.Buffer.Length)
                    throw new DisRuntimeException("CONSMP of invalid head");
                var raw = new byte[t.Size];
                Array.Copy(src.Buffer, src.Offset, raw, 0, t.Size);
                WrP(Destination(inst), Heap.ConsRaw(raw, t,
                    TailOf(Destination(inst))).Handle);
                return;
            }
            case Opcode.ICONSP:
            {
                int dh = RdP(Destination(inst));
                var tail = Heap.Resolve(dh) as DisList;
                int sh = RdP(Source(inst));
                var head = sh < 0 ? DisValue.Nil : DisValue.FromReference(
                    Heap.Resolve(sh) ?? throw new DisRuntimeException("CONSP stale pointer"));
                var cell = Heap.Cons(head, tail, BuiltinPointer());
                WrP(Destination(inst), cell.Handle);
                return;
            }
            case Opcode.IRAISE:
                throw new DisRaiseException(Str(Source(inst)).ToString());

            // addresses/indices: xec.c:222-276, 39-42
            case Opcode.ILEA: WrP(Destination(inst), EncodeAddress(Source(inst))); return;
            case Opcode.IINDX:
            case Opcode.IINDW:
            case Opcode.IINDB:
            case Opcode.IINDF:
            case Opcode.IINDL:
            {
                int h = RdP(Source(inst));
                if (Heap.Resolve(h) is not DisArray a)
                {
                    if (h < 0)
                        throw new DisRaiseException("array bounds error");
                    throw new DisRuntimeException("index source is not an array");
                }
                int index = (inst.Add & 7) == 2
                    ? inst.Dest1!.Value
                    : RdW(Destination(inst));
                if (index < 0 || index >= a.Length)
                    throw new DisRaiseException("array bounds error");
                int elemSize = op switch
                {
                    Opcode.IINDW => Layout.WordBytes,
                    Opcode.IINDB => 1,
                    Opcode.IINDF => 8,
                    Opcode.IINDL => 8,
                    _ => a.ElementType.Size,
                };
                WrW(Middle(inst), EncodeAddress(new Addr(a.Data, a.Offset + index * elemSize)));
                return;
            }

            // channels: xec.c:457-524, 949-1025
            case Opcode.INEWCB: NewChannel(inst, BuiltinByte()); return;
            case Opcode.INEWCW: NewChannel(inst, BuiltinWord()); return;
            case Opcode.INEWCF: NewChannel(inst, BuiltinReal()); return;
            case Opcode.INEWCL: NewChannel(inst, BuiltinBig()); return;
            case Opcode.INEWCP: NewChannel(inst, BuiltinPointer()); return;
            case Opcode.INEWCM:
            {
                int capacity = (inst.Add & 0xC0) != 0 ? RdW(Middle(inst)) : 0;
                int size = RdW(Source(inst));
                var c = Heap.NewChannel(new DisTypeDescriptor
                {
                    Id = -1, Size = size, PointerMap = Array.Empty<byte>(), FileOffset = 0,
                }, capacity);
                WrP(Destination(inst), c.Handle); return;
            }
            case Opcode.INEWCMP:
            {
                int capacity = (inst.Add & 0xC0) != 0 ? RdW(Middle(inst)) : 0;
                int ti = RdW(Source(inst));
                var et = _frame!.Module.GetType(ti)
                    ?? throw new DisRuntimeException($"NEWCMP unknown type {ti}");
                var c = Heap.NewChannel(et, capacity);
                WrP(Destination(inst), c.Handle); return;
            }
            case Opcode.ISEND:
                DoSend(Source(inst), Destination(inst)); return;
            case Opcode.IRECV:
                DoRecv(Source(inst), Destination(inst)); return;

            // frames/calls: xec.c:340-396, 657-725
            case Opcode.IFRAME:
            {
                int ti = inst.Source1 ?? throw new DisRuntimeException("FRAME without type");
                var t = _frame!.Module.GetType(ti)
                    ?? throw new DisRuntimeException($"FRAME unknown type {ti}");
                WrP(Destination(inst), AllocateFrame(t, _frame.Module).Handle); return;
            }
            case Opcode.ISPAWN:
            {
                int h = RdP(Source(inst));
                if (!_frames.TryGetValue(h, out var sourceFrame))
                    throw new DisRuntimeException("SPAWN source is not a frame");
                var childFrame = AllocateFrame(sourceFrame.Type, sourceFrame.Module);
                Array.Copy(sourceFrame.Data, childFrame.Data, sourceFrame.Data.Length);
                childFrame.SavedFp = -1;
                var child = NewProg(_current, sourceFrame.Module, _mp, childFrame, Target(inst));
                _processes.Add(child);
                _ready.Enqueue(child);
                return;
            }
            case Opcode.ICALL:
            {
                int h = RdP(Source(inst));
                if (!_frames.TryGetValue(h, out var callee))
                    throw new DisRuntimeException("CALL target is not a frame");
                callee.SavedPc = _pc;
                callee.SavedFp = _frame!.Handle;
                _frame = callee;
                _pc = Target(inst);
                return;
            }
            case Opcode.IRET:
            {
                var f = _frame!;
                if (f.SavedFp == -1)
                {
                    // Only the initial process ends the VM; a spawned process
                    // simply terminates (xec.c:696-725 leaves the scheduler to
                    // delprog the finished Prog). With EndWithLastProg the initial
                    // Prog ends like any other (docs/HOSTING.md H2).
                    if (ReferenceEquals(_current, _mainProcess) && !EndWithLastProg)
                        _halted = true;
                    else if (_current is not null)
                        _current.State = ProcessState.Done;
                    return;
                }
                if (!_frames.TryGetValue(f.SavedFp, out var caller))
                    throw new DisRuntimeException("RET to missing frame");
                _frame = caller;
                _pc = f.SavedPc;
                if (f.SavedMp is not null)
                {
                    _mp = f.SavedMp;
                    _module = f.SavedModule!;
                }
                return;
            }
            case Opcode.ICASE:
            {
                var table = Destination(inst);
                int w = Layout.WordBytes;
                int n = Layout.ReadWord(table.Buffer!, table.Offset);
                int value = RdW(Source(inst));
                // n at offset 0, n entries of (lo, hi, pc), then the default pc.
                int pc = Layout.ReadWord(table.Buffer!, table.Offset + w + n * 3 * w);
                for (int i = 0; i < n; i++)
                {
                    int at = table.Offset + w + i * 3 * w;
                    int lo = Layout.ReadWord(table.Buffer!, at);
                    int hi = Layout.ReadWord(table.Buffer!, at + w);
                    // The compiler stores [lo, hi+1); xec.c tests v >= hi.
                    if (value >= lo && value < hi)
                    {
                        pc = Layout.ReadWord(table.Buffer!, at + 2 * w);
                        break;
                    }
                }
                _pc = pc;
                return;
            }
            case Opcode.ICASEC:
            {
                var table = Destination(inst);
                int w = Layout.WordBytes;
                int n = Layout.ReadWord(table.Buffer!, table.Offset);
                var value = Str(Source(inst));
                int pc = Layout.ReadWord(table.Buffer!, table.Offset + w + n * 3 * w);
                for (int i = 0; i < n; i++)
                {
                    int at = table.Offset + w + i * 3 * w;
                    int loHandle = Layout.ReadHandle(table.Buffer!, at);
                    int hiHandle = Layout.ReadHandle(table.Buffer!, at + w);
                    var lo = loHandle < 0 ? EmptyString
                        : Heap.Resolve(loHandle) as DisString;
                    if (lo is null) continue;
                    bool match;
                    if (hiHandle < 0)
                    {
                        match = StringCompare(value, lo) == 0;
                    }
                    else
                    {
                        var hi = Heap.Resolve(hiHandle) as DisString;
                        match = hi is not null &&
                            StringCompare(value, lo) >= 0 &&
                            StringCompare(value, hi) <= 0;
                    }
                    if (match)
                    {
                        pc = Layout.ReadWord(table.Buffer!, at + 2 * w);
                        break;
                    }
                }
                _pc = pc;
                return;
            }
            case Opcode.ICASEL:
            {
                var table = Destination(inst);
                int w = Layout.WordBytes;
                int n = Layout.ReadWord(table.Buffer!, table.Offset);
                long value = RdL(Source(inst));
                int pc = Layout.ReadWord(table.Buffer!, table.Offset + 2 * w + n * 6 * w);
                for (int i = 0; i < n; i++)
                {
                    int at = table.Offset + 2 * w + i * 6 * w;
                    long lo = Layout.ReadBig(table.Buffer!, at);
                    long hi = Layout.ReadBig(table.Buffer!, at + 8);
                    if (value >= lo && value < hi)
                    {
                        pc = Layout.ReadWord(table.Buffer!, at + 4 * w);
                        break;
                    }
                }
                _pc = pc;
                return;
            }
            case Opcode.IGOTO:
            {
                var table = Destination(inst);
                int index = RdW(Source(inst));
                _pc = Layout.ReadWord(table.Buffer!,
                    table.Offset + index * Layout.WordBytes);
                return;
            }
            case Opcode.IJMP: _pc = Target(inst); return;
            case Opcode.IEXIT:
                // EXIT ends the current Prog. Only the initial Prog ends the VM,
                // and with EndWithLastProg not even that (docs/HOSTING.md H2).
                if (ReferenceEquals(_current, _mainProcess) && !EndWithLastProg)
                    _halted = true;
                else if (_current is not null)
                    _current.State = ProcessState.Done;
                return;

            default:
                throw new DisExecutionException(inst.Index, inst.Op,
                    $"opcode {op} is not implemented in this build ({_module?.Name})");
        }
    }

    private static int StringCompare(DisString a, DisString b)
        => DisString.Compare(a, b);
}
