using System.Text;
using System.IO.Pipelines;

namespace DisVM;

/// <summary>
/// Minimal Sys module for v1: print/fprint, sleep, fildes and file
/// open/read/write/create/seek against a sandboxed host directory, plus
/// exit. Function names/signatures match the Sys entries in
/// libinterp/sysmod.h; frame argument offsets follow libinterp/runt.h.
/// </summary>
public static class SysNative
{
    public const int OREAD = 0;
    public const int OWRITE = 1;
    public const int ORDWR = 2;
    public const int OTRUNC = 16;

    /// <summary>
    /// Builds the v1 native Sys module. All output goes to
    /// <paramref name="output"/>; file operations are confined to
    /// <paramref name="sandboxRoot"/>.
    /// </summary>
    /// <returns>A module bindable with <see cref="DisVm.RegisterNativeModule"/>.</returns>
    /// <summary>
    /// The signature of every Sys function this module exports with one, as
    /// libinterp/sysmod.h's Runtab gives it (generated from module/sys.m; link.c's
    /// linkm compares name and signature). A host's own $Sys exports these
    /// (docs/HOSTING.md H4.1).
    /// </summary>
    public static IReadOnlyDictionary<string, int> Signatures { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["fildes"] = unchecked((int)0x1478f993),
        ["print"] = unchecked((int)0xac849033),
        ["fprint"] = unchecked((int)0xf46486c8),
        ["sleep"] = unchecked((int)0xe67bf126),
        ["open"] = unchecked((int)0x8f477f99),
        ["create"] = unchecked((int)0x54db77d9),
        ["read"] = 0x7cfef557,
        ["write"] = 0x7cfef557,
        ["sprint"] = 0x4c0624b6,
        ["aprint"] = 0x77442d46,
        ["millisec"] = 0x616977e8,
        ["seek"] = unchecked((int)0xaeccaddb),
        ["byte2char"] = 0x3d6094f9,
        ["char2byte"] = 0x2ba5ab41,
        ["pctl"] = 0x5df27fb,
        ["dup"] = 0x6584767b,
        ["chdir"] = unchecked((int)0xc6935858),
        ["remove"] = unchecked((int)0xc6935858),
        ["tokenize"] = 0x57338f20,
        ["stat"] = 0x319328dd,
        ["fstat"] = unchecked((int)0xda4499c2),
        ["dirread"] = 0x72210d71,
        ["bind"] = 0x66326d91,
        ["mount"] = 0x74c17b3a,
        ["export"] = 0x6fc6dc03,
        ["unmount"] = 0x21e337e3,
        ["wstat"] = 0x56b02096,
        ["fwstat"] = 0x50a6c7e0,
        ["stream"] = unchecked((int)0xb9e8f9ea),
        ["fd2path"] = 0x749c6042,
        ["iounit"] = 0x5583b730,
        ["fversion"] = unchecked((int)0xfe9c0a06),
        ["utfbytes"] = 0x1d4a1f4,
        ["pread"] = 0x9d8aac6,
        ["pipe"] = 0x1f2c52ea,
        ["pwrite"] = 0x9d8aac6,
        ["readn"] = 0x7cfef557,
        ["werrstr"] = unchecked((int)0xc6935858),
    };

    private static DisNativeModule Sig(this DisNativeModule m, string name, DisNativeFunction fn)
        => m.Export(name, Signatures[name], fn);

    /// <summary>
    /// Exports onto <paramref name="module"/> the Sys functions that need no kernel:
    /// sprint, aprint, byte2char, char2byte, utfbytes and tokenize, with their
    /// signatures (docs/HOSTING.md H4.2).
    /// </summary>
    public static DisNativeModule AddPure(DisNativeModule module) => module
        .Sig("sprint", SysState.Sprint)
        .Sig("aprint", SysState.Aprint)
        .Sig("byte2char", SysState.Byte2Char)
        .Sig("char2byte", SysState.Char2Byte)
        .Sig("utfbytes", SysState.UtfBytes)
        .Sig("tokenize", SysState.Tokenize);

    /// <summary>
    /// The text print, fprint and sprint produce for <paramref name="format"/>, with the
    /// arguments from native argument <paramref name="firstArg"/> on; %r is
    /// <see cref="DisVm.LastError"/> (docs/HOSTING.md H4.3).
    /// </summary>
    public static string Format(DisVm vm, DisFrame frame, string format, int firstArg)
        => SysState.Format(vm, frame, format, firstArg);

    public static DisNativeModule Create(TextWriter output, string? sandboxRoot = null, Stream? stdin = null)
    {
        var sys = new SysState(output, sandboxRoot ?? Directory.GetCurrentDirectory(), stdin ?? Console.OpenStandardInput());
        // fildes is a real Sys function and is required by every command
        // that talks to stdin/stdout (echo, cat); see module/sys.m.
        return AddPure(new DisNativeModule("Sys"))
            .Sig("fildes", sys.Fildes)
            .Sig("print", sys.Print)
            .Sig("fprint", sys.Fprint)
            .Sig("sleep", sys.Sleep)
            .Sig("open", sys.Open)
            .Sig("create", sys.Create)
            .Sig("read", sys.Read)
            .Sig("write", sys.Write)
            .Sig("millisec", sys.Millisec)
            .Sig("seek", sys.Seek)
            .Sig("pctl", sys.Pctl)
            .Sig("dup", sys.Dup)
            .Sig("chdir", sys.Chdir)
            .Sig("remove", sys.Remove)
            .Sig("stat", sys.Stat)
            .Sig("fstat", sys.Stat)
            .Sig("dirread", sys.Dirread)
            .Sig("bind", sys.Bind)
            .Sig("mount", sys.Namespace)
            .Sig("export", sys.Namespace)
            .Sig("unmount", sys.Unmount)
            .Sig("wstat", sys.Namespace)
            .Sig("fwstat", sys.Namespace)
            .Sig("stream", sys.Namespace)
            .Sig("fd2path", sys.Fd2Path)
            .Sig("iounit", sys.Iounit)
            .Sig("fversion", sys.Fversion)
            .Sig("pread", sys.Pread)
            .Sig("pipe", sys.Pipe)
            .Sig("pwrite", sys.Pwrite)
            .Sig("readn", sys.Readn)
            .Sig("werrstr", sys.Werrstr)
            .Export("dial", sys.Dial)
            // close/exit are host extensions: purgatorio-64/module/sys.m has
            // neither; real Limbo reports status with raise "fail:...".
            .Export("close", sys.Close)
            .Export("exit", sys.Exit);
    }

    private sealed class SysState
    {
        private readonly TextWriter _out;
        private readonly string _root;
        private readonly Stream _stdin;
        private readonly Dictionary<int, DisFd> _fds = new();
        private readonly List<(string From, string To, int Flags)> _binds = [];
        private int _nextFd = 3;

        public SysState(TextWriter output, string root, Stream stdin)
        {
            _out = output;
            _root = Path.GetFullPath(root);
            _stdin = stdin;
        }

        private string ResolveBind(string path)
        {
            foreach (var bind in _binds)
            {
                if (bind.To == "/" || path == bind.To || path.StartsWith(bind.To + "/", StringComparison.Ordinal))
                {
                    string rest = path.Length == bind.To.Length ? "" : path[bind.To.Length..];
                    return bind.From.TrimEnd('/') + rest;
                }
            }

            return path;
        }

        private string HostPath(string sandboxPath)
        {
            string p = ResolveBind(sandboxPath).Replace('\\', '/');
            while (p.StartsWith('/')) p = p[1..];
            var full = Path.GetFullPath(Path.Combine(_root, p));
            if (!full.StartsWith(_root, StringComparison.Ordinal))
                throw new DisRuntimeException($"path escapes sandbox: {sandboxPath}");
            return full;
        }

        public void Fildes(DisVm vm, DisFrame frame)
        {
            int n = vm.ReadArgWord(frame, 0);
            DisFd fd = n switch
            {
                0 => vm.Heap.NewFd(0, true, false, stream: _stdin),
                1 => vm.Heap.NewFd(1, false, true, writer: _out),
                2 => vm.Heap.NewFd(2, false, true, writer: _out),
                _ => vm.Heap.NewFd(n, true, true),
            };
            _fds[n] = fd;
            vm.SetReturnHandle(frame, fd.Handle);
        }

        public void Print(DisVm vm, DisFrame frame)
        {
            string s = Format(vm, frame, vm.ReadArgString(frame, 0) ?? "", 1);
            _out.Write(s);
        }

        public void Fprint(DisVm vm, DisFrame frame)
        {
            var fd = vm.ReadArgRef(frame, 0) as DisFd
                ?? throw new DisRuntimeException("Sys->fprint: bad fd");
            string s = Format(vm, frame, vm.ReadArgString(frame, 1) ?? "", 2);
            if (fd.P9 is { } p9)
            {
                var bytes = Encoding.UTF8.GetBytes(s);
                var task = p9.WriteAsync(bytes);
                vm.BlockCurrentOn(task, () =>
                {
                    try { vm.SetReturnWord(frame, task.GetAwaiter().GetResult()); }
                    catch (Exception e) { vm.LastError = e.Message; vm.SetReturnWord(frame, -1); }
                });
                return;
            }
            if (fd.Writer is not null)
                fd.Writer.Write(s);
            else if (fd.Stream is not null)
            {
                var b = Encoding.UTF8.GetBytes(s);
                fd.Stream.Write(b, 0, b.Length);
            }
            vm.SetReturnWord(frame, s.Length);
        }

        public static void Sprint(DisVm vm, DisFrame frame)
        {
            string s = Format(vm, frame, vm.ReadArgString(frame, 0) ?? "", 1);
            vm.SetReturnHandle(frame, vm.Heap.NewString(s).Handle);
        }

        public void Sleep(DisVm vm, DisFrame frame)
        {
            vm.SleepCurrent(vm.ReadArgWord(frame, 0));
            vm.SetReturnWord(frame, 0);
        }

        public void Millisec(DisVm vm, DisFrame frame)
            => vm.SetReturnWord(frame, (int)vm.VirtualTimeMs);

        public void Open(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? throw new DisRuntimeException("Sys->open: nil path");
            int mode = vm.ReadArgWord(frame, 1);
            try
            {
                var mount = vm.FindMount(path);
                if (mount is not null)
                {
                    var task = mount.OpenAsync(path, mode);
                    vm.BlockCurrentOn(task, () =>
                    {
                        try
                        {
                            var pf = task.GetAwaiter().GetResult();
                            var pfd = vm.Heap.NewFd(0, (mode & 3) != OWRITE, (mode & 3) != OREAD, p9: pf);
                            vm.SetReturnHandle(frame, pfd.Handle);
                            vm.LastError = "";
                        }
                        catch (Exception e) { vm.LastError = e.Message; vm.SetReturnHandle(frame, -1); }
                    });
                    return;
                }
                var host = HostPath(path);
                if (Directory.Exists(host))
                {
                    if ((mode & 3) != OREAD)
                    {
                        vm.LastError = $"{path}: is a directory";
                        vm.SetReturnHandle(frame, -1);
                        return;
                    }

                    var dirFd = vm.Heap.NewFd(_nextFd++, true, false, directory: new DirectoryInfo(host));
                    _fds[dirFd.Fd] = dirFd;
                    vm.SetReturnHandle(frame, dirFd.Handle);
                    vm.LastError = "";
                    return;
                }

                var access = (mode & 3) switch
                {
                    OWRITE => FileAccess.Write,
                    ORDWR => FileAccess.ReadWrite,
                    _ => FileAccess.Read,
                };
                var fs = new FileStream(host, FileMode.Open, access, FileShare.ReadWrite);
                if ((mode & OTRUNC) != 0 && fs.CanWrite) fs.SetLength(0);
                var fd = vm.Heap.NewFd(_nextFd++, fs.CanRead, fs.CanWrite, stream: fs);
                _fds[fd.Fd] = fd;
                vm.SetReturnHandle(frame, fd.Handle);
                vm.LastError = "";
            }
            catch (Exception e)
            {
                vm.LastError = e.Message;
                vm.SetReturnHandle(frame, -1);
            }
        }

        public void Create(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? throw new DisRuntimeException("Sys->create: nil path");
            int mode = vm.ReadArgWord(frame, 1);
            int perm = vm.ReadArgWord(frame, 2);
            try
            {
                var mount = vm.FindMount(path);
                if (mount is not null)
                {
                    var task = mount.CreateAsync(path, mode, perm);
                    vm.BlockCurrentOn(task, () =>
                    {
                        try
                        {
                            var pf = task.GetAwaiter().GetResult();
                            var pfd = vm.Heap.NewFd(0, (mode & 3) != OWRITE, (mode & 3) != OREAD, p9: pf);
                            vm.SetReturnHandle(frame, pfd.Handle);
                            vm.LastError = "";
                        }
                        catch (Exception e) { vm.LastError = e.Message; vm.SetReturnHandle(frame, -1); }
                    });
                    return;
                }
                var host = HostPath(path);
                var fs = new FileStream(host, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite);
                var fd = vm.Heap.NewFd(_nextFd++, true, true, stream: fs);
                _fds[fd.Fd] = fd;
                vm.SetReturnHandle(frame, fd.Handle);
                vm.LastError = "";
            }
            catch (Exception e)
            {
                vm.LastError = e.Message;
                vm.SetReturnHandle(frame, -1);
            }
        }

        public void Read(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd || fd.Directory is not null)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }
            if (vm.ReadArgRef(frame, 1) is not DisArray a)
                throw new DisRuntimeException("Sys->read: bad buffer");
            int n = vm.ReadArgWord(frame, 2);
            if (n < 0 || n > a.Length) n = a.Length;
            if (fd.P9 is { } p9)
            {
                var task = p9.ReadAsync(n);
                vm.BlockCurrentOn(task, () =>
                {
                    var data = task.GetAwaiter().GetResult();
                    int got = Math.Min(data.Length, a.Data.Length);
                    Array.Copy(data, a.Data, got);
                    vm.SetReturnWord(frame, got);
                });
                return;
            }
            if (fd.Stream is null)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }
            int gotHost = fd.Stream.Read(a.Data, 0, n);
            vm.SetReturnWord(frame, gotHost);
        }

        public void Write(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd)
                throw new DisRuntimeException("Sys->write: bad fd");
            if (vm.ReadArgRef(frame, 1) is not DisArray a)
                throw new DisRuntimeException("Sys->write: bad buffer");
            int n = vm.ReadArgWord(frame, 2);
            if (n < 0 || n > a.Length) n = a.Length;
            if (fd.P9 is { } p9)
            {
                var chunk = new byte[n];
                Array.Copy(a.Data, chunk, n);
                var task = p9.WriteAsync(chunk);
                vm.BlockCurrentOn(task, () =>
                {
                    try { vm.SetReturnWord(frame, task.GetAwaiter().GetResult()); }
                    catch (Exception e) { vm.LastError = e.Message; vm.SetReturnWord(frame, -1); }
                });
                return;
            }
            if (fd.Writer is not null)
            {
                fd.Writer.Write(Encoding.UTF8.GetString(a.Data, 0, n));
            }
            else if (fd.Stream is not null)
            {
                fd.Stream.Write(a.Data, 0, n);
                fd.Stream.Flush();
            }
            vm.SetReturnWord(frame, n);
        }

        public void Seek(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd || (fd.Stream is null && fd.P9 is null))
            {
                vm.SetReturnBig(frame, -1);
                return;
            }
            long offset = vm.ReadArgBig(frame, 1);
            if (fd.P9 is { } p9) { p9.Offset = (ulong)Math.Max(0, offset); vm.SetReturnBig(frame, offset); return; }
            if (fd.Stream is null) { vm.SetReturnBig(frame, -1); return; }
            int whence = vm.ReadArgWord(frame, 2);
            if (fd.Stream.CanSeek)
                fd.Stream.Seek(offset, (SeekOrigin)whence);
            vm.SetReturnBig(frame, fd.Stream.CanSeek ? fd.Stream.Position : -1);
        }

        public void Close(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }
            if (fd.P9 is { } p9)
            {
                var task = p9.CloseAsync();
                vm.BlockCurrentOn(task, () => vm.SetReturnWord(frame, 0));
                _fds.Remove(fd.Fd);
                return;
            }
            fd.Stream?.Dispose();
            _fds.Remove(fd.Fd);
            vm.SetReturnWord(frame, 0);
        }

        public void Exit(DisVm vm, DisFrame frame)
        {
            string? why = vm.ReadArgString(frame, 0);
            if (!string.IsNullOrEmpty(why)) vm.LastError = why;
            int status = why is not null && why.StartsWith("fail:", StringComparison.Ordinal) ? 1 : 0;
            vm.RequestExit(status, why);
        }


        public static void Aprint(DisVm vm, DisFrame frame)
        {
            string s = Format(vm, frame, vm.ReadArgString(frame, 0) ?? "", 1);
            var bytes = Encoding.UTF8.GetBytes(s);
            var t = new DisTypeDescriptor { Id = -1, Size = 1, PointerMap = Array.Empty<byte>(), FileOffset = 0 };
            var a = vm.Heap.AllocateArray(t, bytes.Length);
            Array.Copy(bytes, a.Data, bytes.Length);
            vm.SetReturnHandle(frame, a.Handle);
        }

        public void Pctl(DisVm vm, DisFrame frame) => vm.SetReturnWord(frame, 0);

        public void Dup(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd) { vm.SetReturnWord(frame, -1); return; }
            vm.SetReturnWord(frame, fd.Fd);
        }

        public void Chdir(DisVm vm, DisFrame frame) => vm.SetReturnWord(frame, 0);

        public void Namespace(DisVm vm, DisFrame frame) => vm.SetReturnWord(frame, -1);

        public void Dial(DisVm vm, DisFrame frame)
        {
            var (buffer, offset) = vm.ReturnStorage(frame);
            vm.Layout.WriteWord(buffer, offset, -1);
            vm.LastError = "dial: not supported in DisVM";
        }

        public void Bind(DisVm vm, DisFrame frame)
        {
            string from = vm.ReadArgString(frame, 0) ?? "";
            string to = vm.ReadArgString(frame, 1) ?? "";
            int flags = vm.ReadArgWord(frame, 2);
            if (from.Length == 0 || to.Length == 0)
            {
                vm.LastError = "bind: empty path";
                vm.SetReturnWord(frame, -1);
                return;
            }

            if ((flags & 3) == 0)
                _binds.RemoveAll(b => b.To == to);
            var entry = (from, to.TrimEnd('/') is { Length: > 0 } t ? t : "/", flags);
            if ((flags & 3) == 2)
                _binds.Add(entry);
            else
                _binds.Insert(0, entry);
            vm.LastError = "";
            vm.SetReturnWord(frame, 0);
        }

        public void Unmount(DisVm vm, DisFrame frame)
        {
            string from = vm.ReadArgString(frame, 0) ?? "";
            string to = vm.ReadArgString(frame, 1) ?? "";
            int removed = _binds.RemoveAll(b =>
                (from.Length == 0 || b.From == from) &&
                (to.Length == 0 || b.To == to));
            vm.SetReturnWord(frame, removed > 0 ? 0 : -1);
        }

        public void Remove(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? "";
            if (vm.FindMount(path) is not null) { vm.SetReturnWord(frame, -1); return; }
            try { File.Delete(HostPath(path)); vm.SetReturnWord(frame, 0); }
            catch (Exception e) { vm.LastError = e.Message; vm.SetReturnWord(frame, -1); }
        }

        public static void Tokenize(DisVm vm, DisFrame frame)
        {
            string s = vm.ReadArgString(frame, 0) ?? "";
            string delims = vm.ReadArgString(frame, 1) ?? " \t\n";
            var parts = s.Split(delims.ToCharArray(), StringSplitOptions.RemoveEmptyEntries);
            DisList? list = null;
            for (int i = parts.Length - 1; i >= 0; i--)
            {
                var str = vm.Heap.NewString(parts[i]);
                list = vm.Heap.Cons(DisValue.FromString(str), list);
            }
            vm.SetReturnTwoHandles(frame, parts.Length, list?.Handle ?? -1);
        }

        public void Stat(DisVm vm, DisFrame frame)
        {
            var (buffer, offset) = vm.ReturnStorage(frame);
            int w = vm.Layout.WordBytes;
            vm.Layout.WriteWord(buffer, offset, -1);
            try
            {
                DirEntry? entry = vm.ReadArgRef(frame, 0) switch
                {
                    DisFd fd when fd.Directory is { } dir => FromHost(dir.FullName, dir, "."),
                    DisFd { P9: { } p9 } => FromP9(p9.Stat()),
                    DisFd fd => FromHost($"/fd/{fd.Fd}", new FileInfo($"/proc/{Environment.ProcessId}/fd/{fd.Fd}"), $"/fd/{fd.Fd}"),
                    _ => StatPath(vm, vm.ReadArgString(frame, 0) ?? ""),
                };
                if (entry is null)
                    return;
                // Dir is 8-byte aligned, so a 32-bit tuple's t1 starts at 8,
                // not at the word after t0 (interp.h Sys_Dir align).
                int dirOffset = (offset + w + 7) & ~7;
                WriteDir(vm, buffer, dirOffset, entry);
                vm.Layout.WriteWord(buffer, offset, 0);
                vm.LastError = "";
            }
            catch (Exception e)
            {
                vm.LastError = e.Message;
            }
        }

        private DirEntry? StatPath(DisVm vm, string path)
        {
            if (vm.FindMount(path) is { } mount)
                return FromP9(mount.Stat(path));
            string host = HostPath(path);
            if (Directory.Exists(host))
                return FromHost(host, new DirectoryInfo(host), Path.GetFileName(host.TrimEnd('/')) is { Length: > 0 } n ? n : "/");
            if (File.Exists(host))
                return FromHost(host, new FileInfo(host), Path.GetFileName(host));
            throw new FileNotFoundException($"{path}: does not exist");
        }

        public void Dirread(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd)
            {
                CompleteDirread(vm, frame, []);
                return;
            }

            if (fd.P9 is { } p9)
            {
                var task = p9.ReaddirAsync();
                vm.BlockCurrentOn(task, () =>
                {
                    try
                    {
                        CompleteDirread(vm, frame, task.GetAwaiter().GetResult().Select(FromP9).ToList());
                    }
                    catch (Exception e)
                    {
                        vm.LastError = e.Message;
                        CompleteDirread(vm, frame, []);
                    }
                });
                return;
            }

            if (fd.Directory is { } dir)
            {
                try
                {
                    var entries = HostEntries(dir).Skip((int)fd.DirectoryOffset).ToList();
                    fd.DirectoryOffset += entries.Count;
                    CompleteDirread(vm, frame, entries);
                }
                catch (Exception e)
                {
                    vm.LastError = e.Message;
                    CompleteDirread(vm, frame, []);
                }

                return;
            }

            CompleteDirread(vm, frame, []);
        }

        private IEnumerable<DirEntry> HostEntries(DirectoryInfo dir)
        {
            DirEntry self = FromHost(dir.FullName, dir, ".");
            yield return self;
            DirectoryInfo? parent = dir.Parent;
            yield return parent is null ? self : FromHost(parent.FullName, parent, "..");

            foreach (FileSystemInfo info in dir.EnumerateFileSystemInfos().OrderBy(i => i.Name, StringComparer.Ordinal))
            {
                yield return info is DirectoryInfo d
                    ? FromHost(d.FullName, d, d.Name)
                    : FromHost(info.FullName, info, info.Name);
            }
        }

        private void CompleteDirread(DisVm vm, DisFrame frame, IReadOnlyList<DirEntry> entries)
        {
            var (buffer, offset) = vm.ReturnStorage(frame);
            int w = vm.Layout.WordBytes;
            vm.Layout.WriteWord(buffer, offset, entries.Count);
            if (entries.Count == 0)
            {
                vm.Layout.WriteHandle(buffer, offset + w, -1);
                return;
            }

            int size = DirSize(w);
            var type = new DisTypeDescriptor { Id = -1, Size = size, PointerMap = [0xf0], FileOffset = 0 };
            DisArray array = vm.Heap.AllocateArray(type, entries.Count);
            for (int i = 0; i < entries.Count; i++)
                WriteDir(vm, array.Data, i * size, entries[i]);
            vm.Layout.WriteHandle(buffer, offset + w, array.Handle);
        }

        private static int DirSize(int w) => w == 8 ? 104 : 64;

        private static DirEntry FromHost(string path, FileSystemInfo info, string name)
        {
            bool isDir = info is DirectoryInfo;
            long seconds = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeSeconds();
            ulong qid = 14695981039346656037UL;
            foreach (char c in path)
            {
                qid ^= c;
                qid *= 1099511628211UL;
            }

            return new DirEntry(
                name,
                Environment.UserName,
                Environment.UserName,
                Environment.UserName,
                qid,
                (uint)seconds,
                isDir ? 0x80u : 0u,
                isDir ? 0x800001ffu : 0x1a4u,
                (uint)seconds,
                (uint)seconds,
                isDir ? 0UL : (ulong)((FileInfo)info).Length,
                0,
                0);
        }

        private static DirEntry FromP9(NinePSharp.Messages.Stat stat)
            => new(
                stat.Name,
                stat.Uid,
                stat.Gid,
                stat.Muid,
                stat.Qid.Path,
                stat.Qid.Version,
                (uint)stat.Qid.Type,
                stat.Mode,
                stat.Atime,
                stat.Mtime,
                stat.Length,
                stat.Type,
                stat.Dev);

        private static void WriteDir(DisVm vm, byte[] buffer, int at, DirEntry d)
        {
            int w = vm.Layout.WordBytes;
            if (w == 8)
            {
                vm.Layout.WriteHandle(buffer, at + 0, vm.Heap.NewString(d.Name).Handle);
                vm.Layout.WriteHandle(buffer, at + 8, vm.Heap.NewString(d.Uid).Handle);
                vm.Layout.WriteHandle(buffer, at + 16, vm.Heap.NewString(d.Gid).Handle);
                vm.Layout.WriteHandle(buffer, at + 24, vm.Heap.NewString(d.Muid).Handle);
                vm.Layout.WriteBig(buffer, at + 32, (long)d.QidPath);
                vm.Layout.WriteWord(buffer, at + 40, (int)d.QidVers);
                vm.Layout.WriteWord(buffer, at + 48, (int)d.QidType);
                vm.Layout.WriteWord(buffer, at + 56, (int)d.Mode);
                vm.Layout.WriteWord(buffer, at + 64, (int)d.Atime);
                vm.Layout.WriteWord(buffer, at + 72, (int)d.Mtime);
                vm.Layout.WriteBig(buffer, at + 80, (long)d.Length);
                vm.Layout.WriteWord(buffer, at + 88, (int)d.Type);
                vm.Layout.WriteWord(buffer, at + 96, (int)d.Dev);
                return;
            }

            vm.Layout.WriteHandle(buffer, at + 0, vm.Heap.NewString(d.Name).Handle);
            vm.Layout.WriteHandle(buffer, at + 4, vm.Heap.NewString(d.Uid).Handle);
            vm.Layout.WriteHandle(buffer, at + 8, vm.Heap.NewString(d.Gid).Handle);
            vm.Layout.WriteHandle(buffer, at + 12, vm.Heap.NewString(d.Muid).Handle);
            vm.Layout.WriteBig(buffer, at + 16, (long)d.QidPath);
            vm.Layout.WriteWord(buffer, at + 24, (int)d.QidVers);
            vm.Layout.WriteWord(buffer, at + 28, (int)d.QidType);
            vm.Layout.WriteWord(buffer, at + 32, (int)d.Mode);
            vm.Layout.WriteWord(buffer, at + 36, (int)d.Atime);
            vm.Layout.WriteWord(buffer, at + 40, (int)d.Mtime);
            vm.Layout.WriteBig(buffer, at + 48, (long)d.Length);
            vm.Layout.WriteWord(buffer, at + 56, (int)d.Type);
            vm.Layout.WriteWord(buffer, at + 60, (int)d.Dev);
        }

        private sealed record DirEntry(
            string Name, string Uid, string Gid, string Muid,
            ulong QidPath, uint QidVers, uint QidType,
            uint Mode, uint Atime, uint Mtime, ulong Length, uint Type, uint Dev);


        public void Iounit(DisVm vm, DisFrame frame)
            => vm.SetReturnWord(frame, vm.ReadArgRef(frame, 0) is DisFd ? 8192 : -1);

        public void Fversion(DisVm vm, DisFrame frame)
        {
            var (buffer, offset) = vm.ReturnStorage(frame);
            int w = vm.Layout.WordBytes;
            if (vm.ReadArgRef(frame, 0) is not DisFd)
            {
                vm.Layout.WriteWord(buffer, offset, -1);
                vm.Layout.WriteHandle(buffer, offset + w, -1);
                return;
            }

            int msize = vm.ReadArgWord(frame, 1);
            vm.Layout.WriteWord(buffer, offset, msize > 0 ? msize : 8192);
            vm.Layout.WriteHandle(buffer, offset + w, vm.Heap.NewString("9P2000").Handle);
        }

        public void Fd2Path(DisVm vm, DisFrame frame)
        {
            int fd = vm.ReadArgRef(frame, 0) is DisFd d ? d.Fd : -1;
            vm.SetReturnHandle(frame, vm.Heap.NewString($"/fd/{fd}").Handle);
        }

        public static void UtfBytes(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisArray a) { vm.SetReturnWord(frame, -1); return; }
            int n = vm.ReadArgWord(frame, 1);
            if (n < 0 || n > a.Length) n = a.Length;
            int i = 0;
            while (i < n)
            {
                byte b = a.Data[a.Offset + i]; // a slice's bytes start at its offset
                int len = b < 0x80 ? 1 : (b & 0xe0) == 0xc0 ? 2 : (b & 0xf0) == 0xe0 ? 3 : (b & 0xf8) == 0xf0 ? 4 : 0;
                if (len == 0 || i + len > n) break;
                i += len;
            }
            vm.SetReturnWord(frame, i);
        }

        public void Pread(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd || fd.Stream is null ||
                vm.ReadArgRef(frame, 1) is not DisArray a)
            { vm.SetReturnWord(frame, -1); return; }
            int n = vm.ReadArgWord(frame, 2);
            long off = vm.ReadArgBig(frame, 3);
            if (n < 0 || n > a.Length) n = a.Length;
            long save = fd.Stream.CanSeek ? fd.Stream.Position : 0;
            if (fd.Stream.CanSeek) fd.Stream.Position = off;
            int got = fd.Stream.Read(a.Data, 0, n);
            if (fd.Stream.CanSeek) fd.Stream.Position = save;
            vm.SetReturnWord(frame, got);
        }

        public void Werrstr(DisVm vm, DisFrame frame)
        {
            vm.LastError = vm.ReadArgString(frame, 0) ?? "";
            vm.SetReturnWord(frame, 0);
        }

        public void Pwrite(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd ||
                vm.ReadArgRef(frame, 1) is not DisArray a)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }

            int n = vm.ReadArgWord(frame, 2);
            if (n < 0 || n > a.Length) n = a.Length;
            long off = vm.ReadArgBig(frame, 3);
            var chunk = new byte[n];
            Array.Copy(a.Data, chunk, n);
            if (fd.P9 is { } p9)
            {
                var task = p9.Client.WriteAsync(p9.Fid, (ulong)Math.Max(0, off), chunk);
                vm.BlockCurrentOn(task, () =>
                {
                    try { vm.SetReturnWord(frame, (int)task.GetAwaiter().GetResult().Count); }
                    catch (Exception e) { vm.LastError = e.Message; vm.SetReturnWord(frame, -1); }
                });
                return;
            }

            if (fd.Stream is null)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }

            long save = fd.Stream.CanSeek ? fd.Stream.Position : 0;
            if (fd.Stream.CanSeek) fd.Stream.Position = off;
            fd.Stream.Write(chunk, 0, n);
            fd.Stream.Flush();
            if (fd.Stream.CanSeek) fd.Stream.Position = save;
            vm.SetReturnWord(frame, n);
        }

        public void Readn(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd ||
                vm.ReadArgRef(frame, 1) is not DisArray a)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }

            int n = vm.ReadArgWord(frame, 2);
            if (n < 0 || n > a.Length) n = a.Length;
            if (fd.P9 is { } p9)
            {
                var task = ReadnAsync(p9, a.Data, n);
                vm.BlockCurrentOn(task, () =>
                {
                    try { vm.SetReturnWord(frame, task.GetAwaiter().GetResult()); }
                    catch (Exception e) { vm.LastError = e.Message; vm.SetReturnWord(frame, -1); }
                });
                return;
            }

            if (fd.Stream is null)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }

            int total = 0;
            while (total < n)
            {
                int got = fd.Stream.Read(a.Data, total, n - total);
                if (got <= 0) break;
                total += got;
            }

            vm.SetReturnWord(frame, total);
        }

        private static async Task<int> ReadnAsync(P9File file, byte[] buffer, int count)
        {
            int total = 0;
            while (total < count)
            {
                byte[] data = await file.ReadAsync(count - total);
                if (data.Length == 0) break;
                Array.Copy(data, 0, buffer, total, data.Length);
                total += data.Length;
            }

            return total;
        }

        public void Pipe(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisArray fds || fds.Length < 2)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }

            var pipe = new Pipe(new PipeOptions(useSynchronizationContext: false));
            Stream read = pipe.Reader.AsStream();
            Stream write = pipe.Writer.AsStream();
            DisFd reader = vm.Heap.NewFd(_nextFd++, true, false, stream: read);
            DisFd writer = vm.Heap.NewFd(_nextFd++, false, true, stream: write);
            _fds[reader.Fd] = reader;
            _fds[writer.Fd] = writer;
            vm.Layout.WriteHandle(fds.Data, fds.Offset, reader.Handle);
            vm.Layout.WriteHandle(fds.Data, fds.Offset + vm.Layout.WordBytes, writer.Handle);
            vm.SetReturnWord(frame, 0);
        }

        public static void Byte2Char(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisArray a)
                throw new DisRuntimeException("Sys->byte2char: bad array");
            int i = vm.ReadArgWord(frame, 1);
            if (i < 0 || i >= a.Length)
                throw new DisRuntimeException("array bounds error");

            var (buffer, offset) = vm.ReturnStorage(frame);
            int w = vm.Layout.WordBytes;
            byte b = a.Data[a.Offset + i];
            if (b < 0x80)
            {
                vm.Layout.WriteWord(buffer, offset, b);
                vm.Layout.WriteWord(buffer, offset + w, 1);
                vm.Layout.WriteWord(buffer, offset + 2 * w, 1);
                return;
            }

            int rune = 0xFFFD, width = 0, status = 0;
            int need = (b & 0xe0) == 0xc0 ? 2 : (b & 0xf0) == 0xe0 ? 3 : (b & 0xf8) == 0xf0 ? 4 : 0;
            if (need > 0 && i + need <= a.Length)
            {
                rune = b & (0xff >> (need + 1));
                bool valid = true;
                for (int k = 1; k < need; k++)
                {
                    byte c = a.Data[a.Offset + i + k];
                    if ((c & 0xc0) != 0x80) { valid = false; break; }
                    rune = (rune << 6) | (c & 0x3f);
                }
                if (valid && rune >= (need == 2 ? 0x80 : need == 3 ? 0x800 : 0x10000) && rune <= 0x10FFFF)
                {
                    width = need;
                    status = 1;
                }
                else
                {
                    rune = 0xFFFD;
                    width = 1;
                    status = 0;
                }
            }
            else if (need == 0)
            {
                width = 1;
            }

            vm.Layout.WriteWord(buffer, offset, rune);
            vm.Layout.WriteWord(buffer, offset + w, width);
            vm.Layout.WriteWord(buffer, offset + 2 * w, status);
        }

        public static void Char2Byte(DisVm vm, DisFrame frame)
        {
            int ch = vm.ReadArgWord(frame, 0);
            if (vm.ReadArgRef(frame, 1) is not DisArray a)
                throw new DisRuntimeException("Sys->char2byte: bad array");
            int i = vm.ReadArgWord(frame, 2);
            if (i < 0 || i >= a.Length)
                throw new DisRuntimeException("array bounds error");
            if (ch < 0 || ch > 0x10FFFF)
                ch = 0xFFFD;

            if (ch < 0x80)
            {
                a.Data[a.Offset + i] = (byte)ch;
                vm.SetReturnWord(frame, 1);
                return;
            }

            int need = ch < 0x800 ? 2 : ch < 0x10000 ? 3 : 4;
            if (i + need > a.Length)
            {
                vm.SetReturnWord(frame, 0);
                return;
            }

            switch (need)
            {
                case 2:
                    a.Data[a.Offset + i] = (byte)(0xc0 | (ch >> 6));
                    break;
                case 3:
                    a.Data[a.Offset + i] = (byte)(0xe0 | (ch >> 12));
                    a.Data[a.Offset + i + 1] = (byte)(0x80 | ((ch >> 6) & 0x3f));
                    break;
                default:
                    a.Data[a.Offset + i] = (byte)(0xf0 | (ch >> 18));
                    a.Data[a.Offset + i + 1] = (byte)(0x80 | ((ch >> 12) & 0x3f));
                    a.Data[a.Offset + i + 2] = (byte)(0x80 | ((ch >> 6) & 0x3f));
                    break;
            }
            a.Data[a.Offset + i + need - 1] = (byte)(0x80 | (ch & 0x3f));
            vm.SetReturnWord(frame, need);
        }

        public static string Format(DisVm vm, DisFrame frame, string fmt, int firstArg)
        {
            var sb = new StringBuilder();
            int arg = firstArg;
            for (int i = 0; i < fmt.Length; i++)
            {
                char c = fmt[i];
                if (c != '%') { sb.Append(c); continue; }
                if (++i >= fmt.Length) break;
                bool big = false, unsigned = false;
                while (i < fmt.Length && (fmt[i] == '-' || fmt[i] == 'u' || fmt[i] == 'b' || char.IsDigit(fmt[i])))
                {
                    if (fmt[i] == 'u') unsigned = true;
                    if (fmt[i] == 'b') big = true;
                    i++;
                }
                if (i >= fmt.Length) break;
                char spec = fmt[i];
                switch (spec)
                {
                    case '%': sb.Append('%'); break;
                    case 's':
                    {
                        var s = vm.ReadArgString(frame, arg++);
                        sb.Append(s ?? "(nil)");
                        break;
                    }
                    case 'd':
                    {
                        if (big)
                        {
                            long v = vm.ReadArgBig(frame, arg++);
                            sb.Append(unsigned ? ((ulong)v).ToString() : v.ToString());
                        }
                        else
                        {
                            int v = vm.ReadArgWord(frame, arg++);
                            sb.Append(unsigned ? ((uint)v).ToString() : v.ToString());
                        }
                        break;
                    }
                    case 'c':
                        sb.Append((char)vm.ReadArgWord(frame, arg++));
                        break;
                    case 'r':
                        sb.Append(string.IsNullOrEmpty(vm.LastError) ? "error" : vm.LastError);
                        break;
                    default:
                        sb.Append('%').Append(spec);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
