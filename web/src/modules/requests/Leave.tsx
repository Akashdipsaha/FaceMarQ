import { useState } from 'react'
import { useSession } from '@/app/session'
import { Button, Page, Tabs } from '@/ui'
import { Apply } from './Apply'
import { Away } from './Away'
import { Balances } from './Balances'
import { useAddress } from './parts'
import { RequestDrawer } from './RequestDrawer'

/** Who is away, and what everybody has left. */
export default function Leave() {
  const a = useAddress()
  const me = useSession()
  const [applying, setApplying] = useState(false)
  const tab = a.get('tab') === 'balances' ? 'balances' : 'away'
  const id = Number(a.get('id')) || null
  return (
    <Page
      title="Leave"
      lead={tab === 'away' ? 'Everybody on leave or on duty elsewhere. Press a bar to see the request.' : 'What everybody has left. Press a person for every entry behind the figure.'}
      actions={
        me.can('requests.decide') && (
          <Button kind="primary" icon="plus" onClick={() => setApplying(true)}>
            Leave for somebody
          </Button>
        )
      }
    >
      <Tabs
        label="Leave"
        value={tab}
        onChange={(v) => a.set({ tab: v === 'away' ? null : v })}
        tabs={[
          { value: 'away', label: 'Who is away', icon: 'calendar-blank' },
          { value: 'balances', label: 'Balances', icon: 'scales' },
        ]}
      />
      {tab === 'away' ? <Away onOpen={(id) => a.set({ id })} /> : <Balances />}
      {id && <RequestDrawer key={id} id={id} onClose={() => a.set({ id: null })} />}
      {applying && <Apply onClose={() => setApplying(false)} />}
    </Page>
  )
}
