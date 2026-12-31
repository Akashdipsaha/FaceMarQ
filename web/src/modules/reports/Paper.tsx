import { type ReactNode, useEffect } from 'react'
import { createPortal } from 'react-dom'
import type { ReportColumn, ReportPage } from '@/api/reports'
import { count } from '@/ui'
import { isNumber, text } from './lib.ts'

/** Puts a sheet beside the app and prints only that. "Save as PDF" in the print window makes a file of it. */
function Paper({ wide, foot, onDone, children }: { wide: boolean; foot: string; onDone: () => void; children: ReactNode }) {
  useEffect(() => {
    document.body.classList.add('rp-printing')
    const t = setTimeout(() => {
      window.print()
      onDone()
    }, 60)
    return () => {
      clearTimeout(t)
      document.body.classList.remove('rp-printing')
    }
  }, [])
  return createPortal(
    <div className="rp-paper">
      {/* the browser counts the pages itself */}
      <style>{`@page { size: A4 ${wide ? 'landscape' : 'portrait'}; margin: 10mm 9mm 13mm; @bottom-left { content: ${JSON.stringify(foot)}; font: 8pt sans-serif; } @bottom-right { content: "Page " counter(page) " of " counter(pages); font: 8pt sans-serif; } }`}</style>
      {children}
    </div>,
    document.body,
  )
}

export function ReportPaper({ company, title, period, page, split, madeBy, onDone }: { company: string; title: string; period: string; page: ReportPage; /** Every group begins on a new page. */ split: boolean; madeBy: string; onDone: () => void }) {
  const cols = page.columns
  // a whole month on one sheet needs narrower columns than the screen
  const dense = cols.some((c) => /^d\d{8}$/.test(c.key))
  const widths = cols.map((c) => (!dense ? c.width : c.key === 'name' ? 150 : c.type === 'Text' ? 76 : c.type === 'Symbol' || c.type === 'Lines' ? 36 : c.type === 'Hours' ? 64 : 48))
  const sum = widths.reduce((a, w) => a + w, 0)
  const wide = sum > 760
  // columns shrink together with the letters, so that everything fits on the width of the paper
  const size = Math.max(5.2, Math.min(9, (9 * (wide ? 1070 : 740)) / sum))
  const blocks = page.groups.length ? page.groups.map((g) => ({ g, rows: page.rows.slice(g.first, g.first + g.count) })) : [{ g: null, rows: page.rows }]
  const head = (
    <>
      <header>
        <div>
          <strong>{company}</strong>
          <h1>{title}</h1>
        </div>
        <div>
          <b>{period}</b>
          <span>{page.filters.join(' · ')}</span>
        </div>
      </header>
    </>
  )
  const table = (body: ReactNode, key?: number) => (
    <table key={key} data-dense={dense || undefined} style={{ fontSize: `${size}pt` }}>
      <colgroup>
        {cols.map((c, i) => (
          <col key={c.key} style={{ width: `${(widths[i]! / sum) * 100}%` }} />
        ))}
      </colgroup>
      <thead>
        <tr>
          {cols.map((c) => (
            <th key={c.key} data-end={isNumber(c.type) || undefined} data-mid={mid(c)}>
              {/^d\d{8}$/.test(c.key) ? c.head.replace(' ', '\n') : c.head}
            </th>
          ))}
        </tr>
      </thead>
      {body}
    </table>
  )
  const lines = (b: (typeof blocks)[number], k: number) => (
    <tbody key={k}>
      {b.g && <Sums cols={cols} title={`${b.g.title} (${count(b.g.count)})`} values={b.g.totals} />}
      {b.rows.map((r, i) => (
        <tr key={i}>
          {cols.map((c, n) => (
            <td key={c.key} data-end={isNumber(c.type) || undefined} data-mid={mid(c)}>
              {dense && c.type === 'Lines' ? text(r.cells[n], c.type).replaceAll('–', '\n') : text(r.cells[n], c.type, r.date)}
            </td>
          ))}
        </tr>
      ))}
    </tbody>
  )
  const total = page.totals && (
    <tbody>
      <Sums cols={cols} title="Total" values={page.totals} />
    </tbody>
  )
  return (
    <Paper wide={wide} foot={[company, title, period].filter(Boolean).join(', ')} onDone={onDone}>
      {split && page.groups.length > 1
        ? blocks.map((b, k) => (
            <section key={k} className="rp-paper-part">
              {head}
              {table(lines(b, k))}
              {k === blocks.length - 1 && <Foot page={page} madeBy={madeBy} />}
            </section>
          ))
        : (
            <section>
              {head}
              {table(
                <>
                  {blocks.map(lines)}
                  {total}
                </>,
              )}
              <Foot page={page} madeBy={madeBy} />
            </section>
          )}
    </Paper>
  )
}

const mid = (c: ReportColumn) => (c.type === 'Symbol' || c.type === 'Lines' || c.type === 'YesNo' || undefined)

function Sums({ cols, title, values }: { cols: ReportColumn[]; title: string; values: unknown[] }) {
  const free = values.findIndex((x, i) => i > 0 && x != null)
  const over = Math.max(1, free < 0 ? cols.length : free)
  return (
    <tr className="rp-paper-sum">
      <th colSpan={over}>{title}</th>
      {cols.slice(over).map((c, i) => (
        <td key={c.key} data-end={isNumber(c.type) || undefined} data-mid={mid(c)}>
          {text(values[over + i], c.type === 'Minutes' ? 'Number' : c.type)}
        </td>
      ))}
    </tr>
  )
}

const Foot = ({ page, madeBy }: { page: ReportPage; madeBy: string }) => (
  <footer>
    {page.legend.length > 0 && <p>{page.legend.map((l) => `${l.symbol} ${l.name.toLowerCase()}`).join(', ')}</p>}
    {page.warning && <p>{page.warning}</p>}
    <div className="rp-sign">
      <span>Prepared by {madeBy}</span>
      <span>Checked by</span>
      <span>Approved by</span>
    </div>
  </footer>
)
