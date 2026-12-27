/**
 * Measures how calm the app is while somebody uses it: opens every page from the side menu, scrolls it, and reports
 * content that moved by itself (layout shifts) and frames that came late.
 *   FACEMARQ_USER=admin node tools/smooth.ts [base-url] [only-this-path-prefix]
 * Fails when a page moves by more than 0.02. Late frames are only shown, because they depend on the computer.
 */
import { chromium } from 'playwright-core'

const [base = 'http://127.0.0.1:5173', only = ''] = process.argv.slice(2)
const browser = await chromium.launch({ channel: 'chrome', headless: true })
const context = await browser.newContext({ viewport: { width: 1440, height: 900 } })
const r = await context.request.post(`${base}/api/auth/sign-in`, { data: { name: process.env.FACEMARQ_USER ?? 'admin', password: 'bluewater-demo' } })
if (!r.ok()) throw new Error(`sign-in failed: ${r.status()}`)
const page = await context.newPage()
await page.addInitScript(() => {
  const w = window as never as { moves: { value: number; what: string }[]; late: number }
  w.moves = []
  // While a page changes, the browser shows a still picture of the old one. Whatever moves behind it is never seen.
  const hidden: [number, number][] = []
  const start = document.startViewTransition.bind(document) as (f: () => unknown) => ViewTransition
  document.startViewTransition = ((f: () => unknown) => {
    const span: [number, number] = [performance.now(), Infinity]
    hidden.push(span)
    const t = start(f)
    const shown = () => (span[1] = performance.now())
    t.ready.then(shown, shown)
    return t
  }) as typeof document.startViewTransition
  w.late = 0
  const name = (n: Node | null) => (n instanceof Element ? `${n.tagName.toLowerCase()}.${String(n.getAttribute('class') ?? '').split(' ').join('.')}` : '?')
  type Shift = PerformanceEntry & { value: number; hadRecentInput: boolean; sources: { node: Node | null }[] }
  // clicks excuse shifts in the usual score. Here they count, because opening a page by click must not make it jump either
  new PerformanceObserver((l) => {
    for (const e of l.getEntries() as Shift[]) if (!hidden.some(([a, b]) => e.startTime >= a && e.startTime <= b)) w.moves.push({ value: e.value, what: e.sources.slice(0, 3).map((s) => name(s.node)).join(' ') })
  }).observe({ type: 'layout-shift', buffered: true })
  let last = performance.now()
  const tick = (t: number) => {
    if (t - last > 50) w.late++
    last = t
    requestAnimationFrame(tick)
  }
  requestAnimationFrame(tick)
})
await page.goto(base, { waitUntil: 'load' })
await page.waitForTimeout(4000)
const links = await page.$$eval('.rail a[href]', (a) => [...new Set(a.map((x) => x.getAttribute('href')!))].filter((h) => h !== '/'))
let failed = 0
type Seen = { moves: { value: number; what: string }[]; late: number }
for (const href of links.filter((h) => h.slice(1).startsWith(only))) {
  const reset = () => page.evaluate(() => Object.assign(window, { moves: [], late: 0 }))
  const read = () => page.evaluate(() => ({ moves: (window as never as Seen).moves, late: (window as never as Seen).late })) as Promise<Seen>
  await reset()
  await page.$eval(`.rail a[href="${href}"]`, (a) => (a as HTMLElement).click())
  await page.waitForTimeout(1600)
  const opened = await read()
  await reset()
  await page.mouse.move(800, 500)
  for (let i = 0; i < 12; i++) {
    await page.mouse.wheel(0, i < 8 ? 160 : -320)
    await page.waitForTimeout(40)
  }
  const scrolled = await read()
  const sum = (s: Seen) => s.moves.reduce((a, m) => a + m.value, 0)
  const bad = sum(opened) > 0.02 || sum(scrolled) > 0.02
  if (bad) failed++
  console.log(`${bad ? 'MOVES' : 'calm '} ${href.padEnd(28)} opening ${sum(opened).toFixed(3)}, scrolling ${sum(scrolled).toFixed(3)}, late frames ${opened.late}+${scrolled.late}${bad ? `\n        ${[...opened.moves, ...scrolled.moves].sort((a, b) => b.value - a.value).slice(0, 3).map((m) => `${m.value.toFixed(3)} ${m.what}`).join('\n        ')}` : ''}`)
}
await browser.close()
process.exitCode = failed ? 1 : 0
