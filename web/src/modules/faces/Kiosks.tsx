import { useEffect, useState } from 'react'
import type { KioskInput, KioskPhase, KioskRow, PairingCode, TerminalMode } from '@/api/faces'
import { call, fieldError, refresh, useApi, useChoices, useSend } from '@/app/api'
import { useLive } from '@/app/live'
import { Button, Combobox, confirm, count, Dialog, Empty, Field, Icon, type IconName, IconButton, Menu, Note, Page, Panel, Pill, Segmented, Skeleton, TextField, type Tone } from '@/ui'
import { moment, plural, Retry, unitTree } from './parts'
import './faces.css'

const phases: Record<KioskPhase, { label: string; tone: Tone; icon: IconName }> = {
  Unpaired: { label: 'Waits for a device', tone: 'late', icon: 'link-break' },
  Online: { label: 'Online', tone: 'ok', icon: 'check-circle' },
  Offline: { label: 'Offline', tone: 'absent', icon: 'wifi-slash' },
}
const modes: Record<TerminalMode, string> = { Automatic: 'In and out', In: 'Only in', Out: 'Only out' }
type Draft = KioskInput & { id: number | null }

export default function Kiosks() {
  const list = useApi<KioskRow[]>('faces/kiosks', {}, { every: 30_000 })
  const choices = useChoices()
  useLive('terminal', () => void refresh('faces'))
  const [draft, setDraft] = useState<Draft | null>(null)
  const [start, setStart] = useState('')
  const [pair, setPair] = useState<PairingCode | null>(null)
  const rows = list.data
  const areas = ['faces', 'terminals', 'choices']

  const open = (d: Draft) => (save.reset(), setDraft(d), setStart(JSON.stringify(d)))
  const save = useSend(({ id, ...d }: Draft) => call<PairingCode | undefined>(id ? 'PUT' : 'POST', `faces/kiosks${id ? `/${id}` : ''}`, d), {
    areas,
    after: (code) => {
      setDraft(null)
      if (code) setPair(code)
    },
  })
  const code = useSend((id: number) => call<PairingCode>('POST', `faces/kiosks/${id}/code`), { after: setPair })
  const retire = useSend((id: number) => call('POST', `faces/kiosks/${id}/retire`), { areas, done: 'Retired. The device can no longer punch.' })
  const add = () => open({ id: null, name: '', unitId: choices?.units.length === 1 ? choices.units[0]!.id : null, mode: 'Automatic' })
  const button = (
    <Button kind="primary" icon="plus" onClick={add}>
      Add a kiosk
    </Button>
  )
  return (
    <Page title="Kiosks" lead="Any tablet, phone or PC with a camera can become a terminal that recognises faces." actions={button}>
      {list.error && !rows && <Retry error={list.error} again={() => void list.refetch()} />}
      {!rows && !list.error && <Skeleton h={250} r={18} />}
      {rows?.length === 0 && (
        <Panel>
          <Empty icon="device-tablet" title="No kiosk yet" action={button}>
            Give it a name and a unit, then type the code you get on the device. Nothing has to be installed.
          </Empty>
        </Panel>
      )}
      <div className="fc-kiosks">
        {rows?.map((k) => (
          <article key={k.id} className="fc-kiosk">
            <header>
              <span className="fc-kiosk-icon">
                <Icon name="device-tablet" size={26} />
              </span>
              <span className="fc-two grow">
                <b>{k.name}</b>
                <small>
                  {k.unit}, {modes[k.mode].toLowerCase()}
                </small>
              </span>
              <Menu
                trigger={<IconButton icon="dots-three" label={`More for ${k.name}`} />}
                items={[
                  { label: 'Change', icon: 'pencil-simple', onSelect: () => open({ id: k.id, name: k.name, unitId: k.unitId, mode: k.mode }) },
                  { label: k.phase === 'Unpaired' ? 'Pairing code' : 'Pair another device', icon: 'link', onSelect: () => code.mutate(k.id) },
                  { separator: true },
                  {
                    label: 'Retire',
                    icon: 'archive',
                    danger: true,
                    onSelect: async () => {
                      if (await confirm({ title: `Retire ${k.name}?`, body: `The device stops at once. Its past punches stay.${k.health?.queued ? ` ${plural(k.health.queued, 'punch', 'punches')} on it were not sent yet and would be lost.` : ''}`, action: 'Retire kiosk', danger: true })) retire.mutate(k.id)
                    },
                  },
                ]}
              />
            </header>
            <div className="row between">
              <Pill tone={phases[k.phase].tone} icon={phases[k.phase].icon}>
                {phases[k.phase].label}
              </Pill>
              <span className="muted sm">{k.phase === 'Unpaired' ? ' ' : k.phase === 'Online' ? (k.device ?? ' ') : `Last seen ${moment(k.lastSeen)}`}</span>
            </div>
            {k.phase === 'Unpaired' ? (
              <div className="fc-kiosk-pair">
                <p className="muted">Open this address on the device and type a pairing code.</p>
                <Button kind="tint" icon="link" busy={code.isPending && code.variables === k.id} onClick={() => code.mutate(k.id)}>
                  Show a pairing code
                </Button>
              </div>
            ) : (
              <dl className="fc-facts">
                <div>
                  <dt>Can punch by face</dt>
                  <dd className="num">
                    {count(k.withFace)} <small>of {count(k.people)}</small>
                  </dd>
                </div>
                <div>
                  <dt>Last punch</dt>
                  <dd>{k.lastPunchAt ? k.lastPunchAt.slice(11, 16) : '–'} <small>{k.lastPunchAt && moment(`${k.lastPunchAt.slice(0, 19)}`).split(',')[0]}</small></dd>
                </div>
                <div>
                  <dt>Waiting to be sent</dt>
                  <dd className="num">{k.health ? (k.health.queued ? count(k.health.queued) : 'None') : 'Not known'}</dd>
                </div>
                <div>
                  <dt>Service code</dt>
                  <dd className="num fc-code">{k.serviceCode}</dd>
                </div>
              </dl>
            )}
            <footer className="sm">
              {k.health && Math.abs(k.health.clockOffset) > 120 ? (
                <span className="fc-warn">
                  <Icon name="clock-countdown" size={17} /> The clock of the device is {plural(Math.round(Math.abs(k.health.clockOffset) / 60), 'minute')} {k.health.clockOffset > 0 ? 'ahead' : 'behind'}. Punches are corrected.
                </span>
              ) : k.health && !k.health.camera && k.phase === 'Online' ? (
                <span className="fc-warn">
                  <Icon name="camera-slash" size={17} /> The camera does not work. People can only type their number.
                </span>
              ) : k.alsoUnits.length ? (
                <span className="muted">Also for {k.alsoUnits.join(', ')}</span>
              ) : (
                <span className="muted">{k.phase === 'Unpaired' ? 'The code is valid for 15 minutes.' : 'Hold the company name on the device to open its service page.'}</span>
              )}
            </footer>
          </article>
        ))}
      </div>

      <Dialog
        open={!!draft}
        onClose={() => setDraft(null)}
        title={draft?.id ? 'Change the kiosk' : 'Add a kiosk'}
        dirty={!!draft && JSON.stringify(draft) !== start}
        onSubmit={() => draft && save.mutate(draft)}
        footer={
          <>
            <Button onClick={() => setDraft(null)}>Cancel</Button>
            <Button kind="primary" submit busy={save.isPending}>
              {draft?.id ? 'Save' : 'Add and show the code'}
            </Button>
          </>
        }
      >
        {draft && (
          <div className="stack">
            <TextField label="Name" value={draft.name ?? ''} onChange={(name) => setDraft({ ...draft, name })} placeholder="Main gate" error={fieldError(save.error, 'name')} maxLength={120} autoFocus />
            <Combobox label="Unit" options={unitTree(choices?.units)} value={draft.unitId} onChange={(unitId) => setDraft({ ...draft, unitId })} placeholder="Whose people punch here" error={fieldError(save.error, 'unitId')} hint="Units that share faces with this one can punch here as well." />
            <Field label="What a punch means" hint={draft.mode === 'Automatic' ? 'The first punch of a day is in, the next one out, and so on.' : 'The screen says so. The calculation still goes by the order of the punches.'}>
              {() => <Segmented label="What a punch means" value={draft.mode} onChange={(mode) => setDraft({ ...draft, mode })} options={(['Automatic', 'In', 'Out'] as const).map((m) => ({ value: m, label: modes[m] }))} />}
            </Field>
          </div>
        )}
      </Dialog>
      {pair && <PairDialog code={pair} name={rows?.find((k) => k.id === pair.id)?.name} paired={rows?.find((k) => k.id === pair.id)} onAgain={() => code.mutate(pair.id)} onClose={() => setPair(null)} />}
    </Page>
  )
}

function PairDialog({ code, name, paired, onAgain, onClose }: { code: PairingCode; name?: string; paired?: KioskRow; onAgain: () => void; onClose: () => void }) {
  const [left, setLeft] = useState(() => Date.parse(code.until) - Date.now())
  // which device was paired when the code was made; a change of the service code means that another one took it
  const [before, setBefore] = useState<{ code: string; service: string | null | undefined } | null>(null)
  useEffect(() => {
    const t = setInterval(() => setLeft(Date.parse(code.until) - Date.now()), 1000)
    setLeft(Date.parse(code.until) - Date.now())
    return () => clearInterval(t)
  }, [code])
  useEffect(() => {
    if (paired && before?.code !== code.code) setBefore({ code: code.code, service: paired.serviceCode })
  }, [paired, code, before])
  const done = !!paired && before?.code === code.code && paired.serviceCode !== before.service && paired.serviceCode != null
  // on the server itself people use an address that leads nowhere on another device
  const here = location.hostname === 'localhost' || location.hostname === '127.0.0.1'
  const address = `${(here && code.address) || location.origin}/kiosk`
  const minutes = Math.max(0, Math.floor(left / 60_000))
  const seconds = Math.max(0, Math.floor(left / 1000) % 60)
  return (
    <Dialog open onClose={onClose} width={560} title={done ? `${name ?? 'The kiosk'} is ready` : 'Pair a device'} sub={name} footer={<Button kind={done ? 'primary' : 'secondary'} onClick={onClose}>{done ? 'Done' : 'Close'}</Button>}>
      <div className="fc-pair">
        {done ? (
          <div className="fc-saved" role="status">
            <span className="fc-saved-mark">
              <Icon name="check" size={44} />
            </span>
            <h3>The device is paired</h3>
            <p className="muted">It loads the faces of its unit now. You can put it up at the gate.</p>
          </div>
        ) : (
          <ol>
            <li>
              <span>On the tablet, phone or PC, open</span>
              <b className="fc-address">{address}</b>
            </li>
            <li>
              <span>Type this code there</span>
              {left > 0 ? (
                <b className="fc-paircode num" aria-label={code.code.split('').join(' ')}>
                  <span>{code.code.slice(0, 4)}</span>
                  <span>{code.code.slice(4)}</span>
                </b>
              ) : (
                <Button icon="arrow-clockwise" onClick={onAgain}>
                  Make a new code
                </Button>
              )}
              <small className="muted num">{left > 0 ? `Works once, for another ${minutes}:${String(seconds).padStart(2, '0')}` : 'The code has run out.'}</small>
            </li>
          </ol>
        )}
        {!done && here && !code.address && <Note tone="late">This address works on this computer only. Other devices can be paired once FaceMarq is installed for the network.</Note>}
        {!done && !here && location.protocol !== 'https:' && <Note tone="late">Browsers allow the camera only on secure addresses. Set up https first, as the installation guide shows.</Note>}
      </div>
    </Dialog>
  )
}
