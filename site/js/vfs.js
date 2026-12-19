// A small read-only virtual file system over a folder the player picks.
// Everything stays in the browser: files are read locally and never uploaded.
//
// Three backends feed the same tree of nodes:
//   - FileSystemDirectoryHandle (showDirectoryPicker, Chromium) : lazy
//   - FileSystemDirectoryEntry  (drag and drop, all browsers)    : lazy
//   - FileList from <input webkitdirectory>                      : eager
// Paths are case-insensitive, because Rain World mixes "World" and "world".

class MemDir {
  constructor(name) {
    this.kind = 'directory';
    this.name = name;
    this.map = new Map();
  }
  async getChildren() { return this.map; }
}

class MemFile {
  constructor(name, file) {
    this.kind = 'file';
    this.name = name;
    this.file = file;
  }
  async getFile() { return this.file; }
}

class HandleDir {
  constructor(handle) {
    this.kind = 'directory';
    this.name = handle.name;
    this.handle = handle;
    this._kids = null;
  }
  async getChildren() {
    if (!this._kids) {
      const kids = new Map();
      for await (const h of this.handle.values()) {
        kids.set(h.name.toLowerCase(), h.kind === 'directory' ? new HandleDir(h) : new HandleFile(h));
      }
      this._kids = kids;
    }
    return this._kids;
  }
}

class HandleFile {
  constructor(handle) {
    this.kind = 'file';
    this.name = handle.name;
    this.handle = handle;
  }
  async getFile() { return this.handle.getFile(); }
}

class EntryDir {
  constructor(entry) {
    this.kind = 'directory';
    this.name = entry.name;
    this.entry = entry;
    this._kids = null;
  }
  async getChildren() {
    if (!this._kids) {
      const kids = new Map();
      const reader = this.entry.createReader();
      // readEntries returns results in batches until it returns an empty array.
      for (;;) {
        const batch = await new Promise((res, rej) => reader.readEntries(res, rej));
        if (!batch.length) break;
        for (const e of batch) {
          kids.set(e.name.toLowerCase(), e.isDirectory ? new EntryDir(e) : new EntryFile(e));
        }
      }
      this._kids = kids;
    }
    return this._kids;
  }
}

class EntryFile {
  constructor(entry) {
    this.kind = 'file';
    this.name = entry.name;
    this.entry = entry;
  }
  getFile() { return new Promise((res, rej) => this.entry.file(res, rej)); }
}

export function splitPath(path) {
  if (Array.isArray(path)) return path.filter(Boolean);
  return String(path).split(/[\\/]+/).filter(Boolean);
}

export class VFS {
  constructor(root, label) {
    this.root = root;
    this.label = label || root.name;
  }

  static fromHandle(handle) { return new VFS(new HandleDir(handle)); }
  static fromEntry(entry) { return new VFS(new EntryDir(entry)); }

  // files: FileList or array of File with webkitRelativePath set
  // (or plain objects {path, file} in tests).
  static fromFileList(files) {
    let root = null;
    for (const f of files) {
      const rel = f.webkitRelativePath || f.path || f.name;
      const file = f.file || f;
      const parts = splitPath(rel);
      if (!root) root = new MemDir(parts.length > 1 ? parts[0] : 'folder');
      // The first segment is the picked folder itself.
      const segs = parts.length > 1 ? parts.slice(1) : parts;
      let dir = root;
      for (let i = 0; i < segs.length - 1; i++) {
        const key = segs[i].toLowerCase();
        let next = dir.map.get(key);
        if (!next) { next = new MemDir(segs[i]); dir.map.set(key, next); }
        dir = next;
      }
      const name = segs[segs.length - 1];
      dir.map.set(name.toLowerCase(), new MemFile(name, file));
    }
    return new VFS(root || new MemDir('empty'));
  }

  async resolve(path) {
    let node = this.root;
    for (const seg of splitPath(path)) {
      if (!node || node.kind !== 'directory') return null;
      node = (await node.getChildren()).get(seg.toLowerCase()) || null;
    }
    return node;
  }

  async isDir(path) {
    const n = await this.resolve(path);
    return !!n && n.kind === 'directory';
  }

  async list(path) {
    const n = await this.resolve(path);
    if (!n || n.kind !== 'directory') return [];
    return [...(await n.getChildren()).values()];
  }

  async getFile(path) {
    const n = await this.resolve(path);
    return n && n.kind === 'file' ? n.getFile() : null;
  }

  async readText(path) {
    const f = await this.getFile(path);
    return f ? f.text() : null;
  }

  // A new VFS rooted at a subdirectory, or null.
  async sub(path) {
    const n = await this.resolve(path);
    return n && n.kind === 'directory' ? new VFS(n, splitPath(path).join('/')) : null;
  }
}
