import assert from 'node:assert/strict'
import { createServer } from 'node:http'
import { readFile } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { dirname, resolve } from 'node:path'
import { chromium } from 'playwright'

const here = dirname(fileURLToPath(import.meta.url))
const moduleBytes = await readFile(resolve(here, '../src/Urbe.Browser/wwwroot/numa-vault.js'))
const server = createServer((request, response) => {
  if (request.url === '/numa-vault.js') {
    response.writeHead(200, { 'content-type': 'text/javascript; charset=utf-8', 'cache-control': 'no-store' })
    response.end(moduleBytes)
    return
  }
  response.writeHead(200, { 'content-type': 'text/html; charset=utf-8', 'cache-control': 'no-store' })
  response.end('<!doctype html><meta charset="utf-8"><title>Numa OPFS test</title>')
})
await new Promise((resolveReady, reject) => {
  server.once('error', reject)
  server.listen(0, '127.0.0.1', resolveReady)
})

const { port } = server.address()
const browser = await chromium.launch({ headless: true })
const context = await browser.newContext()
const page = await context.newPage()
const b64 = text => Buffer.from(text, 'utf8').toString('base64')

try {
  await page.goto(`http://127.0.0.1:${port}/`)
  const first = b64('# OPFS\n')
  const saved = b64('# OPFS\n\nPersistiu.')
  await page.evaluate(async ({ first, saved }) => {
    const vault = await import('/numa-vault.js')
    await vault.writeIfUnchanged('Notas/opfs.md', first, null, true)
    await vault.writeIfUnchanged('Notas/opfs.md', saved, first, false)
  }, { first, saved })

  await page.reload()
  const reopened = await page.evaluate(async () => JSON.parse(await (await import('/numa-vault.js')).readAll()))
  assert.deepEqual(reopened.map(row => row.path), ['Notas/opfs.md'])
  assert.equal(Buffer.from(reopened[0].content, 'base64').toString('utf8'), '# OPFS\n\nPersistiu.')

  await assert.rejects(
    page.evaluate(async ({ stale, next }) => (await import('/numa-vault.js')).writeIfUnchanged('Notas/opfs.md', next, stale, false),
      { stale: first, next: b64('lost update') }),
    /changed-outside/)
  const afterConflict = await page.evaluate(async () => JSON.parse(await (await import('/numa-vault.js')).readAll()))
  assert.equal(Buffer.from(afterConflict[0].content, 'base64').toString('utf8'), '# OPFS\n\nPersistiu.')
  console.log('browser OPFS: create/save/reload/conflict passed in Chromium')
} finally {
  await context.close()
  await browser.close()
  await new Promise(resolveClosed => server.close(resolveClosed))
}
