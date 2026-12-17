/*
 * js9p - a dependency-free 9P2000 file server core.
 *
 * Works under Node (module.exports) and as a plain script under jsvm
 * (globalThis.js9p). The transport is deliberately outside: connect a
 * Session to TCP, a WebSocket, stdio, or an in-process channel.
 */
(function (root, factory) {
  if (typeof module === 'object' && module.exports)
    module.exports = factory();
  else
    root.js9p = factory();
})(typeof globalThis !== 'undefined' ? globalThis : this, function () {
  'use strict';

  const Tversion = 100, Rversion = 101;
  const Tauth = 102, Rauth = 103;
  const Tattach = 104, Rattach = 105;
  const Terror = 106, Rerror = 107;
  const Tflush = 108, Rflush = 109;
  const Twalk = 110, Rwalk = 111;
  const Topen = 112, Ropen = 113;
  const Tcreate = 114, Rcreate = 115;
  const Tread = 116, Rread = 117;
  const Twrite = 118, Rwrite = 119;
  const Tclunk = 120, Rclunk = 121;
  const Tremove = 122, Rremove = 123;
  const Tstat = 124, Rstat = 125;
  const Twstat = 126, Rwstat = 127;

  const NOTAG = 0xffff;
  const NOFID = 0xffffffff;
  const OREAD = 0, OWRITE = 1, ORDWR = 2, OEXEC = 3;
  const OTRUNC = 0x10, OCEXEC = 0x20, ORCLOSE = 0x40;
  const DMDIR = 0x80000000;
  const QTDIR = 0x80;
  const DONOTTOUCH32 = 0xffffffff;
  const DONOTTOUCH64 = 0xffffffffffffffffn;

  function utf8Encode(s) {
    s = String(s);
    const out = [];
    for (let i = 0; i < s.length; i++) {
      let c = s.charCodeAt(i);
      if (c >= 0xd800 && c <= 0xdbff && i + 1 < s.length) {
        const d = s.charCodeAt(i + 1);
        if (d >= 0xdc00 && d <= 0xdfff) {
          c = 0x10000 + ((c - 0xd800) << 10) + (d - 0xdc00);
          i++;
        }
      }
      if (c < 0x80) {
        out.push(c);
      } else if (c < 0x800) {
        out.push(0xc0 | (c >> 6), 0x80 | (c & 0x3f));
      } else if (c < 0x10000) {
        out.push(0xe0 | (c >> 12), 0x80 | ((c >> 6) & 0x3f), 0x80 | (c & 0x3f));
      } else {
        out.push(0xf0 | (c >> 18), 0x80 | ((c >> 12) & 0x3f),
                 0x80 | ((c >> 6) & 0x3f), 0x80 | (c & 0x3f));
      }
    }
    return Uint8Array.from(out);
  }

  function utf8Decode(bytes) {
    let s = '';
    let i = 0;
    while (i < bytes.length) {
      const b = bytes[i++];
      let cp;
      if (b < 0x80) {
        cp = b;
      } else if ((b & 0xe0) === 0xc0) {
        if (i >= bytes.length) break;
        cp = ((b & 0x1f) << 6) | (bytes[i++] & 0x3f);
      } else if ((b & 0xf0) === 0xe0) {
        if (i + 1 >= bytes.length) break;
        cp = ((b & 0x0f) << 12) | ((bytes[i++] & 0x3f) << 6) | (bytes[i++] & 0x3f);
      } else if ((b & 0xf8) === 0xf0) {
        if (i + 2 >= bytes.length) break;
        cp = ((b & 0x07) << 18) | ((bytes[i++] & 0x3f) << 12) |
             ((bytes[i++] & 0x3f) << 6) | (bytes[i++] & 0x3f);
      } else {
        cp = 0xfffd;
      }
      if (cp <= 0xffff) {
        s += String.fromCharCode(cp);
      } else {
        cp -= 0x10000;
        s += String.fromCharCode(0xd800 + (cp >> 10), 0xdc00 + (cp & 0x3ff));
      }
    }
    return s;
  }

  function Writer(cap) {
    this.buf = new Uint8Array(cap || 64);
    this.n = 0;
  }

  Writer.prototype.ensure = function (extra) {
    const need = this.n + extra;
    if (need <= this.buf.length) return;
    let cap = this.buf.length || 64;
    while (cap < need) cap = cap < 4096 ? cap * 2 : cap + 4096;
    const next = new Uint8Array(cap);
    next.set(this.buf.subarray(0, this.n));
    this.buf = next;
  };

  Writer.prototype.u8 = function (v) {
    this.ensure(1);
    this.buf[this.n++] = v & 0xff;
  };

  Writer.prototype.u16 = function (v) {
    this.ensure(2);
    const x = v & 0xffff;
    this.buf[this.n++] = x & 0xff;
    this.buf[this.n++] = (x >>> 8) & 0xff;
  };

  Writer.prototype.u32 = function (v) {
    this.ensure(4);
    const x = v >>> 0;
    this.buf[this.n++] = x & 0xff;
    this.buf[this.n++] = (x >>> 8) & 0xff;
    this.buf[this.n++] = (x >>> 16) & 0xff;
    this.buf[this.n++] = (x >>> 24) & 0xff;
  };

  Writer.prototype.u64 = function (v) {
    this.ensure(8);
    const x = BigInt.asUintN(64, typeof v === 'bigint' ? v : BigInt(v));
    for (let i = 0; i < 8; i++)
      this.buf[this.n++] = Number((x >> BigInt(8 * i)) & 255n);
  };

  Writer.prototype.str = function (s) {
    const bytes = utf8Encode(s);
    if (bytes.length > 0xffff) throw new Error('string too long');
    this.u16(bytes.length);
    this.raw(bytes, 0, bytes.length);
  };

  Writer.prototype.raw = function (bytes, off, len) {
    this.ensure(len);
    this.buf.set(bytes.subarray(off, off + len), this.n);
    this.n += len;
  };

  Writer.prototype.bytes = function (bytes) {
    this.raw(bytes, 0, bytes.length);
  };

  Writer.prototype.slice = function () {
    return new Uint8Array(this.buf.subarray(0, this.n));
  };

  function Reader(buf, start, end) {
    this.buf = buf;
    this.p = start === undefined ? 0 : start;
    this.end = end === undefined ? buf.length : end;
  }

  Reader.prototype.need = function (n) {
    if (n < 0 || this.p + n > this.end) throw new Error('short 9P message');
  };

  Reader.prototype.u8 = function () {
    this.need(1);
    return this.buf[this.p++];
  };

  Reader.prototype.u16 = function () {
    this.need(2);
    const b = this.buf, p = this.p;
    this.p += 2;
    return b[p] | (b[p + 1] << 8);
  };

  Reader.prototype.u32 = function () {
    this.need(4);
    const b = this.buf, p = this.p;
    this.p += 4;
    return (b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24)) >>> 0;
  };

  Reader.prototype.u64 = function () {
    this.need(8);
    const b = this.buf, p = this.p;
    this.p += 8;
    let x = 0n;
    for (let i = 7; i >= 0; i--) x = (x << 8n) | BigInt(b[p + i]);
    return x;
  };

  Reader.prototype.str = function () {
    const n = this.u16();
    this.need(n);
    const bytes = this.buf.subarray(this.p, this.p + n);
    this.p += n;
    return utf8Decode(bytes);
  };

  Reader.prototype.bytes = function (n) {
    this.need(n);
    const bytes = this.buf.subarray(this.p, this.p + n);
    this.p += n;
    return bytes;
  };

  Reader.prototype.remaining = function () {
    return this.end - this.p;
  };

  function encodeQid(w, q) {
    w.u8(q.type & 0xff);
    w.u32(q.vers >>> 0);
    w.u64(q.path);
  }

  function decodeQid(r) {
    return { type: r.u8(), vers: r.u32(), path: r.u64() };
  }

  function encodeStat(stat) {
    const body = new Writer(64);
    body.u16(stat.type >>> 0);
    body.u32(stat.dev >>> 0);
    encodeQid(body, stat.qid);
    body.u32(stat.mode >>> 0);
    body.u32(stat.atime >>> 0);
    body.u32(stat.mtime >>> 0);
    body.u64(stat.length);
    body.str(stat.name);
    body.str(stat.uid);
    body.str(stat.gid);
    body.str(stat.muid);
    if (body.n > 0xffff) throw new Error('stat too large');
    const w = new Writer(body.n + 2);
    w.u16(body.n);
    w.raw(body.buf, 0, body.n);
    return w.slice();
  }

  function decodeStat(r) {
    const n = r.u16();
    r.need(n);
    const sr = new Reader(r.buf, r.p, r.p + n);
    r.p += n;
    const stat = {
      type: sr.u16(),
      dev: sr.u32(),
      qid: decodeQid(sr),
      mode: sr.u32(),
      atime: sr.u32(),
      mtime: sr.u32(),
      length: sr.u64(),
      name: sr.str(),
      uid: sr.str(),
      gid: sr.str(),
      muid: sr.str(),
    };
    if (sr.remaining() !== 0) throw new Error('bad stat length');
    return stat;
  }

  function encodeMessage(type, tag, body) {
    const bodyBytes = body instanceof Writer ? body.slice() : (body || new Uint8Array(0));
    const w = new Writer(bodyBytes.length + 7);
    w.u32(bodyBytes.length + 7);
    w.u8(type);
    w.u16(tag);
    w.bytes(bodyBytes);
    return w.slice();
  }

  function toBytes(value) {
    if (value instanceof Uint8Array) return new Uint8Array(value);
    if (typeof value === 'string') return utf8Encode(value);
    if (Array.isArray(value)) return Uint8Array.from(value);
    throw new TypeError('expected a string or Uint8Array');
  }

  function nowSeconds() {
    return Math.floor(Date.now() / 1000) >>> 0;
  }

  function MemoryTree(options) {
    options = options || {};
    this.uname = options.uname || 'none';
    this.nextPath = 1n;
    const t = nowSeconds();
    this.root = {
      name: '/',
      mode: (DMDIR | (options.rootMode === undefined ? 0o777 : options.rootMode)) >>> 0,
      atime: t,
      mtime: t,
      uid: this.uname,
      gid: this.uname,
      muid: this.uname,
      qid: { type: QTDIR, vers: 0, path: this.nextPath++ },
      data: new Uint8Array(0),
      children: new Map(),
      parent: null,
    };
  }

  MemoryTree.prototype._newNode = function (name, mode, isDir, uid) {
    const t = nowSeconds();
    const user = uid || this.uname;
    return {
      name: name,
      mode: ((mode & 0o777) | (isDir ? DMDIR : 0)) >>> 0,
      atime: t,
      mtime: t,
      uid: user,
      gid: user,
      muid: user,
      qid: { type: isDir ? QTDIR : 0, vers: 0, path: this.nextPath++ },
      data: new Uint8Array(0),
      children: isDir ? new Map() : null,
      parent: null,
    };
  };

  MemoryTree.prototype._bump = function (node, updateTime) {
    node.qid.vers = (node.qid.vers + 1) >>> 0;
    if (updateTime !== false) node.mtime = nowSeconds();
  };

  MemoryTree.prototype._isDir = function (node) {
    return (node.mode & DMDIR) !== 0;
  };

  MemoryTree.prototype._bits = function (node, uname) {
    return uname === node.uid ? ((node.mode >>> 6) & 7) : (node.mode & 7);
  };

  MemoryTree.prototype._can = function (node, access, uname) {
    const bits = this._bits(node, uname);
    if (access === OREAD) return (bits & 4) !== 0;
    if (access === OWRITE) return (bits & 2) !== 0;
    if (access === ORDWR) return (bits & 6) === 6;
    if (access === OEXEC) return (bits & 1) !== 0;
    return false;
  };

  MemoryTree.prototype._canWriteDir = function (node, uname) {
    const bits = this._bits(node, uname);
    return (bits & 2) !== 0 && (bits & 1) !== 0;
  };

  MemoryTree.prototype.isDir = function (node) {
    return this._isDir(node);
  };

  MemoryTree.prototype.attach = function (uname, aname) {
    if (!aname || aname === '/' || aname === '.') return this.root;
    let p = String(aname);
    if (p[0] !== '/') p = '/' + p;
    const node = this.lookup(p);
    if (!node) throw new Error('unknown attach name');
    return node;
  };

  MemoryTree.prototype.walk = function (node, name) {
    if (!this._isDir(node)) return null;
    if (name === '.') return node;
    if (name === '..') return node.parent || node;
    if (name === '' || name.indexOf('/') >= 0) return null;
    const child = node.children.get(name);
    return child || null;
  };

  MemoryTree.prototype.parent = function (node) {
    return node.parent;
  };

  MemoryTree.prototype.children = function (node) {
    if (!this._isDir(node)) return [];
    return Array.from(node.children.values()).sort(function (a, b) {
      return a.name < b.name ? -1 : (a.name > b.name ? 1 : 0);
    });
  };

  MemoryTree.prototype.stat = function (node) {
    const dir = this._isDir(node);
    return {
      type: 0,
      dev: 0,
      qid: { type: node.qid.type, vers: node.qid.vers, path: node.qid.path },
      mode: node.mode >>> 0,
      atime: node.atime >>> 0,
      mtime: node.mtime >>> 0,
      length: dir ? 0n : BigInt(node.data.length),
      name: node.name,
      uid: node.uid,
      gid: node.gid,
      muid: node.muid,
    };
  };

  MemoryTree.prototype.lookup = function (path) {
    const parts = String(path).split('/');
    let node = this.root;
    for (let i = 0; i < parts.length; i++) {
      if (parts[i] === '') continue;
      node = this.walk(node, parts[i]);
      if (!node) return null;
    }
    return node;
  };

  MemoryTree.prototype.mkdir = function (path, mode, uname) {
    const parts = String(path).split('/');
    let node = this.root;
    const perm = mode === undefined ? 0o777 : mode;
    for (let i = 0; i < parts.length; i++) {
      if (parts[i] === '') continue;
      if (parts[i] === '.' || parts[i] === '..') throw new Error('bad path');
      let child = node.children.get(parts[i]);
      if (child) {
        if (!this._isDir(child)) throw new Error('not a directory: ' + parts[i]);
        node = child;
        continue;
      }
      child = this._newNode(parts[i], perm, true, uname);
      child.parent = node;
      node.children.set(parts[i], child);
      this._bump(node);
      node = child;
    }
    return node;
  };

  MemoryTree.prototype.writeFile = function (path, data, mode, uname) {
    const p = String(path);
    const slash = p.lastIndexOf('/');
    const parentPath = slash <= 0 ? '/' : p.slice(0, slash);
    const name = p.slice(slash + 1);
    if (!name || name === '.' || name === '..') throw new Error('bad file name');
    const parent = this.lookup(parentPath) || this.mkdir(parentPath, 0o777, uname);
    if (!this._isDir(parent)) throw new Error('not a directory');
    const bytes = toBytes(data);
    let node = parent.children.get(name);
    if (node) {
      if (this._isDir(node)) throw new Error('is a directory');
      node.data = bytes;
      this._bump(node);
      return node;
    }
    node = this._newNode(name, mode === undefined ? 0o666 : mode, false, uname);
    node.data = bytes;
    node.parent = parent;
    parent.children.set(name, node);
    this._bump(parent);
    return node;
  };

  MemoryTree.prototype.readFile = function (path) {
    const node = this.lookup(path);
    if (!node) throw new Error('file does not exist');
    if (this._isDir(node)) throw new Error('is a directory');
    return new Uint8Array(node.data);
  };

  MemoryTree.prototype.open = function (node, mode, uname) {
    const flags = mode >>> 0;
    const access = flags & 3;
    if (!this._can(node, access, uname)) throw new Error('permission denied');
    if (this._isDir(node) && (access === OWRITE || access === ORDWR))
      throw new Error('is a directory');
    if ((flags & OTRUNC) !== 0) {
      if (this._isDir(node)) throw new Error('is a directory');
      if (access === OREAD) throw new Error('permission denied');
      node.data = new Uint8Array(0);
      this._bump(node);
    }
  };

  MemoryTree.prototype.read = function (node, offset, count) {
    if (this._isDir(node)) throw new Error('is a directory');
    if (offset < 0 || count <= 0 || offset >= node.data.length) return new Uint8Array(0);
    const end = Math.min(node.data.length, offset + count);
    return node.data.slice(offset, end);
  };

  MemoryTree.prototype.write = function (node, offset, data) {
    if (this._isDir(node)) throw new Error('is a directory');
    if (offset < 0) throw new Error('negative offset');
    if (!Number.isSafeInteger(offset + data.length)) throw new Error('offset too large');
    const end = offset + data.length;
    if (end > node.data.length) {
      const next = new Uint8Array(end);
      next.set(node.data);
      node.data = next;
    }
    node.data.set(data, offset);
    this._bump(node);
    return data.length;
  };

  MemoryTree.prototype.create = function (parent, name, perm, mode, uname) {
    if (!this._isDir(parent)) throw new Error('not a directory');
    if (!this._canWriteDir(parent, uname)) throw new Error('permission denied');
    if (!name || name === '.' || name === '..' || name.indexOf('/') >= 0)
      throw new Error('bad file name');
    if (parent.children.has(name)) throw new Error('file already exists');
    const p = perm >>> 0;
    const isDir = (p & DMDIR) !== 0;
    const access = mode >>> 0 & 3;
    if (isDir && (access === OWRITE || access === ORDWR))
      throw new Error('is a directory');
    if (isDir && !this._canWriteDir(parent, uname)) throw new Error('permission denied');
    const node = this._newNode(name, p & 0o777, isDir, uname);
    node.parent = parent;
    parent.children.set(name, node);
    this._bump(parent);
    return node;
  };

  MemoryTree.prototype.remove = function (node) {
    if (!node.parent) throw new Error('cannot remove root');
    if (this._isDir(node) && node.children.size !== 0) throw new Error('directory not empty');
    node.parent.children.delete(node.name);
    this._bump(node.parent);
    node.parent = null;
  };

  MemoryTree.prototype.wstat = function (node, stat) {
    if (stat.name !== '' && stat.name !== node.name) {
      if (stat.name === '.' || stat.name === '..' || stat.name.indexOf('/') >= 0)
        throw new Error('bad file name');
      const parent = node.parent;
      if (!parent) throw new Error('cannot rename root');
      if (parent.children.has(stat.name)) throw new Error('file already exists');
      parent.children.delete(node.name);
      node.name = stat.name;
      parent.children.set(stat.name, node);
      this._bump(parent);
    }
    if ((stat.mode >>> 0) !== DONOTTOUCH32) {
      const isDir = this._isDir(node);
      node.mode = (((stat.mode >>> 0) & 0o777) | (isDir ? DMDIR : 0)) >>> 0;
    }
    if ((stat.atime >>> 0) !== DONOTTOUCH32) node.atime = stat.atime >>> 0;
    let setMtime = false;
    if ((stat.mtime >>> 0) !== DONOTTOUCH32) {
      node.mtime = stat.mtime >>> 0;
      setMtime = true;
    }
    if (stat.length !== DONOTTOUCH64) {
      if (this._isDir(node)) throw new Error('is a directory');
      if (stat.length < 0n || stat.length > BigInt(Number.MAX_SAFE_INTEGER))
        throw new Error('bad length');
      const len = Number(stat.length);
      const next = new Uint8Array(len);
      next.set(node.data.subarray(0, Math.min(node.data.length, len)));
      node.data = next;
    }
    if (stat.uid !== '') node.uid = stat.uid;
    if (stat.gid !== '') node.gid = stat.gid;
    if (stat.muid !== '') node.muid = stat.muid;
    this._bump(node, !setMtime);
  };

  function isDir(tree, node) {
    if (typeof tree.isDir === 'function') return tree.isDir(node);
    return (tree.stat(node).mode & DMDIR) !== 0;
  }

  function buildDirRecords(tree, node) {
    const records = [];
    const self = tree.stat(node);
    self.name = '.';
    records.push({ start: 0, bytes: encodeStat(self) });
    const parentNode = (typeof tree.parent === 'function' && tree.parent(node)) || node;
    const par = tree.stat(parentNode);
    par.name = '..';
    records.push({ start: 0, bytes: encodeStat(par) });
    const kids = tree.children(node);
    for (let i = 0; i < kids.length; i++) {
      const st = tree.stat(kids[i]);
      records.push({ start: 0, bytes: encodeStat(st) });
    }
    let pos = 0;
    for (let j = 0; j < records.length; j++) {
      records[j].start = pos;
      pos += records[j].bytes.length;
    }
    return { records: records, total: pos };
  }

  function readDirectory(tree, node, offset, count) {
    const built = buildDirRecords(tree, node);
    if (offset > built.total) throw new Error('bad directory offset');
    if (offset === built.total) return new Uint8Array(0);
    const records = built.records;
    let idx = -1;
    for (let i = 0; i < records.length; i++) {
      if (records[i].start === offset) {
        idx = i;
        break;
      }
    }
    if (idx < 0) throw new Error('bad directory offset');
    const parts = [];
    let used = 0;
    for (let j = idx; j < records.length; j++) {
      const b = records[j].bytes;
      if (used + b.length > count) {
        if (j === idx) throw new Error('directory read count too small');
        break;
      }
      parts.push(b);
      used += b.length;
    }
    const out = new Uint8Array(used);
    let at = 0;
    for (let k = 0; k < parts.length; k++) {
      out.set(parts[k], at);
      at += parts[k].length;
    }
    return out;
  }

  function safeOffset(v) {
    if (v < 0n || v > BigInt(Number.MAX_SAFE_INTEGER))
      throw new Error('offset too large');
    return Number(v);
  }

  function createServer(options) {
    options = options || {};
    const tree = options.tree || new MemoryTree(options.treeOptions);
    const maxMsize = options.maxMsize || 65536;
    const defaultMsize = Math.min(options.msize || 8192, maxMsize);

    function newSession() {
      const session = {
        fids: new Map(),
        msize: defaultMsize,
        maxMsize: maxMsize,
        handle: null,
      };

      function finish(type, tag, body) {
        const bytes = encodeMessage(type, tag, body);
        if (bytes.length > session.msize && type !== Rversion)
          throw new Error('response exceeds msize');
        return bytes;
      }

      function readFid(fid) {
        const b = session.fids.get(fid);
        if (!b) throw new Error('unknown fid');
        return b;
      }

      session.handle = function (frame) {
        if (!(frame instanceof Uint8Array)) frame = new Uint8Array(frame);
        if (frame.length < 7) throw new Error('short 9P message');
        const head = new Reader(frame, 0, frame.length);
        const size = head.u32();
        if (size < 7 || size !== frame.length) throw new Error('bad message size');
        if (size > maxMsize) throw new Error('message too large');
        const type = head.u8();
        const tag = head.u16();
        const r = new Reader(frame, 7, size);
        try {
          const res = dispatch(type, tag, r);
          return finish(res.type, tag, res.body);
        } catch (err) {
          const msg = err && err.message ? err.message : String(err);
          const body = new Writer(32);
          body.str(msg.length > 120 ? msg.slice(0, 120) : msg);
          return finish(Rerror, tag, body);
        }
      };

      function dispatch(type, tag, r) {
        switch (type) {
          case Tversion: {
            const clientMsize = r.u32();
            const version = r.str();
            session.msize = Math.min(maxMsize, clientMsize || defaultMsize);
            if (session.msize < 64) session.msize = 64;
            session.fids.clear();
            const replyVersion = version === '9P2000' ? '9P2000' : 'unknown';
            const b = new Writer(16);
            b.u32(session.msize);
            b.str(replyVersion);
            return { type: Rversion, body: b };
          }
          case Tauth:
            throw new Error('authentication not supported');
          case Tattach: {
            const fid = r.u32();
            r.u32(); // afid
            const uname = r.str();
            const aname = r.str();
            if (session.fids.has(fid)) throw new Error('fid already in use');
            const node = tree.attach(uname, aname);
            session.fids.set(fid, {
              node: node, open: false, omode: 0, offset: 0, uname: uname, orclose: false,
            });
            const b = new Writer(16);
            encodeQid(b, tree.stat(node).qid);
            return { type: Rattach, body: b };
          }
          case Tflush: {
            const oldtag = r.u16();
            const b = new Writer(2);
            b.u16(oldtag);
            return { type: Rflush, body: b };
          }
          case Twalk: {
            const fid = r.u32();
            const newfid = r.u32();
            const nwname = r.u16();
            if (nwname > 16) throw new Error('too many names in walk');
            const names = [];
            for (let i = 0; i < nwname; i++) names.push(r.str());
            const b = readFid(fid);
            if (newfid !== fid && session.fids.has(newfid))
              throw new Error('fid already in use');
            let cur = b.node;
            const qids = [];
            let failed = false;
            for (let j = 0; j < names.length; j++) {
              const next = tree.walk(cur, names[j]);
              if (!next) {
                failed = true;
                break;
              }
              cur = next;
              qids.push(tree.stat(cur).qid);
            }
            if (failed) {
              if (qids.length === 0) throw new Error('file does not exist');
              const out = new Writer(2 + qids.length * 13);
              out.u16(qids.length);
              for (let q = 0; q < qids.length; q++) encodeQid(out, qids[q]);
              return { type: Rwalk, body: out };
            }
            if (newfid === fid) {
              b.node = cur;
              b.open = false;
              b.omode = 0;
              b.offset = 0;
              b.orclose = false;
            } else {
              session.fids.set(newfid, {
                node: cur, open: false, omode: 0, offset: 0,
                uname: b.uname, orclose: false,
              });
            }
            const out = new Writer(2 + qids.length * 13);
            out.u16(qids.length);
            for (let q = 0; q < qids.length; q++) encodeQid(out, qids[q]);
            return { type: Rwalk, body: out };
          }
          case Topen: {
            const fid = r.u32();
            const mode = r.u8();
            const b = readFid(fid);
            if (b.open) throw new Error('fid already open');
            tree.open(b.node, mode, b.uname);
            b.open = true;
            b.omode = mode;
            b.offset = 0;
            b.orclose = (mode & ORCLOSE) !== 0;
            const out = new Writer(17);
            encodeQid(out, tree.stat(b.node).qid);
            out.u32(0);
            return { type: Ropen, body: out };
          }
          case Tcreate: {
            const fid = r.u32();
            const name = r.str();
            const perm = r.u32();
            const mode = r.u8();
            const b = readFid(fid);
            const node = tree.create(b.node, name, perm, mode, b.uname);
            b.node = node;
            b.open = true;
            b.omode = mode;
            b.offset = 0;
            b.orclose = (mode & ORCLOSE) !== 0;
            const out = new Writer(17);
            encodeQid(out, tree.stat(node).qid);
            out.u32(0);
            return { type: Rcreate, body: out };
          }
          case Tread: {
            const fid = r.u32();
            const offset = safeOffset(r.u64());
            let count = r.u32();
            const b = readFid(fid);
            if (!b.open) throw new Error('fid not open');
            const access = b.omode & 3;
            if (access !== OREAD && access !== ORDWR && access !== OEXEC)
              throw new Error('fid not open for reading');
            const maxData = session.msize - 11;
            if (count > maxData) count = maxData;
            let data;
            if (isDir(tree, b.node))
              data = readDirectory(tree, b.node, offset, count);
            else
              data = tree.read(b.node, offset, count);
            if (data.length > count) data = data.subarray(0, count);
            b.offset = offset + data.length;
            const out = new Writer(4 + data.length);
            out.u32(data.length);
            out.bytes(data);
            return { type: Rread, body: out };
          }
          case Twrite: {
            const fid = r.u32();
            const offset = safeOffset(r.u64());
            const count = r.u32();
            const data = r.bytes(count);
            const b = readFid(fid);
            if (!b.open) throw new Error('fid not open');
            const access = b.omode & 3;
            if (access !== OWRITE && access !== ORDWR)
              throw new Error('fid not open for writing');
            if (isDir(tree, b.node)) throw new Error('is a directory');
            const n = tree.write(b.node, offset, data);
            b.offset = offset + n;
            const out = new Writer(4);
            out.u32(n);
            return { type: Rwrite, body: out };
          }
          case Tclunk: {
            const fid = r.u32();
            const b = readFid(fid);
            session.fids.delete(fid);
            if (b.orclose && typeof tree.parent === 'function' && tree.parent(b.node))
              tree.remove(b.node);
            return { type: Rclunk, body: new Uint8Array(0) };
          }
          case Tremove: {
            const fid = r.u32();
            const b = readFid(fid);
            tree.remove(b.node);
            session.fids.delete(fid);
            return { type: Rremove, body: new Uint8Array(0) };
          }
          case Tstat: {
            const fid = r.u32();
            const b = readFid(fid);
            const bytes = encodeStat(tree.stat(b.node));
            const out = new Writer(bytes.length);
            out.bytes(bytes);
            return { type: Rstat, body: out };
          }
          case Twstat: {
            const fid = r.u32();
            const stat = decodeStat(r);
            const b = readFid(fid);
            tree.wstat(b.node, stat);
            return { type: Rwstat, body: new Uint8Array(0) };
          }
          default:
            throw new Error('unknown message type ' + type);
        }
      }

      return session;
    }

    return {
      tree: tree,
      maxMsize: maxMsize,
      defaultMsize: defaultMsize,
      newSession: newSession,
    };
  }

  return {
    Tversion, Rversion, Tauth, Rauth, Tattach, Rattach, Terror, Rerror,
    Tflush, Rflush, Twalk, Rwalk, Topen, Ropen, Tcreate, Rcreate,
    Tread, Rread, Twrite, Rwrite, Tclunk, Rclunk, Tremove, Rremove,
    Tstat, Rstat, Twstat, Rwstat,
    NOTAG, NOFID, OREAD, OWRITE, ORDWR, OEXEC, OTRUNC, OCEXEC, ORCLOSE,
    DMDIR, QTDIR,
    Writer, Reader, utf8Encode, utf8Decode,
    encodeQid, decodeQid, encodeStat, decodeStat, encodeMessage,
    MemoryTree, createServer,
  };
});
