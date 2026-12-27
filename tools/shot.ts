/**
 * Screenshots for checking screens by eye.
 *   node tools/shot.ts <out-dir> <base-url> <path>[@name][#WxH][~dark][~full][~slow] ...
 * Write paths without the leading slash: Git Bash turns "/people" into a folder on disk.
 * Set FACEMARQ_USER to sign in to a demo database as admin, hr, northhr, tech or worker first.
 * Uses the Chrome that is installed on this PC, with a fresh, empty profile.
 */
import { mkdirSync } from 'node:fs'
import { chromium } from 'playwright-core'

const [out = '.', base = 'http://127.0.0.1:5173', ...jobs] = process.argv.slice(2)
mkdirSync(out, { recursive: true })
const browser = await chromium.launch({ channel: 'chrome', headless: true })
for (const job of jobs) {
  const [, path = '', name = 'page', size = '1440x900', flags = ''] = /^([^@#~]*)(?:@([^#~]+))?(?:#(\d+x\d+))?(~.*)?$/.exec(job) ?? []
  const [width, height] = size.split('x').map(Number) as [number, number]
  const dark = flags.includes('dark')
  const context = await browser.newContext({ viewport: { width, height }, colorScheme: dark ? 'dark' : 'light', deviceScaleFactor: 1, hasTouch: width < 700 })
  const cookie = process.env.FACEMARQ_COOKIE
  if (cookie) await context.addCookies([{ name: 'fm_session', value: cookie, url: base }])
  if (process.env.FACEMARQ_USER) {
    const r = await context.request.post(`${base}/api/auth/sign-in`, { data: { name: process.env.FACEMARQ_USER, password: 'bluewater-demo' } })
    if (!r.ok()) console.log(`sign-in failed: ${r.status()} ${await r.text()}`)
  }
  const page = await context.newPage()
  const problems: string[] = []
  page.on('console', (m) => (m.type() === 'error' || m.type() === 'warning') && problems.push(`${m.type()}: ${m.text()}`))
  page.on('pageerror', (e) => problems.push(`crash: ${e.message}`))
  await page.goto(`${base}/${path}`, { waitUntil: 'load', timeout: 60_000 })
  await page.waitForTimeout(flags.includes('slow') ? 3500 : 1300)
  await page.screenshot({ path: `${out}/${name}.png`, fullPage: flags.includes('full') })
  const wide = (await page.evaluate('document.documentElement.scrollWidth - document.documentElement.clientWidth')) as number
  console.log(`${name}: ${width}x${height}${dark ? ' dark' : ''}${wide > 0 ? `  SIDEWAYS SCROLL ${wide}px` : ''}${problems.length ? `\n  ${[...new Set(problems)].slice(0, 6).join('\n  ')}` : ''}`)
  await context.close()
}
await browser.close()
