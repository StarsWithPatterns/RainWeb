// A small key-value store in the browser (IndexedDB). It holds the chosen folder and the game's save files.

function open() {
  return new Promise((yes, no) => {
    const r = indexedDB.open('rainweb', 1);
    r.onupgradeneeded = () => r.result.createObjectStore('kv');
    r.onsuccess = () => yes(r.result); r.onerror = () => no(r.error);
  });
}
async function use(mode, work) {
  const db = await open();
  try {
    return await new Promise((yes, no) => {
      const t = db.transaction('kv', mode), r = work(t.objectStore('kv'));
      t.oncomplete = () => yes(r?.result); t.onerror = t.onabort = () => no(t.error);
    });
  } finally { db.close(); }
}
export const get = key => use('readonly', s => s.get(key));
export const put = (key, value) => use('readwrite', s => s.put(value, key));
export const remove = key => use('readwrite', s => s.delete(key));
// Every [key, value] whose key starts with prefix.
export async function getAll(prefix) {
  const keys = (await use('readonly', s => s.getAllKeys())).filter(k => k.startsWith(prefix));
  return Promise.all(keys.map(async k => [k, await get(k)]));
}
