import { useState } from 'react'
import type { PayrollField, PayrollLayout, PayrollRow, PayrollSetup } from '@/api/reports'
import { call, fieldError, useSend } from '@/app/api'
import { Button, Combobox, Drawer, IconButton, Note, NumberField, Segmented, SelectField, Switch, TextField, confirm } from '@/ui'

const ROWS: { value: PayrollRow; label: string }[] = [
  { value: 'Person', label: 'One line per person' },
  { value: 'Day', label: 'Per day' },
  { value: 'Punch', label: 'Per punch' },
]
const fieldsOf = (s: PayrollSetup, r: PayrollRow): PayrollField[] => (r === 'Person' ? s.personFields : r === 'Day' ? s.dayFields : s.punchFields)

/** What stands in the payroll file: columns and their order, headings, number formats and own codes. */
export function LayoutEditor({ start, setup, onClose }: { start: PayrollLayout; setup: PayrollSetup; onClose: (saved?: string) => void }) {
  const [d, setD] = useState(start)
  const set = (c: Partial<PayrollLayout>) => setD((x) => ({ ...x, ...c }))
  const fields = fieldsOf(setup, d.row)
  const known = new Map(fields.map((f) => [f.key, f]))
  const save = useSend(() => call<PayrollLayout>('POST', 'reports/payroll/layouts', d), { areas: ['reports'], done: 'Layout saved', after: (l) => onClose(l.id) })
  const error = (f: string) => fieldError(save.error, f)
  const move = (i: number, by: number) => {
    const next = [...d.columns]
    const [one] = next.splice(i, 1)
    next.splice(i + by, 0, one!)
    set({ columns: next })
  }
  const usesCodes = d.columns.some((c) => c.field === 'letters' || c.field === 'symbol')
  const pickRow = async (row: PayrollRow) => {
    if (row === d.row) return
    const kept = d.columns.filter((c) => fieldsOf(setup, row).some((f) => f.key === c.field))
    if (kept.length < d.columns.length && !(await confirm({ title: 'Change what a line stands for?', body: `${d.columns.length - kept.length} columns do not exist there and are taken out.`, action: 'Change' }))) return
    set({ row, columns: kept.length ? kept : [{ field: 'empNo', head: 'Emp No' }] })
  }
  return (
    <Drawer
      open
      width={620}
      onClose={() => onClose()}
      dirty={JSON.stringify(d) !== JSON.stringify(start)}
      title={start.id ? 'Change layout' : 'New layout'}
      sub="Everybody who exports payroll uses the same layouts."
      onSubmit={() => save.mutate()}
      footer={
        <>
          <Button onClick={() => onClose()}>Cancel</Button>
          <Button kind="primary" submit busy={save.isPending}>
            Save layout
          </Button>
        </>
      }
    >
      <div className="stack rp-form">
        <TextField label="Name" value={d.name} onChange={(name) => set({ name })} error={error('name')} />
        <Segmented label="A line stands for" value={d.row} onChange={(r) => void pickRow(r)} options={ROWS} />
        <section className="rp-columns">
          <h3>Columns, from left to right</h3>
          <ol>
            {d.columns.map((c, i) => (
              <li key={`${c.field}-${i}`}>
                <span className="rp-two">
                  <b>{known.get(c.field)?.head ?? 'No longer there'}</b>
                  <small>{known.get(c.field)?.help ?? known.get(c.field)?.group ?? 'Left out of the file'}</small>
                </span>
                <TextField size="sm" aria-label={`Heading of ${known.get(c.field)?.head ?? c.field}`} value={c.head} disabled={c.field === 'letters'} onChange={(head) => set({ columns: d.columns.map((x, n) => (n === i ? { ...x, head } : x)) })} />
                <IconButton size="sm" icon="arrow-up" label="Further left" disabled={i === 0} onClick={() => move(i, -1)} />
                <IconButton size="sm" icon="arrow-down" label="Further right" disabled={i === d.columns.length - 1} onClick={() => move(i, 1)} />
                <IconButton size="sm" icon="x" label="Take out" disabled={d.columns.length === 1} onClick={() => set({ columns: d.columns.filter((_, n) => n !== i) })} />
              </li>
            ))}
          </ol>
          {error('columns') && <Note tone="absent">{error('columns')}</Note>}
          <Combobox
            aria-label="Add a column"
            placeholder="Add a column"
            icon="plus"
            value={null}
            options={fields.filter((f) => f.key !== 'letters' || !d.columns.some((c) => c.field === 'letters')).map((f) => ({ value: f.key, label: f.head, hint: f.help ?? f.group }))}
            onChange={(k) => k && set({ columns: [...d.columns, { field: k, head: known.get(k)!.head }] })}
          />
        </section>
        <div className="fields">
          <SelectField label="Hours" value={d.decimals ? 'd' : 'h'} onChange={(v) => set({ decimals: v === 'd' })} options={[{ value: 'h', label: 'Hours and minutes, 8:30' }, { value: 'd', label: 'Decimal, 8.50' }]} />
          <NumberField label="Length of employee numbers" hint={d.digits ? `42 becomes ${'42'.padStart(d.digits, '0')}` : '0 leaves them as they are'} min={0} max={20} value={d.digits} error={error('digits')} onChange={(digits) => set({ digits: digits ?? 0 })} />
          <SelectField label="Dates in CSV" value={d.dateFormat} error={error('dateFormat')} onChange={(dateFormat) => set({ dateFormat })} options={[['yyyy-MM-dd', '2026-04-30'], ['dd/MM/yyyy', '30/04/2026'], ['dd-MM-yyyy', '30-04-2026'], ['dd.MM.yyyy', '30.04.2026'], ['ddMMyyyy', '30042026'], ['yyyyMMdd', '20260430']].map(([value, label]) => ({ value: value!, label: label! }))} />
          <SelectField label="Between values in CSV" value={d.separator} error={error('separator')} onChange={(separator) => set({ separator })} options={[{ value: 'comma', label: 'Comma' }, { value: 'semicolon', label: 'Semicolon' }, { value: 'tab', label: 'Tab' }]} />
        </div>
        <Switch checked={d.heads} onChange={(heads) => set({ heads })} label="First line holds the headings" />
        {usesCodes && (
          <section className="rp-columns">
            <h3>Your codes</h3>
            <p className="sm muted">Write what your payroll expects. Empty keeps our letter.</p>
            <div className="rp-codes">
              {setup.symbols.map((s) => (
                <TextField key={s.symbol} size="sm" label={s.name} placeholder={s.symbol} value={d.codes[s.symbol] ?? ''} onChange={(v) => set({ codes: { ...d.codes, [s.symbol]: v } })} />
              ))}
            </div>
            {error('codes') && <Note tone="absent">{error('codes')}</Note>}
          </section>
        )}
      </div>
    </Drawer>
  )
}
