import { useState } from 'react'
import { Link } from 'react-router'
import type { PayrollCheck, PayrollExportRow, PayrollLayout, PayrollMonth, PayrollSetup, ReportPage } from '@/api/reports'
import { call, refresh, useApi, useSend } from '@/app/api'
import { addMonths, monthOf, showMonth, today } from '@/lib/dates'
import { Button, Checkbox, Combobox, Empty, Icon, IconButton, Menu, MonthStepper, Note, Page, Panel, Pill, Segmented, SelectField, Skeleton, Stat, Table, confirm, count } from '@/ui'
import { LayoutEditor } from './Layout.tsx'
import { hours, isNumber, text, useAddress, useDownload, useUnits } from './lib.ts'

const at = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false, timeZone: 'Asia/Kolkata' })

export default function Payroll() {
  const a = useAddress()
  const units = useUnits()
  // a month is paid after it is over
  const usual = addMonths(monthOf(today()), -1)
  const month = a.get('month') ?? usual
  const unit = a.ids('unit')
  const setup = useApi<PayrollSetup>('reports/payroll/setup')
  const pay = useApi<PayrollMonth>('reports/payroll/month', { month, unit })
  const history = useApi<PayrollExportRow[]>('reports/payroll/history')
  const layouts = setup.data?.layouts ?? []
  const layout = layouts.find((l) => l.id === a.get('layout')) ?? layouts[0]
  const preview = useApi<ReportPage>(layout ? 'reports/payroll/preview' : null, { month, unit, layout: layout?.id })
  const [format, setFormat] = useState('xlsx')
  const [editor, setEditor] = useState<PayrollLayout | null>(null)
  // agreeing belongs to one month and one choice of units
  const [seen, setSeen] = useState('')
  const about = `${month}|${unit.join()}`
  const file = useDownload()
  const remove = useSend((l: PayrollLayout) => call('DELETE', `reports/payroll/layouts/${l.id}`), { areas: ['reports'], done: 'Layout deleted' })
  const d = pay.data
  const stop = d?.checks.find((c) => c.state === 'Stop')
  const open = d?.checks.filter((c) => c.state === 'Warning') ?? []
  const agreed = seen === about
  const ready = !!d && !!layout && !stop && d.people > 0 && !pay.isPlaceholderData && (!open.length || agreed)
  const run = async () => {
    if (await file.get('/api/reports/payroll/export', { month, units: unit, layout: layout!.id, format, accept: agreed })) void refresh('reports')
  }

  return (
    <Page
      title="Payroll export"
      lead="Check the month, then hand it over as one file."
      back={{ to: '/reports', label: 'Reports' }}
      actions={
        <>
          {units.length !== 1 && (
            <div style={{ width: 220 }}>
              <Combobox multiple aria-label="Units" allLabel="All units" noun="units" options={units} value={unit} onChange={(v) => a.set({ unit: v })} />
            </div>
          )}
          <MonthStepper value={month} onChange={(m) => a.set({ month: m === usual ? null : m })} />
        </>
      }
    >
      {(pay.error || setup.error) && !(d && setup.data) ? (
        <Note tone="absent" action={<Button size="sm" onClick={() => void refresh('reports')}>Try again</Button>}>
          {(pay.error ?? setup.error)!.message}
        </Note>
      ) : (
        <>
          <Panel>
            <div className="rp-figures">
              <Stat label="People" value={d?.people} />
              <Stat label="Paid days" value={d?.paidDays} />
              <Stat label="Unpaid days" value={d?.unpaidDays} />
              <Stat label="Hours" value={d?.workMinutes} format={hours} />
              <Stat label="Overtime" value={d?.overtimeMinutes} format={hours} />
            </div>
          </Panel>
          {d?.changedSince && d.last && (
            <Note tone="late">
              {showMonth(month)} has changed since it was exported on {at.format(new Date(d.last.at))} by {d.last.by}. Payroll should get the new file.
            </Note>
          )}
          <div className="rp-pay">
            <Panel title="1. Check" sub={!d ? ' ' : stop ? 'There is nothing to export yet' : open.length ? `${open.length === 1 ? '1 thing needs' : `${open.length} things need`} a look` : 'Everything is in order'}>
              {d ? (
                <ul className="rp-checklist">
                  {d.checks.map((c) => (
                    <Check key={c.key} c={c} />
                  ))}
                </ul>
              ) : (
                <Skeleton h={340} />
              )}
            </Panel>
            <Panel
              title="2. Export"
              sub="The layout decides what stands in the file"
            >
              {setup.data && layout ? (
                <div className="stack">
                  <div className="rp-layout">
                    <SelectField label="Layout" value={layout.id} onChange={(id) => a.set({ layout: id === layouts[0]!.id ? null : id })} options={layouts.map((l) => ({ value: l.id, label: l.name }))} />
                    <Button icon="pencil-simple" onClick={() => setEditor(layout)}>
                      Change
                    </Button>
                    <Menu
                      trigger={<IconButton icon="dots-three" label="More for layouts" />}
                      items={[
                        { label: 'Copy to a new layout', icon: 'copy', onSelect: () => setEditor({ ...layout, id: '', name: `${layout.name}, copy` }) },
                        { label: 'Delete layout', icon: 'trash', danger: true, disabled: layouts.length < 2, onSelect: () => void confirm({ title: `Delete the layout ${layout.name}?`, body: 'Files that were already exported stay as they are. Everybody uses the same list of layouts.', action: 'Delete layout', danger: true }).then((ok) => {
                          if (!ok) return
                          a.set({ layout: layouts.find((l) => l !== layout)!.id })
                          remove.mutate(layout)
                        }) },
                      ]}
                    />
                  </div>
                  <Segmented label="File" value={format} onChange={setFormat} options={[{ value: 'xlsx', label: 'Excel', icon: 'file-xls' }, { value: 'csv', label: 'CSV', icon: 'file-csv' }]} />
                  <div className="rp-agree">
                    {open.length > 0 && !stop && (
                      <Checkbox checked={agreed} onChange={(on) => setSeen(on ? about : '')}>
                        I have seen the open checks and want to export anyway
                      </Checkbox>
                    )}
                    {stop && <span className="muted sm">{stop.text}</span>}
                    {d && !stop && d.people === 0 && <span className="muted sm">Nobody has a day in this month for these units.</span>}
                  </div>
                  <div className="row wrap" style={{ gap: 12 }}>
                    <Button kind="primary" size="lg" icon="download-simple" busy={file.busy} disabled={!ready} onClick={() => void run()}>
                      Export {showMonth(month)}
                    </Button>
                    {d?.last && <span className="sm muted">Last exported {at.format(new Date(d.last.at))} by {d.last.by}</span>}
                  </div>
                </div>
              ) : (
                <Skeleton h={220} />
              )}
            </Panel>
          </div>
          <Panel title="First lines of the file" sub={layout ? `${layout.name}, ${layout.columns.length} ${layout.columns.length === 1 ? 'field' : 'fields'}` : ' '} flush>
            <Preview page={preview.data} error={preview.error?.message} stale={preview.isPlaceholderData} />
          </Panel>
          <Panel title="Exported before" flush>
            <Table
              rows={history.data}
              loading={!history.data && !history.error}
              rowKey={(r) => r.id}
              caption="Payroll exports"
              empty={<Empty icon="file-xls" title={history.error?.message ?? 'Nothing exported yet'}>Every export is kept here with its figures.</Empty>}
              columns={[
                { key: 'month', head: 'Month', phone: 'title', sortBy: (r) => r.month, cell: (r) => <b>{showMonth(r.month)}</b> },
                { key: 'at', head: 'Exported', sortBy: (r) => r.at, cell: (r) => <span className="num nowrap">{at.format(new Date(r.at))}</span> },
                { key: 'by', head: 'By', sortBy: (r) => r.by, cell: (r) => r.by },
                { key: 'units', head: 'Units', cell: (r) => <span className="truncate rp-units" title={r.units}>{r.units}</span> },
                { key: 'layout', head: 'Layout', cell: (r) => `${r.layout}, ${r.format}` },
                { key: 'people', head: 'People', align: 'right', cell: (r) => <span className="num">{count(r.people)}</span> },
                { key: 'paid', head: 'Paid days', align: 'right', cell: (r) => <span className="num">{count(r.paidDays)}</span> },
                { key: 'state', head: 'Checks', cell: (r) => (r.withWarnings ? <Pill tone="late">Some open</Pill> : <Pill tone="ok">All done</Pill>) },
              ]}
            />
          </Panel>
        </>
      )}
      {editor && setup.data && (
        <LayoutEditor
          key={editor.id || 'new'}
          start={editor}
          setup={setup.data}
          onClose={(saved) => {
            setEditor(null)
            if (saved) a.set({ layout: saved })
          }}
        />
      )}
    </Page>
  )
}

function Check({ c }: { c: PayrollCheck }) {
  return (
    <li data-tone={c.state === 'Ok' ? 'ok' : c.state === 'Stop' ? 'absent' : 'late'}>
      <Icon name={c.state === 'Ok' ? 'check-circle' : c.state === 'Stop' ? 'x-circle' : 'warning'} size={20} fill />
      <span className="rp-two">
        <b>{c.title}</b>
        {c.text && <small>{c.text}</small>}
      </span>
      {c.link && (
        <Link className="link sm nowrap" to={c.link}>
          Open
        </Link>
      )}
    </li>
  )
}

function Preview({ page, error, stale }: { page: ReportPage | undefined; error?: string; stale: boolean }) {
  if (error) return <Empty icon="warning-circle" title="No preview">{error}</Empty>
  if (!page) return <div style={{ padding: 16 }}><Skeleton h={220} /></div>
  if (!page.rows.length) return <Empty icon="file-text" title="No lines">There is nothing for these units in this month.</Empty>
  return (
    <div className="rp-preview" data-stale={stale || undefined} tabIndex={0} role="region" aria-label="First lines of the file">
      <table>
        <thead>
          <tr>
            {page.columns.map((c) => (
              <th key={c.key} data-end={isNumber(c.type) || undefined}>
                {c.head}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {page.rows.map((r, i) => (
            <tr key={i}>
              {r.cells.map((v, n) => (
                <td key={n} className="num" data-end={isNumber(page.columns[n]!.type) || undefined}>
                  {text(v, page.columns[n]!.type, r.date)}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
