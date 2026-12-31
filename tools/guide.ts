/**
 * Makes one self-contained page out of the guide: docs/guide.md becomes web/public/guide.html.
 *   npm run guide
 * Pictures are embedded, so the file can be copied, sent and printed on its own. It holds no scripts.
 * Colours come from web/src/styles/tokens.css. A missing picture or a link to a part that is not there stops the run.
 */
import { existsSync, readFileSync, writeFileSync } from 'node:fs'
import { dirname, extname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { Marked, type Tokens } from 'marked'

const root = join(dirname(fileURLToPath(import.meta.url)), '..')
const docs = join(root, 'docs')
const out = join(root, 'web/public/guide.html')
const read = (path: string) => readFileSync(join(root, path), 'utf8').replaceAll('\r\n', '\n')

const problems: string[] = []
const plain = (html: string) => html.replace(/<[^>]+>/g, '')
const quote = (text: string) => text.replaceAll('&', '&amp;').replaceAll('"', '&quot;').replaceAll('<', '&lt;')

// the same names GitHub gives to headings, so links work there and here
const used = new Map<string, number>()
function slug(text: string) {
  const base = text.toLowerCase().trim().replace(/[^\p{L}\p{N}\s_-]/gu, '').replace(/\s/g, '-')
  const n = used.get(base) ?? 0
  used.set(base, n + 1)
  return n ? `${base}-${n}` : base
}

type Head = { depth: number; id: string; html: string }
const heads: Head[] = []
const links: string[] = []

/** Width and height from the header of a PNG, so the page does not move while pictures appear. */
const sizeOf = (png: Buffer) => ({ width: png.readUInt32BE(16), height: png.readUInt32BE(20) })

function picture(href: string, alt: string) {
  const file = join(docs, href)
  if (extname(file) !== '.png' || !existsSync(file)) return problems.push(`There is no picture ${href}`), ''
  if (!alt) problems.push(`The picture ${href} has no description`)
  const bytes = readFileSync(file)
  const { width, height } = sizeOf(bytes)
  if (width > 1200) problems.push(`${href} is ${width} px wide. At most 1200 are allowed.`)
  return `<img src="data:image/png;base64,${bytes.toString('base64')}" alt="${quote(alt)}" width="${width}" height="${height}">`
}

const marked = new Marked({ gfm: true })
marked.use({
  renderer: {
    heading({ tokens, depth }: Tokens.Heading) {
      const html = this.parser.parseInline(tokens)
      const id = slug(plain(html).replaceAll('&#39;', "'").replaceAll('&quot;', '"').replaceAll('&amp;', '&'))
      heads.push({ depth, id, html })
      return `<h${depth} id="${id}">${html}</h${depth}>\n`
    },
    link({ href, tokens }: Tokens.Link) {
      const text = this.parser.parseInline(tokens)
      if (href.startsWith('#')) return links.push(href.slice(1)), `<a href="${quote(href)}">${text}</a>`
      if (!/^https?:/.test(href)) return problems.push(`${href} would not work in a single page. Link to a part of the guide instead.`), text
      return `<a href="${quote(href)}" rel="noreferrer">${text}</a>`
    },
    image: ({ href, text }: Tokens.Image) => picture(href, text),
    // a box one can tick, on the screen and on paper
    checkbox: () => '<input type="checkbox" aria-label="Done"> ',
    table(token: Tokens.Table) {
      const cell = (tag: 'th' | 'td', c: Tokens.TableCell) => `<${tag}>${this.parser.parseInline(c.tokens)}</${tag}>`
      const head = token.header.map((c) => cell('th', c)).join('')
      const rows = token.rows.map((r) => `<tr>${r.map((c) => cell('td', c)).join('')}</tr>`).join('\n')
      return `<div class="wide" role="region" tabindex="0" aria-label="Table"><table><thead><tr>${head}</tr></thead><tbody>\n${rows}\n</tbody></table></div>\n`
    },
  },
})

const text = readFileSync(join(docs, 'guide.md'), 'utf8').replaceAll('\r\n', '\n')
let body = await marked.parse(text)
// a picture alone in its paragraph becomes a figure with its description below
body = body.replace(/<p>(<img [^>]*alt="([^"]*)"[^>]*>)<\/p>/g, '<figure>$1<figcaption>$2</figcaption></figure>')

for (const id of links) if (!heads.some((h) => h.id === id)) problems.push(`There is no part #${id}`)
if (problems.length) {
  console.error(`docs/guide.md:\n  ${[...new Set(problems)].join('\n  ')}`)
  process.exit(1)
}

// light and dark exactly as the product has them
const css = read('web/src/styles/tokens.css')
const block = (start: string) => {
  const at = css.indexOf(start)
  if (at < 0) throw new Error(`tokens.css has no ${start}`)
  const from = css.indexOf('{', at) + 1
  return css.slice(from, css.indexOf('}', from)).trim()
}
const light = block(':root {')
const dark = block(":root[data-theme='dark'] {")

const title = plain(heads.find((h) => h.depth === 1)?.html ?? 'FaceMarQ guide')
const toc = heads.filter((h) => h.depth === 2).map((h) => `<li><a href="#${h.id}">${h.html}</a></li>`).join('\n')
const mark = read('design/logo.svg').replace(/<\?xml[^>]*\?>/, '').replace('<svg', '<svg class="mark" aria-hidden="true"').trim()

const page = `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="color-scheme" content="light dark">
<title>${title}</title>
<style>
:root { ${light} }
@media (prefers-color-scheme: dark) { :root { ${dark} } }
* { box-sizing: border-box; }
html { scroll-behavior: smooth; scroll-padding-top: 20px; -webkit-text-size-adjust: 100%; }
body { margin: 0; background: var(--page); color: var(--ink); font: 400 16.5px/1.62 var(--font); overflow-wrap: break-word; }
.sheet { display: grid; grid-template-columns: 290px minmax(0, 1fr); max-width: 1240px; margin: 0 auto; }
nav { position: sticky; top: 0; align-self: start; max-height: 100vh; overflow: auto; padding: 30px 18px 30px 24px; font-size: 14.5px; line-height: 1.4; }
.brand { display: flex; align-items: center; gap: 10px; margin-bottom: 18px; font-size: 20px; font-weight: 600; }
.mark { width: 34px; height: 34px; flex: none; }
nav ol { list-style: none; margin: 0; padding: 0; }
nav a { display: block; padding: 6px 10px; border-radius: var(--r-1); color: var(--ink-2); text-decoration: none; }
nav a:hover { background: var(--hover); color: var(--ink); }
main { min-width: 0; margin: 24px 24px 60px 0; padding: 40px 56px 56px; background: var(--surface); border: 1px solid var(--line); border-radius: var(--r-3); box-shadow: var(--shadow-pane); }
main > * { max-width: 780px; }
h1, h2, h3, h4 { line-height: 1.25; font-weight: 640; text-wrap: balance; }
h1 { margin: 0 0 14px; font-size: 34px; }
h2 { margin: 64px 0 14px; padding-top: 26px; border-top: 1px solid var(--line-strong); font-size: 26px; }
h3 { margin: 38px 0 10px; font-size: 20px; }
h4 { margin: 26px 0 8px; font-size: 17px; }
p, ul, ol { margin: 0 0 14px; }
ul, ol { padding-left: 28px; }
li { margin: 7px 0; }
li > p { margin: 0 0 8px; }
ol > li::marker { color: var(--brand-ink); font-weight: 640; }
strong { font-weight: 640; }
a { color: var(--brand-ink); text-underline-offset: 3px; }
a:focus-visible, .wide:focus-visible, input:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
code { padding: 2px 6px; border: 1px solid var(--line); border-radius: 5px; background: var(--sunken); font: 0.9em var(--font-mono); overflow-wrap: anywhere; }
pre { margin: 0 0 16px; padding: 14px 16px; border: 1px solid var(--line); border-radius: var(--r-2); background: var(--sunken); white-space: pre-wrap; }
pre code { padding: 0; border: 0; background: none; }
blockquote { margin: 0 0 16px; padding: 12px 16px; border-left: 4px solid var(--late); border-radius: var(--r-1); background: var(--late-wash); }
blockquote > :last-child { margin-bottom: 0; }
figure { margin: 10px 0 24px; }
img { display: block; max-width: 100%; height: auto; border: 1px solid var(--line-strong); border-radius: var(--r-2); }
figcaption { margin-top: 7px; color: var(--ink-3); font-size: 14px; line-height: 1.45; }
.wide { margin: 0 0 20px; border: 1px solid var(--line-strong); border-radius: var(--r-2); overflow-x: auto; }
main > .wide { max-width: 100%; }
table { width: 100%; border-collapse: collapse; font-size: 15px; line-height: 1.5; }
th, td { padding: 9px 13px; text-align: left; vertical-align: top; }
th { background: var(--sunken); color: var(--ink-2); font-weight: 640; }
tr + tr td, thead + tbody td { border-top: 1px solid var(--line); }
li:has(> input), li:has(> p > input) { list-style: none; margin-left: -26px; padding-left: 28px; text-indent: -28px; }
li:has(> input) > :not(input, strong, em, a, code), li > p:has(> input) ~ * { text-indent: 0; }
input[type='checkbox'] { width: 17px; height: 17px; margin: 0 11px 0 0; vertical-align: -3px; accent-color: var(--brand); }
hr { margin: 32px 0; border: 0; border-top: 1px solid var(--line); }
@media (max-width: 900px) {
  .sheet { display: block; }
  nav { position: static; max-height: none; padding: 20px 18px 6px; }
  main { margin: 10px 0 0; padding: 24px 18px 40px; border-width: 1px 0 0; border-radius: 0; }
  h1 { font-size: 28px; }
  h2 { margin-top: 46px; font-size: 23px; }
  ul, ol { padding-left: 24px; }
}
@media (prefers-reduced-motion: reduce) { html { scroll-behavior: auto; } }
@media print {
  @page { margin: 16mm 15mm; }
  :root { ${light} }
  body { background: #fff; font-size: 10.5pt; line-height: 1.5; }
  .sheet { display: block; max-width: none; }
  nav { position: static; max-height: none; padding: 0 0 8mm; font-size: 10pt; }
  nav ol { columns: 2; }
  nav a { padding: 1mm 0; }
  main { margin: 0; padding: 0; border: 0; box-shadow: none; background: #fff; }
  main > * { max-width: none; }
  h2 { break-before: page; margin-top: 0; padding-top: 0; border: 0; }
  h2, h3, h4 { break-after: avoid; }
  figure, tr, blockquote, pre, li { break-inside: avoid; }
  img { max-height: 105mm; width: auto; }
  .wide { overflow: visible; }
  a { color: inherit; text-decoration: none; }
  input[type='checkbox'] { appearance: none; width: 4mm; height: 4mm; border: 0.35mm solid #000; border-radius: 0.6mm; }
}
</style>
</head>
<body>
<div class="sheet">
<nav aria-label="Contents">
<div class="brand">${mark}<span>FaceMarQ</span></div>
<ol>
${toc}
</ol>
</nav>
<main>
${body}<p style="margin-top:3rem;font-size:.75rem;opacity:.45">by Akashdip Saha</p></main>
</div>
</body>
</html>
`
if (/<script/i.test(page)) throw new Error('The guide may not hold scripts')
writeFileSync(out, page)
console.log(`Guide: web/public/guide.html, ${heads.filter((h) => h.depth === 2).length} parts, ${(page.length / 1048576).toFixed(1)} MB`)
