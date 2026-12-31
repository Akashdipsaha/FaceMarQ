/**
 * Draws the FaceMarQ mark: a Q made of a face in profile, a ring that closes around it, and a tail.
 * Every gap has the same width. Writes the SVGs, the app icons and web/src/ui/Logo.tsx.
 *   node tools/logo.mjs
 */
import { writeFileSync } from 'node:fs'
import { chromium } from 'playwright-core'

const C = 24 // centre
const R = 21 // outer radius
const W = 5.2 // width of ring and tail
const GAP = 2.4
const r = R - W

// forehead, nose, lips, chin and throat
const face =
  'M21 3.21C25.6 6.2 28.3 10.2 28.5 14.3C28.6 16.2 27.9 17.1 28.3 18.7C28.8 20.5 30.8 22.3 32 24C32.7 25 32.2 25.7 31.1 26C30.4 26.2 30.3 26.6 30.6 27.2C31 28 30.9 28.5 30.2 28.9C30.8 29.4 30.7 30.2 30.1 30.7C29.5 31.2 29.6 31.7 29.8 32.500C30.4 34.9 28.9 36.300 26.4 36.200C23.600 36.100 22.300 36.900 22.100 39C21.950 40.800 22.200 42.900 22.700 44.960'
const at = (radius, deg) => `${+(C + radius * Math.cos((deg * Math.PI) / 180)).toFixed(2)} ${+(C + radius * Math.sin((deg * Math.PI) / 180)).toFixed(2)}`
/** Part of the ring. Outer and inner edge may end at different angles, so that the cuts run parallel to their neighbour. */
const ring = (outer, inner) => `M${at(R, outer[0])}A${R} ${R} 0 0 1 ${at(R, outer[1])}L${at(r, inner[1])}A${r} ${r} 0 0 0 ${at(r, inner[0])}Z`
const beside = (radius) => (Math.asin((W / 2 + GAP) / radius) * 180) / Math.PI

const HEAD = `${face}A21 21 0 0 1 21 3.21Z`.replace(/(\.\d*?)0+(?=\D|$)/g, '$1').replace(/\.(?=\D|$)/g, '')
const RING = ring([-76, 45 - beside(R)], [-65.5, 45 - beside(r)]) + ring([45 + beside(R), 87], [45 + beside(r), 87.6])
const TAIL = 'M35.4 35.4 43 43'

const colours = {
  light: { blue: ['#1767d8', '#062f7a'], green: ['#3fdcaa', '#009e70'] },
  dark: { blue: ['#7ab6ff', '#3474e4'], green: ['#5ff0c0', '#12b886'] },
}
const inner = ({ blue, green }) => `<defs><linearGradient id="b" x1="8" y1="6" x2="28" y2="44" gradientUnits="userSpaceOnUse"><stop stop-color="${blue[0]}"/><stop offset="1" stop-color="${blue[1]}"/></linearGradient><linearGradient id="g" x1="28" y1="4" x2="42" y2="44" gradientUnits="userSpaceOnUse"><stop stop-color="${green[0]}"/><stop offset="1" stop-color="${green[1]}"/></linearGradient></defs><path fill="url(#b)" d="${HEAD}"/><path fill="url(#g)" d="${RING}"/><path d="${TAIL}" stroke="url(#g)" stroke-width="${W}" stroke-linecap="round"/>`
const svg = (c, box = '0 0 48 48', before = '') => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="${box}" role="img" aria-label="FaceMarQ">${before}${inner(c)}</svg>\n`

writeFileSync('design/logo.svg', svg(colours.light))
writeFileSync('design/logo-dark.svg', svg(colours.dark))
writeFileSync('web/public/icon.svg', svg(colours.light, '-5 -5 58 58', '<rect x="-5" y="-5" width="58" height="58" rx="13" fill="#fff"/>'))
writeFileSync(
  'web/src/ui/Logo.tsx',
  `// Drawn by tools/logo.mjs. Change it there.
import { useId } from 'react'

const HEAD = '${HEAD}'
const RING = '${RING}'

/** The FaceMarQ mark. Follows the theme; \`tone="white"\` is for coloured grounds. */
export function Mark({ size = 30, tone = 'color' }: { size?: number; tone?: 'color' | 'white' }) {
  const id = useId()
  const white = tone === 'white'
  const blue = white ? '#fff' : \`url(#\${id}b)\`
  const green = white ? '#7ff0cb' : \`url(#\${id}g)\`
  return (
    <svg viewBox="2 2 44 44" width={size} height={size} aria-hidden style={{ flex: 'none', display: 'block' }}>
      {!white && (
        <defs>
          <linearGradient id={\`\${id}b\`} x1="8" y1="6" x2="28" y2="44" gradientUnits="userSpaceOnUse">
            <stop style={{ stopColor: 'var(--logo-blue-1)' }} />
            <stop offset="1" style={{ stopColor: 'var(--logo-blue-2)' }} />
          </linearGradient>
          <linearGradient id={\`\${id}g\`} x1="28" y1="4" x2="42" y2="44" gradientUnits="userSpaceOnUse">
            <stop style={{ stopColor: 'var(--logo-green-1)' }} />
            <stop offset="1" style={{ stopColor: 'var(--logo-green-2)' }} />
          </linearGradient>
        </defs>
      )}
      <path fill={blue} d={HEAD} />
      <path fill={green} d={RING} />
      <path d="${TAIL}" stroke={green} strokeWidth="${W}" strokeLinecap="round" />
    </svg>
  )
}

export function Logo({ size = 30 }: { size?: number }) {
  return (
    <>
      <Mark size={size} />
      <span className="word">
        Face<b>MarQ</b>
      </span>
    </>
  )
}
`,
)

const browser = await chromium.launch({ channel: 'chrome' })
for (const [name, size, share, radius] of [
  ['icon-192', 192, 0.8, 22],
  ['icon-512', 512, 0.8, 22],
  ['icon-maskable', 512, 0.6, 0],
]) {
  const page = await browser.newPage({ viewport: { width: size, height: size } })
  await page.setContent(`<body style="margin:0"><div style="width:${size}px;height:${size}px;background:#fff;border-radius:${radius}%;display:grid;place-items:center"><div style="width:${share * 100}%;display:grid">${svg(colours.light)}</div></div></body>`)
  await page.screenshot({ path: `web/public/${name}.png`, omitBackground: true })
}
await browser.close()
