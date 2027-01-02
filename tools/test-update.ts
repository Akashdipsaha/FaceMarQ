/**
 * Tries the Update button on a running FaceMarQ in Docker that has no account yet:
 *   node tools/test-update.ts <folder of compose.yaml> <folder made by tools/release.sh> [project]
 * It publishes made-up versions inside Docker: a damaged one, one that ends, one that hangs, and one that works.
 */
import { execFileSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'

const [folder, release, project = 'facemarq'] = process.argv.slice(2) as [string, string, string?]
const env = { ...process.env, MSYS_NO_PATHCONV: '1', FACEMARQ_UPDATES: 'http://updates' }
const run = (...a: string[]) => execFileSync('docker', a, { env, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 1 << 26 })
const compose = (...a: string[]) => run('compose', '--project-directory', folder, '-f', join(folder, 'compose.yaml'), '-p', project, ...a)
const say = (s: string) => console.log(`${new Date().toISOString().slice(11, 19)} ${s}`)
const wait = (s: number) => new Promise((r) => setTimeout(r, s * 1000))
const check = (ok: unknown, what: string) => {
  if (!ok) throw new Error(`Not as expected: ${what}`)
  say(`ok: ${what}`)
}

const site = mkdtempSync(join(tmpdir(), 'fm-update-'))
const web = `${project}-updates`
/** Publishes the real program under another number, changed by a command that runs in its folder. */
function publish(version: string, change = 'true', damage = false) {
  const to = join(site, 'download', `v${version}`)
  mkdirSync(to, { recursive: true })
  mkdirSync(join(site, 'latest/download'), { recursive: true })
  const pack = join(to, 'FaceMarQ-linux-x64.tar.gz')
  run('run', '--rm', '--user', 'root', '-v', `${resolve(release)}:/from:ro`, '-v', `${resolve(to)}:/to`, '--entrypoint', 'bash', 'facemarq', '-ec',
    `mkdir /new; cd /new; tar xzf /from/FaceMarQ-linux-x64.tar.gz; echo ${version} >version; ${change}; tar cf - . | gzip -1 >/to/FaceMarQ-linux-x64.tar.gz; chmod 666 /to/*`)
  const all = readFileSync(pack)
  writeFileSync(join(site, 'latest/download/version.json'), JSON.stringify({ version, size: all.length, sha256: damage ? '0'.repeat(64) : createHash('sha256').update(all).digest('hex'), news: [{ version, text: `Test ${version}` }, { version: '1.0.0', text: 'Old' }] }))
}

type State = { version: string; latest: string | null; news: string[]; step: string; error: string | null; failed: string | null; back: string | null; left: string | null; offered: boolean }
let cookie = ''
/** Asks from inside, as the web proxy does. */
function api<T = State>(method: string, path: string, body?: unknown): T {
  const out = compose('exec', '-T', 'server', 'bash', '-c',
    `exec 3<>/dev/tcp/127.0.0.1/5080; b=$1; printf '%s /api/%s HTTP/1.1\\r\\nHost: localhost\\r\\nConnection: close\\r\\nCookie: %s\\r\\nContent-Type: application/json\\r\\nContent-Length: %s\\r\\n\\r\\n%s' "$2" "$3" "$4" "\${#b}" "$b" >&3; cat <&3`, '-', body ? JSON.stringify(body) : '', method, path, cookie)
  const [head = '', ...rest] = out.split('\r\n\r\n')
  const set = /^set-cookie: (fm_session=[^;]+)/im.exec(head)
  if (set) cookie = set[1]!
  const json = /[[{][\s\S]*[\]}]/.exec(rest.join('\r\n\r\n'))?.[0]
  if (!/^HTTP\/1.1 2/.test(head)) throw new Error(`${path}: ${head.split('\r\n')[0]} ${json ?? ''}`)
  return (json ? JSON.parse(json) : undefined) as T
}
async function until(what: string, ok: (s: State) => boolean, seconds = 120) {
  for (const end = Date.now() + seconds * 1000; ; await wait(1)) {
    try {
      const s = api('GET', 'setup/update')
      if (ok(s)) return check(true, what), s
    } catch {} // it restarts
    if (Date.now() > end) throw new Error(`Waited too long: ${what}`)
  }
}
const install = async (version: string) => {
  await wait(11) // the answer of the last look counts for ten seconds
  const s = api('POST', 'setup/update/check')
  check(s.latest === version && s.news.length === 1, `${version} is offered, with its news only`)
  api('POST', 'setup/update/install', { version })
}

try {
  const first = run('run', '--rm', '--entrypoint', 'cat', 'facemarq', '/app/version').trim()
  publish('1.0.90001', undefined, true)
  run('run', '-d', '--name', web, '--network', `${project}_default`, '--network-alias', 'updates', '-v', `${site}:/srv:ro`, 'caddy:2-alpine', 'caddy', 'file-server', '--root', '/srv', '--listen', ':80')
  writeFileSync(join(site, 'try.yaml'), 'services:\n  server:\n    environment:\n      FACEMARQ_TRY_SECONDS: "25"\n')
  run('compose', '--project-directory', folder, '-f', join(folder, 'compose.yaml'), '-f', join(site, 'try.yaml'), '-p', project, 'up', '-d', 'server')
  for (let n = 0; ; n++) {
    try {
      const s = api<{ needsSetup: boolean }>('GET', 'auth/state')
      if (!s.needsSetup) throw new Error('This FaceMarQ has accounts. Try this on a new one only.')
      break
    } catch (e) {
      if (n > 60 || /accounts/.test(String(e))) throw e
      await wait(1)
    }
  }
  api('POST', 'auth/setup', { displayName: 'Test', name: 'test', password: `Test-${createHash('sha256').update(site).digest('hex').slice(0, 20)}` })
  check(cookie, 'signed in')

  await install('1.0.90001')
  let s = await until('a damaged download changes nothing', (x) => !!x.error)
  check(s.version === first && /damaged/.test(s.error!), `still ${first}: ${s.error}`)

  publish('1.0.90002', "printf '#!/bin/sh\\nexit 3\\n' >FaceMarq.Server")
  await install('1.0.90002')
  s = await until('a version that ends gives way to the one before', (x) => x.failed === '1.0.90002')
  check(s.version === first, `back on ${first}`)

  // named like the program, as the real one would be
  publish('1.0.90003', 'printf \'#!/bin/bash\\nexec -a "$0" tail -f /dev/null\\n\' >FaceMarq.Server')
  await install('1.0.90003')
  s = await until('a version that hangs gives way to the one before', (x) => x.failed === '1.0.90003')
  check(s.version === first, `back on ${first}`)

  publish('1.0.90004')
  await install('1.0.90004')
  s = await until('a good version runs', (x) => x.version === '1.0.90004')
  check(!s.failed && !s.latest, 'nothing left to install')
  await wait(20)
  const files = compose('exec', '-T', 'server', 'sh', '-c', 'cd /data/app; echo *; cat current')
  check(files.trim() === '1.0.90004 current\n1.0.90004', `it was kept and the others cleared away: ${files.trim().replace('\n', ', ')}`)
  check(+compose('exec', '-T', 'db', 'sh', '-c', 'pg_restore -l /var/lib/postgresql/before-update.dump | grep -c "TABLE DATA"') > 20, 'the database was saved before')
  compose('restart', 'server')
  await until('it is still there after a restart', (x) => x.version === '1.0.90004')
  compose('exec', '-T', 'server', 'facemarq', 'default-setting', 'company.name', 'Test')
  check(/^1\.0\.90004/.test(compose('exec', '-T', 'server', 'sh', '-c', 'tr "\\0" " " </proc/$(pgrep -o -f "^/data/app/.*/FaceMarq.Server")/cmdline | cut -d/ -f4').trim()), 'the program runs from the data folder')
  // a version that starts well but turns out to be bad: back with the button, to the one of the image
  check(s.back === null || s.back === first, 'the image is what can be gone back to')
  await until('going back is offered', (x) => x.back === first)
  api('POST', 'setup/update/go-back', { version: first })
  s = await until('the button goes back to the image', (x) => x.version === first)
  check(s.back === null && s.left === '1.0.90004', 'nothing further back, and it is known what was left')
  await install('1.0.90004')
  await until('the same version can be installed again', (x) => x.version === '1.0.90004' && x.back === first)
  // and between two versions that were both brought in
  publish('1.0.90005')
  await install('1.0.90005')
  s = await until('the next version runs', (x) => x.version === '1.0.90005' && x.back === '1.0.90004')
  check(s.left === null, 'the note about going back is gone')
  api('POST', 'setup/update/go-back', { version: '1.0.90004' })
  s = await until('the button goes back one version, and the newer one is still offered', (x) => x.version === '1.0.90004' && x.latest === '1.0.90005')
  check(s.left === '1.0.90005', 'it is known what was left')
  compose('exec', '-T', 'server', 'facemarq', 'go-back')
  compose('restart', 'server')
  await until('going back by hand works', (x) => x.version === first)
  say('The update works')
} catch (e) {
  console.error(e)
  console.error(compose('logs', 'server', '--tail', '60'))
  process.exitCode = 1
} finally {
  try { run('rm', '-f', web) } catch {}
  try { rmSync(site, { recursive: true, force: true }) } catch {}
}
