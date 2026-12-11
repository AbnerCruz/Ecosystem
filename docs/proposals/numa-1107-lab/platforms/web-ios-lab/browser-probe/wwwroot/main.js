import { dotnet } from './_framework/dotnet.js'
// LAB ONLY: camada de persistencia da sonda (nao e IUrbeVaultStorage do produto, nao e Eco Sync).
// ?seed=1 liga o vault em /vault (FS virtual do Emscripten). ?persist=1 espelha /vault em IndexedDB (debounce)
// e restaura ANTES do Main/seed. ?persist=0 (ou ausente) = comportamento anterior (memoria, some no reload).
const q = new URLSearchParams(globalThis.location.search);
const persist = q.get('persist') === '1';
const dotnetRuntime = await dotnet.withDiagnosticTracing(false).withApplicationArgumentsFromQuery().create();
const config = dotnetRuntime.getConfig();
if (persist) {
  const FS = dotnetRuntime.Module.FS;
  console.log('PERSIST: FS disponivel=' + (typeof FS?.readFile));
  const idb = await new Promise((res, rej) => { const r = indexedDB.open('urbe-lab-vault', 1);
    r.onupgradeneeded = () => r.result.createObjectStore('files'); r.onsuccess = () => res(r.result); r.onerror = () => rej(r.error); });
  const tx = (mode, fn) => new Promise((res, rej) => { const t = idb.transaction('files', mode); const out = fn(t.objectStore('files'));
    t.oncomplete = () => res(out.result); t.onerror = () => rej(t.error); });
  const all = await new Promise((res, rej) => { const t = idb.transaction('files'); const s = t.objectStore('files');
    const ks = s.getAllKeys(), vs = s.getAll(); t.oncomplete = () => res(ks.result.map((k, i) => [k, vs.result[i]])); t.onerror = () => rej(t.error); });
  for (const [path, text] of all) {
    const dir = path.substring(0, path.lastIndexOf('/')); if (dir) FS.mkdirTree(dir);
    FS.writeFile(path, text);
  }
  console.log('PERSIST: restaurados ' + all.length + ' arquivos do IndexedDB');
  const walk = (dir, out) => { for (const n of FS.readdir(dir)) { if (n === '.' || n === '..') continue; const p = dir + '/' + n;
    const st = FS.stat(p); if (FS.isDir(st.mode)) walk(p, out); else if (p.endsWith('.md') || p.endsWith('.json')) out[p] = FS.readFile(p, { encoding: 'utf8' }); } };
  let last = null;
  setInterval(async () => {
    try {
      const snap = {}; if (FS.analyzePath('/vault').exists) walk('/vault', snap);
      const s = JSON.stringify(snap); if (s === last || Object.keys(snap).length === 0) return;
      await new Promise((res, rej) => { const t = idb.transaction('files', 'readwrite'); const st = t.objectStore('files'); st.clear();
        for (const [k, v] of Object.entries(snap)) st.put(v, k); t.oncomplete = res; t.onerror = () => rej(t.error); });
      last = s; console.log('PERSIST: gravados ' + Object.keys(snap).length + ' arquivos no IndexedDB');
    } catch (e) { console.log('PERSIST-ERRO: ' + e); }
  }, 1000);
}
await dotnetRuntime.runMain(config.mainAssemblyName, [globalThis.location.href]);
