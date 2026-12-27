import { useState } from 'react'
import { useSearchParams } from 'react-router'
import type { ListInput, ListRow } from '@/api/setup'
import { call, fieldError, useApi, useSend } from '@/app/api'
import { Button, Dialog, Empty, Page, Panel, Pill, Search, Switch, Table, Tabs, TextField, count } from '@/ui'

type ListKind = 'Department' | 'Designation' | 'Grade' | 'Batch' | 'Category'
const kinds: { value: ListKind; label: string; one: string }[] = [
  { value: 'Department', label: 'Departments', one: 'department' },
  { value: 'Designation', label: 'Designations', one: 'designation' },
  { value: 'Grade', label: 'Grades', one: 'grade' },
  { value: 'Batch', label: 'Batches', one: 'batch' },
  { value: 'Category', label: 'Categories', one: 'category' },
]

export default function Lists() {
  const [params, setParams] = useSearchParams()
  const kind = kinds.find((k) => k.value === params.get('list')) ?? kinds[0]!
  const [q, setQ] = useState('')
  const [open, setOpen] = useState<ListRow | 'new' | null>(null)
  const { data, isLoading, isPlaceholderData } = useApi<ListRow[]>(`setup/lists/${kind.value}`)
  const rows = data?.filter((r) => `${r.name} ${r.code}`.toLowerCase().includes(q.trim().toLowerCase()))

  return (
    <Page
      title="Lists"
      lead="What people are sorted by in filters and reports."
      actions={
        <Button kind="primary" icon="plus" onClick={() => setOpen('new')}>
          Add {kind.one}
        </Button>
      }
    >
      <Tabs label="List" value={kind.value} onChange={(v) => setParams({ list: v }, { replace: true })} tabs={kinds} />
      <Panel flush title={kind.label} sub={data && `${count(data.length)} in the list`} actions={<Search size="sm" value={q} onChange={setQ} placeholder={`Find a ${kind.one}`} />}>
        <Table
          rows={rows}
          loading={isLoading}
          stale={isPlaceholderData}
          rowKey={(r) => r.id}
          onRow={setOpen}
          height="calc(100dvh - 300px)"
          columns={[
            { key: 'name', head: 'Name', cell: (r) => <b>{r.name}</b>, sortBy: (r) => r.name, phone: 'title' },
            { key: 'code', head: 'Code', cell: (r) => r.code, sortBy: (r) => r.code, width: 180 },
            { key: 'people', head: 'People', cell: (r) => <span className="num">{count(r.people)}</span>, sortBy: (r) => r.people, align: 'right', width: 120 },
            { key: 'state', head: 'State', cell: (r) => (r.archived ? <Pill>Archived</Pill> : <Pill tone="ok">In use</Pill>), width: 140, phone: 'end' },
          ]}
          empty={
            <Empty icon="list-bullets" title={q ? 'Nothing matches' : `No ${kind.label.toLowerCase()} yet`}>
              {q ? 'Try a shorter word.' : `Add the first ${kind.one} to use it for people and reports.`}
            </Empty>
          }
        />
      </Panel>
      {open && <Edit key={open === 'new' ? 'new' : open.id} kind={kind} row={open === 'new' ? null : open} onClose={() => setOpen(null)} />}
    </Page>
  )
}

function Edit({ kind, row, onClose }: { kind: (typeof kinds)[number]; row: ListRow | null; onClose: () => void }) {
  const [form, setForm] = useState<ListInput>({ code: row?.code ?? '', name: row?.name ?? '', archived: row?.archived ?? false })
  const save = useSend(() => call(row ? 'PUT' : 'POST', `setup/lists/${kind.value}${row ? `/${row.id}` : ''}`, form), { areas: ['setup', 'choices'], done: `${form.name} saved`, after: onClose })
  return (
    <Dialog
      open
      title={row ? `Change ${kind.one}` : `Add ${kind.one}`}
      onClose={onClose}
      onSubmit={() => save.mutate()}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button kind="primary" submit busy={save.isPending}>
            Save
          </Button>
        </>
      }
    >
      <div className="stack">
        <TextField label="Name" value={form.name ?? ''} onChange={(name) => setForm({ ...form, name })} error={fieldError(save.error, 'name')} autoFocus />
        <TextField label="Code" hint="Short, for reports and imports" value={form.code ?? ''} onChange={(code) => setForm({ ...form, code })} error={fieldError(save.error, 'code')} />
        {row && <Switch label="Archived" hint={row.people ? `${count(row.people)} people keep it, but it can no longer be chosen` : 'It can no longer be chosen'} checked={form.archived} onChange={(archived) => setForm({ ...form, archived })} />}
      </div>
    </Dialog>
  )
}
