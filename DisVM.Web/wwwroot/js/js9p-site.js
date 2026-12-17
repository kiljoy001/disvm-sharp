(function () {
  'use strict';

  const P = window.js9p;
  const names = {};
  [
    ['Tversion', P.Tversion], ['Rversion', P.Rversion],
    ['Tauth', P.Tauth], ['Rauth', P.Rauth],
    ['Tattach', P.Tattach], ['Rattach', P.Rattach],
    ['Terror', P.Terror], ['Rerror', P.Rerror],
    ['Tflush', P.Tflush], ['Rflush', P.Rflush],
    ['Twalk', P.Twalk], ['Rwalk', P.Rwalk],
    ['Topen', P.Topen], ['Ropen', P.Ropen],
    ['Tcreate', P.Tcreate], ['Rcreate', P.Rcreate],
    ['Tread', P.Tread], ['Rread', P.Rread],
    ['Twrite', P.Twrite], ['Rwrite', P.Rwrite],
    ['Tclunk', P.Tclunk], ['Rclunk', P.Rclunk],
    ['Tremove', P.Tremove], ['Rremove', P.Rremove],
    ['Tstat', P.Tstat], ['Rstat', P.Rstat],
    ['Twstat', P.Twstat], ['Rwstat', P.Rwstat],
  ].forEach(pair => { names[pair[1]] = pair[0]; });

  let tree = null;
  let session = null;
  let nextTag = 1;
  let nextFid = 100;
  let log = [];
  let selectedPath = '/readme.txt';

  function resetState() {
    tree = new P.MemoryTree();
    tree.mkdir('/hello');
    tree.writeFile('/hello/world.txt',
      'hello from js9p 9P2000 — served in your browser\n', 0o644, 'glenda');
    tree.writeFile('/readme.txt',
      'This file is read through real 9P2000 Tversion/Tattach/Twalk/Topen/Tread messages.\n' +
      'The js9p server core is running directly in this page; no host filesystem is involved.\n',
      0o644, 'glenda');
    session = P.createServer({ tree: tree, msize: 8192 }).newSession();
    nextTag = 1;
    nextFid = 100;
    log = [];
    selectedPath = '/readme.txt';
    rpc(P.Tversion, w => {
      w.u32(8192);
      w.str('9P2000');
    }, 'negotiate msize + 9P2000', P.NOTAG);
    const fid = 1;
    const attach = rpc(P.Tattach, w => {
      w.u32(fid);
      w.u32(P.NOFID);
      w.str('glenda');
      w.str('');
    }, 'root fid 1');
    void attach;
  }

  function takeTag() {
    const t = nextTag;
    nextTag = (nextTag % 0xfffd) + 1;
    return t;
  }

  function allocFid() {
    return nextFid++;
  }

  function rpc(type, bodyFn, detail, forcedTag) {
    const tag = forcedTag !== undefined ? forcedTag : takeTag();
    const bw = new P.Writer(64);
    if (bodyFn) bodyFn(bw);
    const req = P.encodeMessage(type, tag, bw);
    const resp = session.handle(req);
    const rr = new P.Reader(resp);
    const size = rr.u32();
    const rtype = rr.u8();
    const rtag = rr.u16();
    let err = null;
    if (rtype === P.Rerror) err = rr.str();
    log.unshift({
      reqType: type,
      reqTag: tag,
      reqSize: req.length,
      resType: rtype,
      resTag: rtag,
      resSize: size,
      detail: detail || '',
      error: err,
    });
    if (log.length > 160) log.length = 160;
    if (rtype === P.Rerror) throw new Error(err);
    return { rr, body: resp.subarray(7), bytes: resp };
  }

  function parseQid(rr) {
    return { type: rr.u8(), vers: rr.u32(), path: rr.u64() };
  }

  function walkPath(fid, path, newfid) {
    const names = path.split('/').filter(Boolean);
    const res = rpc(P.Twalk, w => {
      w.u32(fid);
      w.u32(newfid);
      w.u16(names.length);
      names.forEach(n => w.str(n));
    }, path === '/' ? 'clone root' : 'walk ' + path);
    const nqid = res.rr.u16();
    for (let i = 0; i < nqid; i++) parseQid(res.rr);
    if (nqid !== names.length) throw new Error('partial walk: ' + path);
    return res;
  }

  function openFid(fid, mode, detail) {
    const res = rpc(P.Topen, w => {
      w.u32(fid);
      w.u8(mode);
    }, detail || ('fid ' + fid + ' mode ' + mode));
    parseQid(res.rr);
    res.rr.u32(); // iounit
    return res;
  }

  function readFid(fid, offset, count) {
    const res = rpc(P.Tread, w => {
      w.u32(fid);
      w.u64(offset);
      w.u32(count);
    }, 'fid ' + fid + ' off ' + offset);
    const n = res.rr.u32();
    return new Uint8Array(res.rr.bytes(n));
  }

  function writeFid(fid, offset, bytes) {
    const res = rpc(P.Twrite, w => {
      w.u32(fid);
      w.u64(offset);
      w.u32(bytes.length);
      w.bytes(bytes);
    }, 'fid ' + fid + ' off ' + offset + ' ' + bytes.length + 'B');
    res.rr.u32();
    return res;
  }

  function clunkFid(fid) {
    rpc(P.Tclunk, w => w.u32(fid), 'clunk fid ' + fid);
  }

  function concatBytes(parts) {
    let total = 0;
    for (const p of parts) total += p.length;
    const out = new Uint8Array(total);
    let at = 0;
    for (const p of parts) {
      out.set(p, at);
      at += p.length;
    }
    return out;
  }

  function readAllFid(fid) {
    const chunks = [];
    let off = 0;
    for (;;) {
      const chunk = readFid(fid, off, 4096);
      if (chunk.length === 0) break;
      chunks.push(chunk);
      off += chunk.length;
    }
    return { data: concatBytes(chunks), size: off };
  }

  function parseDirData(data) {
    const entries = [];
    const r = new P.Reader(data);
    while (r.p < r.end) entries.push(P.decodeStat(r));
    return entries;
  }

  function listDir(path) {
    const fid = allocFid();
    try {
      walkPath(1, path, fid);
      openFid(fid, P.OREAD, 'open dir ' + path);
      const all = readAllFid(fid);
      return parseDirData(all.data).filter(e => e.name !== '.' && e.name !== '..');
    } finally {
      clunkFid(fid);
    }
  }

  function readFile(path) {
    const fid = allocFid();
    try {
      walkPath(1, path, fid);
      openFid(fid, P.OREAD, 'open ' + path);
      return readAllFid(fid);
    } finally {
      clunkFid(fid);
    }
  }

  function writeFile(path, content) {
    const clean = '/' + path.split('/').filter(Boolean).join('/');
    if (clean === '/') throw new Error('cannot write root');
    const bytes = P.utf8Encode(content);
    const existing = tree.lookup(clean);
    if (existing) {
      const fid = allocFid();
      try {
        walkPath(1, clean, fid);
        openFid(fid, P.OWRITE | P.OTRUNC, 'truncate + open ' + clean);
        writeFid(fid, 0, bytes);
      } finally {
        clunkFid(fid);
      }
      return;
    }
    const slash = clean.lastIndexOf('/');
    const parent = slash <= 0 ? '/' : clean.slice(0, slash);
    const name = clean.slice(slash + 1);
    const fid = allocFid();
    try {
      walkPath(1, parent, fid);
      const res = rpc(P.Tcreate, w => {
        w.u32(fid);
        w.str(name);
        w.u32(0o644);
        w.u8(P.ORDWR);
      }, 'create ' + clean);
      parseQid(res.rr);
      res.rr.u32();
      writeFid(fid, 0, bytes);
    } finally {
      clunkFid(fid);
    }
  }

  function removeFile(path) {
    const fid = allocFid();
    walkPath(1, path, fid);
    rpc(P.Tremove, w => w.u32(fid), 'remove ' + path);
  }

  function renderTreeInto(container, path, depth) {
    const entries = listDir(path);
    for (const entry of entries) {
      const full = path === '/' ? '/' + entry.name : path + '/' + entry.name;
      const isDir = (entry.mode & P.DMDIR) !== 0;
      const row = document.createElement('button');
      row.type = 'button';
      row.className = 'file-row' + (isDir ? ' dir' : '') +
        (!isDir && full === selectedPath ? ' selected' : '');
      row.style.paddingLeft = (10 + depth * 16) + 'px';
      row.textContent = isDir
        ? '▸ ' + entry.name + '/'
        : entry.name + '  ' + Number(entry.length) + 'B';
      if (isDir) {
        row.disabled = true;
      } else {
        row.addEventListener('click', () => selectFile(full));
      }
      container.appendChild(row);
      if (isDir) renderTreeInto(container, full, depth + 1);
    }
  }

  function renderTrace() {
    const trace = document.getElementById('trace');
    if (!trace) return;
    trace.innerHTML = '';
    const count = document.getElementById('trace-count');
    if (count) count.textContent = log.length + ' frame pair(s)';
    for (const e of log) {
      const row = document.createElement('div');
      row.className = 'trace-row' + (e.error ? ' bad' : '');
      const req = names[e.reqType] || ('T?' + e.reqType);
      const res = names[e.resType] || ('R?' + e.resType);
      row.textContent = '#' + (log.length - log.indexOf(e)) + '  ' +
        req + ' tag=' + e.reqTag + ' ' + e.reqSize + 'B  →  ' +
        res + ' tag=' + e.resTag + ' ' + e.resSize + 'B' +
        (e.error ? '  error: ' + e.error : (e.detail ? '  · ' + e.detail : ''));
      trace.appendChild(row);
    }
  }

  function selectFile(path) {
    selectedPath = path;
    const view = document.getElementById('file-view');
    const meta = document.getElementById('file-meta');
    try {
      const got = readFile(path);
      selectedPath = path;
      if (view) view.textContent = P.utf8Decode(got.data);
      if (meta) meta.textContent = path + ' · ' + got.size + ' bytes read via Tread';
    } catch (err) {
      if (view) view.textContent = 'error: ' + err.message;
      if (meta) meta.textContent = '';
    }
    refreshTree();
    renderTrace();
  }

  function refreshTree() {
    const container = document.getElementById('file-tree');
    if (!container) return;
    container.innerHTML = '';
    try {
      renderTreeInto(container, '/', 0);
    } catch (err) {
      container.textContent = 'error: ' + err.message;
    }
    renderTrace();
  }

  function mount(rootId) {
    const root = document.getElementById(rootId);
    if (!root) return;
    if (!tree) resetState();
    root.innerHTML =
      '<section class="ninep">' +
        '<div class="ninep-head">' +
          '<div>' +
            '<p class="eyebrow">js9p · 9P2000 · in this browser</p>' +
            '<h1>A JavaScript 9P file server on a web page</h1>' +
            '<p class="lede">The file tree below is browsed and edited exclusively by ' +
            'sending little-endian 9P2000 messages to <code>session.handle(frame)</code>. ' +
            'The trace is the actual request/response frames. For a TCP listener, run ' +
            '<code>node js9p/js9p-node.js 5640</code>.</p>' +
          '</div>' +
          '<button class="run" id="js9p-reset">Reset tree</button>' +
        '</div>' +
        '<div class="ninep-grid">' +
          '<div class="panel">' +
            '<h2>Files served</h2>' +
            '<div id="file-tree" class="file-tree"></div>' +
            '<p id="file-meta" class="detail"></p>' +
          '</div>' +
          '<div class="panel">' +
            '<h2>Read through 9P</h2>' +
            '<pre id="file-view" class="file-view"></pre>' +
          '</div>' +
        '</div>' +
        '<div class="panel">' +
          '<h2>Write through 9P</h2>' +
          '<div class="write-row">' +
            '<label>Path<input id="write-path" value="/notes.txt" spellcheck="false"></label>' +
            '<label class="grow">Contents' +
              '<textarea id="write-content" spellcheck="false">written through Tcreate and Twrite\n</textarea>' +
            '</label>' +
            '<button class="run" id="write-btn">Create / overwrite</button>' +
          '</div>' +
        '</div>' +
        '<div class="panel">' +
          '<div class="output-head">' +
            '<h2>9P wire trace</h2><span class="detail" id="trace-count"></span>' +
          '</div>' +
          '<div id="trace" class="trace"></div>' +
        '</div>' +
      '</section>';

    document.getElementById('js9p-reset').addEventListener('click', () => {
      resetState();
      refreshTree();
      selectFile('/readme.txt');
    });
    document.getElementById('write-btn').addEventListener('click', () => {
      const pathEl = document.getElementById('write-path');
      const contentEl = document.getElementById('write-content');
      try {
        writeFile(pathEl.value, contentEl.value);
        selectedPath = '/' + pathEl.value.split('/').filter(Boolean).join('/');
        refreshTree();
        selectFile(selectedPath);
      } catch (err) {
        const meta = document.getElementById('file-meta');
        if (meta) meta.textContent = 'write failed: ' + err.message;
        renderTrace();
      }
    });

    refreshTree();
    selectFile('/readme.txt');
  }

  window.js9pSite = { mount: mount };
})();
