import assert from 'node:assert/strict'
import { __setRootForTests, readAll, writeIfUnchanged } from '../src/Urbe.Browser/wwwroot/numa-vault.js'

class MemoryFile {
  kind = 'file'
  bytes = new Uint8Array()
  async getFile() { return { arrayBuffer: async () => this.bytes.slice().buffer } }
  async createWritable() {
    const file = this
    let next = new Uint8Array()
    return {
      async write(value) { next = new Uint8Array(value).slice() },
      async close() { file.bytes = next }
    }
  }
}

class MemoryDirectory {
  kind = 'directory'
  entriesByName = new Map()
  async getDirectoryHandle(name, { create = false } = {}) {
    const found = this.entriesByName.get(name)
    if (found?.kind === 'directory') return found
    if (found || !create) throw domError('NotFoundError')
    const directory = new MemoryDirectory()
    this.entriesByName.set(name, directory)
    return directory
  }
  async getFileHandle(name, { create = false } = {}) {
    const found = this.entriesByName.get(name)
    if (found?.kind === 'file') return found
    if (found || !create) throw domError('NotFoundError')
    const file = new MemoryFile()
    this.entriesByName.set(name, file)
    return file
  }
  async *entries() { yield* this.entriesByName.entries() }
}

function domError(name) { const error = new Error(name); error.name = name; return error }
const b64 = text => Buffer.from(text, 'utf8').toString('base64')
const decoded = async () => JSON.parse(await readAll()).map(row => ({ path: row.path, text: Buffer.from(row.content, 'base64').toString('utf8') }))

const persistentRoot = new MemoryDirectory()
__setRootForTests(persistentRoot)

await writeIfUnchanged('Notas/primeira.md', b64('# Primeira\n'), null, true)
assert.deepEqual(await decoded(), [{ path: 'Notas/primeira.md', text: '# Primeira\n' }], 'create is readable')

await writeIfUnchanged('Notas/primeira.md', b64('# Primeira\n\nSalva.'), b64('# Primeira\n'), false)
assert.deepEqual(await decoded(), [{ path: 'Notas/primeira.md', text: '# Primeira\n\nSalva.' }], 'save is durable')

// A fresh module instance in the real app receives the same OPFS root after reload. Reinjecting that root models it.
__setRootForTests(persistentRoot)
assert.equal((await decoded())[0].text, '# Primeira\n\nSalva.', 'reopen reads the saved bytes')

await assert.rejects(
  writeIfUnchanged('Notas/primeira.md', b64('lost update'), b64('# Primeira\n'), false),
  /changed-outside/,
  'a stale tab cannot overwrite newer bytes')
assert.equal((await decoded())[0].text, '# Primeira\n\nSalva.', 'conflict leaves the vault unchanged')

await assert.rejects(writeIfUnchanged('../escape.md', b64('x'), null, true), /invalid-path/)
await assert.rejects(writeIfUnchanged('Notas/primeira.md', b64('duplicate'), null, true), /changed-outside/)

console.log('browser vault contract: create/save/reopen/conflict passed')
