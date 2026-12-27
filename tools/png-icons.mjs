// Draws the app icons from the traced logo. Run: node tools/png-icons.mjs
import { readFileSync } from 'node:fs'
import { chromium } from 'playwright-core'
const logo = readFileSync('design/logo.svg', 'utf8')
const browser = await chromium.launch({ channel: 'chrome' })
for (const [name, size, scale, radius] of [['icon-192', 192, 0.8, 22], ['icon-512', 512, 0.8, 22], ['icon-maskable', 512, 0.62, 0]]) {
  const page = await browser.newPage({ viewport: { width: size, height: size } })
  await page.setContent(`<body style="margin:0"><div style="width:${size}px;height:${size}px;background:#fff;border-radius:${radius}%;display:grid;place-items:center"><div style="width:${scale * 100}%;display:grid">${logo}</div></div></body>`)
  await page.screenshot({ path: `web/public/${name}.png`, omitBackground: true })
}
await browser.close()
