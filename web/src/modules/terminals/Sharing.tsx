import { type CSSProperties, useState } from 'react'
import type { SharingInput, SharingRow } from '@/api/terminals'
import { call, fieldError, useApi, useChoices, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { Button, Combobox, Dialog, Empty, Icon, IconButton, Page, Panel, Skeleton, Tag, TextField, confirm } from '@/ui'
import { Retry, useFresh } from './parts'
import { people, plural, unitTree } from './words'

type Draft = { id: number | null; name: string; units: number[]; hidden: number }

export default function Sharing() {
  const { can } = useSession()
  useFresh()
  const groups = useApi<SharingRow[]>('terminals/sharing')
  const choices = useChoices()
  const [draft, setDraft] = useState<Draft | null>(null)
  const [start, setStart] = useState('')
  const open = (d: Draft) => (save.reset(), setDraft(d), setStart(JSON.stringify(d)))
  const save = useSend((d: Draft) => call(d.id ? 'PUT' : 'POST', `terminals/sharing${d.id ? `/${d.id}` : ''}`, { name: d.name, units: d.units } satisfies SharingInput), { areas: ['terminals'], done: 'Saved. The terminals are brought up to date by themselves.', after: () => setDraft(null) })
  const remove = useSend((id: number) => call('DELETE', `terminals/sharing/${id}`), { areas: ['terminals'], done: 'Group removed.' })
  const manage = can('terminals.manage')
  const create = manage && (
    <Button kind="primary" icon="plus" onClick={() => open({ id: null, name: '', units: [], hidden: 0 })}>
      New group
    </Button>
  )
  return (
    <Page title="Sharing groups" lead="People of all units in a group can punch at each other's terminals. New faces travel between them by themselves." actions={create}>
      {groups.error && !groups.data && <Retry error={groups.error} again={() => void groups.refetch()} />}
      {!groups.data && !groups.error && <Skeleton h={130} r={14} />}
      {groups.data?.length === 0 && (
        <Panel>
          <Empty icon="tree-structure" title="No units share their terminals" action={create}>
            Without a group, a terminal knows the people of its own unit and of the units added on its settings. Make a group when people move between units during the day.
          </Empty>
        </Panel>
      )}
      <div className="grid" style={{ '--min': '340px' } as CSSProperties}>
        {groups.data?.map((g) => (
          <Panel
            key={g.id}
            title={g.name}
            sub={`${people(g.people)}, ${plural(g.terminals, 'terminal')}`}
            actions={
              manage && (
                <>
                  <IconButton icon="pencil-simple" label={`Change ${g.name}`} size="sm" onClick={() => open({ id: g.id, name: g.name, units: g.units.map((u) => u.id), hidden: g.hiddenUnits })} />
                  <IconButton
                    icon="trash"
                    label={`Remove ${g.name}`}
                    size="sm"
                    onClick={async () => {
                      if (await confirm({ title: `Remove the group ${g.name}?`, body: 'People stay on the terminals of their own unit. They are taken off the others; if that is many people, FaceMarQ asks first on each terminal.', action: 'Remove group', danger: true })) remove.mutate(g.id)
                    }}
                  />
                </>
              )
            }
          >
            <div className="row wrap" style={{ gap: 6 }}>
              {g.units.map((u) => (
                <Tag key={u.id}>{u.name}</Tag>
              ))}
              {g.hiddenUnits > 0 && <span className="muted sm">and {plural(g.hiddenUnits, 'unit')} you do not look after</span>}
            </div>
          </Panel>
        ))}
      </div>
      <Dialog
        open={!!draft}
        onClose={() => setDraft(null)}
        title={draft?.id ? 'Change the group' : 'New sharing group'}
        dirty={!!draft && JSON.stringify(draft) !== start}
        onSubmit={() => draft && save.mutate(draft)}
        footer={
          <>
            <Button onClick={() => setDraft(null)}>Cancel</Button>
            <Button kind="primary" submit busy={save.isPending}>
              Save
            </Button>
          </>
        }
      >
        {draft && (
          <div className="stack">
            <TextField label="Name" value={draft.name} onChange={(name) => setDraft({ ...draft, name })} placeholder="Both mills" error={fieldError(save.error, 'name')} maxLength={100} autoFocus />
            <Combobox label="Units" multiple noun="units" options={unitTree(choices?.units)} value={draft.units} onChange={(units) => setDraft({ ...draft, units })} placeholder="Choose at least two" error={fieldError(save.error, 'units')} hint={draft.hidden > 0 ? `${plural(draft.hidden, 'more unit')} you do not look after stay in the group.` : 'Units below a chosen unit are not included by themselves.'} />
            <div className="row sm muted" style={{ alignItems: 'flex-start' }}>
              <Icon name="info" size={18} style={{ flex: 'none' }} />
              Everyone in these units is then sent to every terminal of these units.
            </div>
          </div>
        )}
      </Dialog>
    </Page>
  )
}
