using System.Text;

namespace DisVM;

/// <summary>
/// A browser-safe <c>$Sys</c> backed by an in-memory file table instead of the
/// host filesystem. It exports the same signatures as <see cref="SysNative"/>
/// and the pure helpers (<c>sprint</c>, <c>tokenize</c>, UTF conversion), so a
/// program such as jsvm can compile and run inside a single-threaded host
/// where System.IO.File is not available.
/// </summary>
public static class SysMemoryNative
{
    public const int OREAD = 0;
    public const int OWRITE = 1;
    public const int ORDWR = 2;
    public const int OTRUNC = 16;

    public static DisNativeModule Create(TextWriter output, IEnumerable<KeyValuePair<string, byte[]>>? files = null)
    {
        var sys = new MemorySysState(output, files);
        var module = SysNative.AddPure(new DisNativeModule("Sys"));
        DisNativeModule Sig(string name, DisNativeFunction fn)
            => module.Export(name, SysNative.Signatures[name], fn);
        return Sig("fildes", sys.Fildes)
            .Export("print", SysNative.Signatures["print"], sys.Print)
            .Export("fprint", SysNative.Signatures["fprint"], sys.Fprint)
            .Export("sleep", SysNative.Signatures["sleep"], sys.Sleep)
            .Export("open", SysNative.Signatures["open"], sys.Open)
            .Export("create", SysNative.Signatures["create"], sys.Create)
            .Export("read", SysNative.Signatures["read"], sys.Read)
            .Export("write", SysNative.Signatures["write"], sys.Write)
            .Export("millisec", SysNative.Signatures["millisec"], sys.Millisec)
            .Export("seek", SysNative.Signatures["seek"], sys.Seek)
            .Export("pctl", SysNative.Signatures["pctl"], sys.Pctl)
            .Export("dup", SysNative.Signatures["dup"], sys.Dup)
            .Export("chdir", SysNative.Signatures["chdir"], sys.Chdir)
            .Export("remove", SysNative.Signatures["remove"], sys.Remove)
            .Export("stat", SysNative.Signatures["stat"], sys.Stat)
            .Export("fstat", SysNative.Signatures["fstat"], sys.Stat)
            .Export("dirread", SysNative.Signatures["dirread"], sys.Dirread)
            .Export("bind", SysNative.Signatures["bind"], sys.Bind)
            .Export("mount", SysNative.Signatures["mount"], sys.Namespace)
            .Export("export", SysNative.Signatures["export"], sys.Namespace)
            .Export("unmount", SysNative.Signatures["unmount"], sys.Unmount)
            .Export("wstat", SysNative.Signatures["wstat"], sys.Namespace)
            .Export("fwstat", SysNative.Signatures["fwstat"], sys.Namespace)
            .Export("stream", SysNative.Signatures["stream"], sys.Namespace)
            .Export("fd2path", SysNative.Signatures["fd2path"], sys.Fd2Path)
            .Export("iounit", SysNative.Signatures["iounit"], sys.Iounit)
            .Export("fversion", SysNative.Signatures["fversion"], sys.Fversion)
            .Export("pread", SysNative.Signatures["pread"], sys.Pread)
            .Export("pipe", SysNative.Signatures["pipe"], sys.Pipe)
            .Export("pwrite", SysNative.Signatures["pwrite"], sys.Pwrite)
            .Export("readn", SysNative.Signatures["readn"], sys.Readn)
            .Export("werrstr", SysNative.Signatures["werrstr"], sys.Werrstr)
            .Export("dial", sys.Dial)
            .Export("close", sys.Close)
            .Export("exit", sys.Exit);
    }

    private sealed class MemNode(string path)
    {
        public string Path { get; } = path;
        public byte[] Data = [];
        public int Length;
    }

    private sealed class MemHandle(MemNode node)
    {
        public MemNode Node { get; } = node;
        public long Pos;
    }

    private sealed class MemorySysState
    {
        private readonly TextWriter _out;
        private readonly Dictionary<string, MemNode> _nodes = new(StringComparer.Ordinal);
        private readonly Dictionary<int, MemHandle> _fds = new();
        private int _nextFd = 3;

        public MemorySysState(TextWriter output, IEnumerable<KeyValuePair<string, byte[]>>? files)
        {
            _out = output;
            var clock = Node("/dev/time");
            clock.Data = Encoding.UTF8.GetBytes(
                (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000L).ToString());
            clock.Length = clock.Data.Length;
            if (files is null)
                return;
            foreach (var (path, data) in files)
            {
                var node = Node(path);
                node.Data = (byte[])data.Clone();
                node.Length = data.Length;
            }
        }

        private MemNode Node(string path)
        {
            string clean = Clean(path);
            if (!_nodes.TryGetValue(clean, out var node))
            {
                node = new MemNode(clean);
                _nodes[clean] = node;
            }
            return node;
        }

        private static string Clean(string path)
        {
            var parts = new List<string>();
            foreach (string part in (path ?? "").Replace('\\', '/').Split('/'))
            {
                if (part.Length == 0 || part == ".") continue;
                if (part == "..")
                {
                    if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                    continue;
                }
                parts.Add(part);
            }
            return "/" + string.Join('/', parts);
        }

        public void Fildes(DisVm vm, DisFrame frame)
        {
            int n = vm.ReadArgWord(frame, 0);
            DisFd fd;
            if (n == 1 || n == 2)
            {
                fd = vm.Heap.NewFd(n, false, true, writer: _out);
            }
            else
            {
                fd = vm.Heap.NewFd(n, true, n != 0);
                _fds[n] = new MemHandle(Node(n == 0 ? "/dev/stdin" : $"/fd/{n}"));
            }
            vm.SetReturnHandle(frame, fd.Handle);
        }

        public void Print(DisVm vm, DisFrame frame)
        {
            string s = SysNative.Format(vm, frame, vm.ReadArgString(frame, 0) ?? "", 1);
            _out.Write(s);
        }

        public void Fprint(DisVm vm, DisFrame frame)
        {
            var fd = vm.ReadArgRef(frame, 0) as DisFd
                ?? throw new DisRuntimeException("Sys->fprint: bad fd");
            string s = SysNative.Format(vm, frame, vm.ReadArgString(frame, 1) ?? "", 2);
            if (fd.Writer is not null)
                fd.Writer.Write(s);
            else if (_fds.TryGetValue(fd.Fd, out var h))
            {
                var bytes = Encoding.UTF8.GetBytes(s);
                WriteAt(h, bytes, 0, h.Pos, bytes.Length, movePosition: true);
            }
            vm.SetReturnWord(frame, s.Length);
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
            if (!_nodes.TryGetValue(Clean(path), out var node))
            {
                vm.LastError = $"{path}: does not exist";
                vm.SetReturnHandle(frame, -1);
                return;
            }
            if ((mode & OTRUNC) != 0 && (mode & 3) != OREAD)
            {
                node.Length = 0;
                node.Data = [];
            }
            var h = new MemHandle(node);
            int fd = _nextFd++;
            _fds[fd] = h;
            var pfd = vm.Heap.NewFd(fd, (mode & 3) != OWRITE, (mode & 3) != OREAD);
            vm.SetReturnHandle(frame, pfd.Handle);
            vm.LastError = "";
        }

        public void Create(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? throw new DisRuntimeException("Sys->create: nil path");
            int mode = vm.ReadArgWord(frame, 1);
            var node = Node(path);
            node.Length = 0;
            node.Data = [];
            var h = new MemHandle(node);
            int fd = _nextFd++;
            _fds[fd] = h;
            var pfd = vm.Heap.NewFd(fd, (mode & 3) != OWRITE, (mode & 3) != OREAD);
            vm.SetReturnHandle(frame, pfd.Handle);
            vm.LastError = "";
        }

        public void Read(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd || !_fds.TryGetValue(fd.Fd, out var h) ||
                vm.ReadArgRef(frame, 1) is not DisArray a)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }
            int n = vm.ReadArgWord(frame, 2);
            if (n < 0 || n > a.Length) n = a.Length;
            int got = ReadAt(h, a.Data, a.Offset, n, h.Pos, movePosition: true);
            vm.SetReturnWord(frame, got);
        }

        public void Write(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd)
                throw new DisRuntimeException("Sys->write: bad fd");
            if (vm.ReadArgRef(frame, 1) is not DisArray a)
                throw new DisRuntimeException("Sys->write: bad buffer");
            int n = vm.ReadArgWord(frame, 2);
            if (n < 0 || n > a.Length) n = a.Length;
            if (fd.Writer is not null)
            {
                fd.Writer.Write(Encoding.UTF8.GetString(a.Data, a.Offset, n));
                vm.SetReturnWord(frame, n);
                return;
            }
            if (!_fds.TryGetValue(fd.Fd, out var h))
            {
                vm.SetReturnWord(frame, -1);
                return;
            }
            vm.SetReturnWord(frame, WriteAt(h, a.Data, a.Offset, h.Pos, n, movePosition: true));
        }

        public void Pread(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd || !_fds.TryGetValue(fd.Fd, out var h) ||
                vm.ReadArgRef(frame, 1) is not DisArray a)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }
            int n = vm.ReadArgWord(frame, 2);
            long off = vm.ReadArgBig(frame, 3);
            if (n < 0 || n > a.Length) n = a.Length;
            if (off < 0 || off > int.MaxValue)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }
            vm.SetReturnWord(frame, ReadAt(h, a.Data, a.Offset, n, off, movePosition: false));
        }

        public void Pwrite(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd || !_fds.TryGetValue(fd.Fd, out var h) ||
                vm.ReadArgRef(frame, 1) is not DisArray a)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }
            int n = vm.ReadArgWord(frame, 2);
            long off = vm.ReadArgBig(frame, 3);
            if (n < 0 || n > a.Length) n = a.Length;
            if (off < 0 || off > int.MaxValue)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }
            vm.SetReturnWord(frame, WriteAt(h, a.Data, a.Offset, off, n, movePosition: false));
        }

        public void Readn(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd || !_fds.TryGetValue(fd.Fd, out var h) ||
                vm.ReadArgRef(frame, 1) is not DisArray a)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }
            int n = vm.ReadArgWord(frame, 2);
            if (n < 0 || n > a.Length) n = a.Length;
            int total = 0;
            while (total < n)
            {
                int got = ReadAt(h, a.Data, a.Offset + total, n - total, h.Pos, movePosition: true);
                if (got <= 0) break;
                total += got;
            }
            vm.SetReturnWord(frame, total);
        }

        public void Seek(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd || !_fds.TryGetValue(fd.Fd, out var h))
            {
                vm.SetReturnBig(frame, -1);
                return;
            }
            long off = vm.ReadArgBig(frame, 1);
            int whence = vm.ReadArgWord(frame, 2);
            long pos = whence switch
            {
                1 => h.Pos + off,
                2 => h.Node.Length + off,
                _ => off,
            };
            if (pos < 0)
            {
                vm.SetReturnBig(frame, -1);
                return;
            }
            h.Pos = pos;
            vm.SetReturnBig(frame, pos);
        }

        public void Close(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is DisFd fd)
                _fds.Remove(fd.Fd);
            vm.SetReturnWord(frame, 0);
        }

        public void Dup(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisFd fd || !_fds.TryGetValue(fd.Fd, out var h))
            {
                vm.SetReturnWord(frame, -1);
                return;
            }
            int nfd = _nextFd++;
            _fds[nfd] = new MemHandle(h.Node) { Pos = h.Pos };
            vm.SetReturnWord(frame, nfd);
        }

        public void Pctl(DisVm vm, DisFrame frame) => vm.SetReturnWord(frame, 0);
        public void Chdir(DisVm vm, DisFrame frame) => vm.SetReturnWord(frame, 0);
        public void Namespace(DisVm vm, DisFrame frame) => vm.SetReturnWord(frame, -1);

        public void Remove(DisVm vm, DisFrame frame)
        {
            string path = Clean(vm.ReadArgString(frame, 0) ?? "");
            vm.SetReturnWord(frame, _nodes.Remove(path) ? 0 : -1);
        }

        public void Stat(DisVm vm, DisFrame frame)
        {
            var (buffer, offset) = vm.ReturnStorage(frame);
            int w = vm.Layout.WordBytes;
            vm.Layout.WriteWord(buffer, offset, -1);
            MemNode? node = null;
            string name = "";
            if (vm.ReadArgRef(frame, 0) is DisFd fd)
            {
                if (_fds.TryGetValue(fd.Fd, out var h))
                {
                    node = h.Node;
                    name = Path.GetFileName(h.Node.Path);
                }
            }
            else if (vm.ReadArgString(frame, 0) is { } path)
            {
                _nodes.TryGetValue(Clean(path), out node);
                name = Path.GetFileName(Clean(path));
            }
            if (node is null) return;
            int dirOffset = (offset + w + 7) & ~7;
            WriteDir(vm, buffer, dirOffset, name, node.Length);
            vm.Layout.WriteWord(buffer, offset, 0);
            vm.LastError = "";
        }

        public void Dirread(DisVm vm, DisFrame frame)
        {
            var (buffer, offset) = vm.ReturnStorage(frame);
            vm.Layout.WriteWord(buffer, offset, 0);
            vm.Layout.WriteHandle(buffer, offset + vm.Layout.WordBytes, -1);
        }

        public void Bind(DisVm vm, DisFrame frame) => vm.SetReturnWord(frame, 0);
        public void Unmount(DisVm vm, DisFrame frame) => vm.SetReturnWord(frame, 0);

        public void Fd2Path(DisVm vm, DisFrame frame)
        {
            int fd = vm.ReadArgRef(frame, 0) is DisFd d ? d.Fd : -1;
            vm.SetReturnHandle(frame, vm.Heap.NewString($"/fd/{fd}").Handle);
        }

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

        public void Pipe(DisVm vm, DisFrame frame) => vm.SetReturnWord(frame, -1);

        public void Werrstr(DisVm vm, DisFrame frame)
        {
            vm.LastError = vm.ReadArgString(frame, 0) ?? "";
            vm.SetReturnWord(frame, 0);
        }

        public void Dial(DisVm vm, DisFrame frame)
        {
            var (buffer, offset) = vm.ReturnStorage(frame);
            vm.Layout.WriteWord(buffer, offset, -1);
            vm.LastError = "dial: not supported in the in-memory Sys";
        }

        public void Exit(DisVm vm, DisFrame frame)
        {
            string? why = vm.ReadArgString(frame, 0);
            if (!string.IsNullOrEmpty(why)) vm.LastError = why;
            int status = why is not null && why.StartsWith("fail:", StringComparison.Ordinal) ? 1 : 0;
            vm.RequestExit(status, why);
        }

        private static int ReadAt(MemHandle h, byte[] dest, int destOffset, int count, long pos,
            bool movePosition)
        {
            if (pos < 0 || pos >= h.Node.Length) return 0;
            int at = (int)pos;
            int got = Math.Min(count, h.Node.Length - at);
            Buffer.BlockCopy(h.Node.Data, at, dest, destOffset, got);
            if (movePosition) h.Pos = at + got;
            return got;
        }

        private static int WriteAt(MemHandle h, byte[] src, int srcOffset, long pos, int count,
            bool movePosition)
        {
            if (pos < 0 || pos > int.MaxValue) return -1;
            int at = (int)pos;
            int need = at + count;
            if (need > h.Node.Data.Length)
            {
                int cap = Math.Max(need, Math.Max(64, h.Node.Data.Length * 2));
                Array.Resize(ref h.Node.Data, cap);
            }
            Buffer.BlockCopy(src, srcOffset, h.Node.Data, at, count);
            if (need > h.Node.Length) h.Node.Length = need;
            if (movePosition) h.Pos = need;
            return count;
        }

        private static void WriteDir(DisVm vm, byte[] buffer, int at, string name, int length)
        {
            int w = vm.Layout.WordBytes;
            string uid = "";
            if (w == 8)
            {
                vm.Layout.WriteHandle(buffer, at + 0, vm.Heap.NewString(name).Handle);
                vm.Layout.WriteHandle(buffer, at + 8, vm.Heap.NewString(uid).Handle);
                vm.Layout.WriteHandle(buffer, at + 16, vm.Heap.NewString(uid).Handle);
                vm.Layout.WriteHandle(buffer, at + 24, vm.Heap.NewString(uid).Handle);
                vm.Layout.WriteBig(buffer, at + 32, 0);
                vm.Layout.WriteWord(buffer, at + 40, 0);
                vm.Layout.WriteWord(buffer, at + 48, 0);
                vm.Layout.WriteWord(buffer, at + 56, 0x1a4);
                vm.Layout.WriteWord(buffer, at + 64, 0);
                vm.Layout.WriteWord(buffer, at + 72, 0);
                vm.Layout.WriteBig(buffer, at + 80, length);
                vm.Layout.WriteWord(buffer, at + 88, 0);
                vm.Layout.WriteWord(buffer, at + 96, 0);
                return;
            }
            vm.Layout.WriteHandle(buffer, at + 0, vm.Heap.NewString(name).Handle);
            vm.Layout.WriteHandle(buffer, at + 4, vm.Heap.NewString(uid).Handle);
            vm.Layout.WriteHandle(buffer, at + 8, vm.Heap.NewString(uid).Handle);
            vm.Layout.WriteHandle(buffer, at + 12, vm.Heap.NewString(uid).Handle);
            vm.Layout.WriteBig(buffer, at + 16, 0);
            vm.Layout.WriteWord(buffer, at + 24, 0);
            vm.Layout.WriteWord(buffer, at + 28, 0);
            vm.Layout.WriteWord(buffer, at + 32, 0x1a4);
            vm.Layout.WriteWord(buffer, at + 36, 0);
            vm.Layout.WriteWord(buffer, at + 40, 0);
            vm.Layout.WriteBig(buffer, at + 48, length);
            vm.Layout.WriteWord(buffer, at + 56, 0);
            vm.Layout.WriteWord(buffer, at + 60, 0);
        }
    }
}
