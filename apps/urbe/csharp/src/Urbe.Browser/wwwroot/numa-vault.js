const vaultDirectory = 'numa-vault'
let rootOverride = null
let localLock = Promise.resolve()

function checkedPath(path) {
  if (typeof path !== 'string' || path.length === 0 || path.startsWith('/') || path.includes('\\') || path.includes(':'))
    throw new Error('invalid-path')
  const parts = path.split('/')
  if (parts.some(part => part.length === 0 || part === '.' || part === '..')) throw new Error('invalid-path')
  return parts
}

function bytesFromBase64(value) {
  const binary = atob(value)
  const bytes = new Uint8Array(binary.length)
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i)
  return bytes
}

function base64FromBytes(value) {
  let binary = ''
  const bytes = new Uint8Array(value)
  for (let start = 0; start < bytes.length; start += 0x8000)
    binary += String.fromCharCode(...bytes.subarray(start, start + 0x8000))
  return btoa(binary)
}

function equalBytes(left, right) {
  if (left.length !== right.length) return false
  let different = 0
  for (let i = 0; i < left.length; i++) different |= left[i] ^ right[i]
  return different === 0
}

async function vaultRoot() {
  if (rootOverride) return rootOverride
  if (!globalThis.isSecureContext || !globalThis.navigator?.storage?.getDirectory)
    throw new Error('opfs-unavailable: HTTPS e um navegador com OPFS são necessários')
  const root = await globalThis.navigator.storage.getDirectory()
  return root.getDirectoryHandle(vaultDirectory, { create: true })
}

async function withVaultLock(action) {
  if (globalThis.navigator?.locks?.request)
    return globalThis.navigator.locks.request('numa-opfs-vault', { mode: 'exclusive' }, action)
  const previous = localLock
  let release
  localLock = new Promise(resolve => { release = resolve })
  await previous
  try { return await action() } finally { release() }
}

async function entry(root, parts, createDirectories) {
  let directory = root
  for (const part of parts.slice(0, -1))
    directory = await directory.getDirectoryHandle(part, { create: createDirectories })
  return { directory, name: parts.at(-1) }
}

async function existingBytes(directory, name) {
  try {
    const handle = await directory.getFileHandle(name)
    return new Uint8Array(await (await handle.getFile()).arrayBuffer())
  } catch (error) {
    if (error?.name === 'NotFoundError') return null
    throw error
  }
}

async function visit(directory, prefix, rows) {
  for await (const [name, handle] of directory.entries()) {
    const path = prefix ? `${prefix}/${name}` : name
    if (handle.kind === 'directory') await visit(handle, path, rows)
    else rows.push({ path, content: base64FromBytes(await (await handle.getFile()).arrayBuffer()) })
  }
}

export async function readAll() {
  return withVaultLock(async () => {
    const rows = []
    await visit(await vaultRoot(), '', rows)
    rows.sort((a, b) => a.path.localeCompare(b.path, 'en'))
    return JSON.stringify(rows)
  })
}

export async function writeIfUnchanged(path, contentBase64, expectedBase64, create) {
  const parts = checkedPath(path)
  const next = bytesFromBase64(contentBase64)
  return withVaultLock(async () => {
    const root = await vaultRoot()
    const target = await entry(root, parts, create)
    const current = await existingBytes(target.directory, target.name)
    if (create ? current !== null : current === null) throw new Error('changed-outside')
    if (!create && !equalBytes(current, bytesFromBase64(expectedBase64))) throw new Error('changed-outside')

    const handle = await target.directory.getFileHandle(target.name, { create: true })
    const writable = await handle.createWritable({ keepExistingData: false })
    try { await writable.write(next) } finally { await writable.close() }
    const observed = await existingBytes(target.directory, target.name)
    if (observed === null || !equalBytes(observed, next)) throw new Error('write-verification-failed')
  })
}

// Node contract tests inject an in-memory FileSystemDirectoryHandle. The production path never calls this.
export function __setRootForTests(root) { rootOverride = root }
