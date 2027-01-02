import { useEffect, useRef, useState } from 'react'
import type { ConnectionInput, InstallInput, TerminalDetail, TerminalFamily, TerminalList } from '@/api/terminals'
import { call, fieldError, useApi, useSend } from '@/app/api'
import { useLive } from '@/app/live'
import { type Screen, screens } from '@/app/screens'
import { useSession } from '@/app/session'
import { Button, Icon, Note, Page, Panel, Skeleton, Spinner, NumberField, Steps, TextField, confirm, count } from '@/ui'
import { Copy, type Draft, LinkOff, PlaceFields, emptyDraft, useAddress } from './parts'
import { families, moment, people, plural } from './words'

const back = { to: '/devices', label: 'Devices' }

export default function Install() {
  const at = useAddress()
  const { can } = useSession()
  const list = useApi<TerminalList>('terminals')
  const [step, setStep] = useState(0)
  const [family, setFamily] = useState<TerminalFamily>((at.text('family') as TerminalFamily) || 'Fa')
  const [serial, setSerial] = useState(at.text('serial'))
  const [missing, setMissing] = useState<string>()
  const [draft, setDraft] = useState<Draft>(emptyDraft)
  const id = at.number('id')
  const install = useSend((input: InstallInput) => call<{ id: number }>('POST', 'terminals', input), {
    areas: ['terminals', 'choices'],
    after: (r) => at.set({ id: r.id, serial: null, family: null }),
  })
  // what is wrong with the serial number belongs to the first step
  useEffect(() => {
    if (install.error?.field === 'serial' || install.error?.field === 'family') setStep(0)
  }, [install.error])
  // the page where the Faces area pairs tablets, if this server has it
  const pairing: Screen | undefined = screens.find((s) => !s.path.includes(':') && !s.bare && s.path !== 'devices/install' && /pair|kiosk/.test(`${s.path} ${s.words ?? ''}`) && s.path !== 'devices')

  const next = async () => {
    const known = list.data?.terminals.find((t) => t.serial === serial.trim())
    if (!/^[A-Za-z0-9_-]{4,60}$/.test(serial.trim())) return setMissing('Enter the CPU ID (serial number) as shown on the device, without spaces.')
    if (known) return setMissing(known.state === 'Retired' ? `This device was retired as "${known.name}". Open it under Retired and bring it back.` : `This device is already installed as "${known.name}".`)
    const digits = serial.trim().length
    if (digits !== 16 && !(await confirm({ title: `This number has ${digits} digits, most have 16`, body: 'With a wrong number the device never connects. Compare it once more with the sticker.', action: 'It is right' }))) return
    setMissing(undefined)
    setStep(1)
  }

  if (id) return <Connect id={id} />
  return (
    <Page title="Install a device" lead="Takes about two minutes. Stand at the device or have its CPU ID at hand." back={back}>
      <Steps steps={['Which device', 'Where it hangs', 'Connect it']} at={step} />
      <LinkOff link={list.data?.link} />
      {step === 0 && (
        <Panel title="Which device is it?">
          <div className="stack">
            <div className="tm-kinds" role="radiogroup" aria-label="Kind of device">
              {(['Fa', 'Vf', 'Kiosk'] as const).map((f) => (
                <button key={f} type="button" role="radio" aria-checked={family === f} className="tm-kind" onClick={() => setFamily(f)}>
                  <Icon name={families[f].icon} size={26} />
                  <b>{families[f].label}</b>
                  <span>{families[f].hint}</span>
                </button>
              ))}
            </div>
            {family === 'Kiosk' ? (
              <Note action={pairing && can(...(pairing.needs ?? [])) && <Button kind="primary" size="sm" to={`/${pairing.path}`}>{pairing.title}</Button>}>
                A tablet, phone or PC needs no serial number and no ports. {pairing ? 'Open FaceMarQ on it and pair it with a code.' : 'The pages for pairing are not part of this installation.'} Once paired it appears in the list of devices.
              </Note>
            ) : (
              <form onSubmit={(e) => (e.preventDefault(), void next())} className="stack" noValidate>
                <TextField label="CPU ID (serial number)" value={serial} onChange={(v) => (setSerial(v), setMissing(undefined))} placeholder="Digits as shown on the device" hint="On a sticker on the back, and in the device's menu under its information. Not sure about the kind? Pick one; FaceMarQ corrects it at the first contact." error={missing ?? fieldError(install.error, 'serial')} autoFocus autoComplete="off" />
                <div className="row end">
                  <Button kind="primary" submit iconEnd="arrow-right">
                    Continue
                  </Button>
                </div>
              </form>
            )}
          </div>
        </Panel>
      )}
      {step === 1 && (
        <Panel title="Where does it hang?" sub={<span className="num">{serial.trim()}</span>}>
          <form
            className="stack"
            noValidate
            onSubmit={(e) => {
              e.preventDefault()
              install.mutate({ ...draft, serial: serial.trim(), family })
            }}
          >
            <PlaceFields value={draft} onChange={setDraft} error={install.error} />
            <div className="row between">
              <Button kind="quiet" icon="arrow-left" onClick={() => setStep(0)}>
                Back
              </Button>
              <Button kind="primary" submit busy={install.isPending}>
                Install
              </Button>
            </div>
          </form>
        </Panel>
      )}
    </Page>
  )
}

/** The settings to type on the device, and the wait for its first contact. */
function Connect({ id }: { id: number }) {
  const list = useApi<TerminalList>('terminals')
  const one = useApi<TerminalDetail>(`terminals/${id}`, {}, { every: 3000 })
  const link = list.data?.link
  const d = one.data
  const began = useRef(Date.now())
  const [, tick] = useState(0)
  useLive('terminal', () => void one.refetch())
  useEffect(() => {
    const t = window.setInterval(() => tick((n) => n + 1), 10_000)
    return () => window.clearInterval(t)
  }, [])
  const here = !!d?.linkedAt
  const slow = !here && Date.now() - began.current > 60_000
  const [first, ...others] = link?.addresses ?? []
  return (
    <Page title={d ? `Connect ${d.terminal.name}` : 'Connect the device'} lead="These settings belong on the device. It calls this server by itself; nothing has to be opened towards the device." back={back}>
      <Steps steps={['Which device', 'Where it hangs', 'Connect it']} at={here ? 3 : 2} />
      <LinkOff link={link} />
      {one.error && !d && <Note tone="absent">{one.error.message}</Note>}
      <div className="split">
        <Panel title="On the device" sub="Open its menu and find the network page and the server page. The names differ a little between models.">
          {!link ? (
            <Skeleton h={220} />
          ) : (
            <dl className="tm-settings">
              <dt>Server IP</dt>
              <dd>
                {first ? <Copy text={first.address} label="the server address" /> : <span className="muted">Not found. Ask whoever runs the server for its address in your network.</span>}
                {others.length > 0 && (
                  <small className="muted">
                    This server has more than one network. If the first does not work, use the one in the same network as the device:{' '}
                    {others.map((a, i) => (
                      <span key={a.address} className="num">
                        {i > 0 && ', '}
                        {a.address} ({a.name})
                      </span>
                    ))}
                    .
                  </small>
                )}
              </dd>
              {d && <OnDevice key={`${d.terminal.serial} ${d.port} ${d.udpPort}`} d={d} />}
              <dt>Communication password</dt>
              <dd>{link.hasPassword ? 'The one set on this server' : 'Leave empty'}</dd>
              <dt>Send punches</dt>
              <dd>At once, or "real time" on some models</dd>
              <dt>Date and time</dt>
              <dd>
                Set them right; FaceMarQ compares and can correct them later
              </dd>
            </dl>
          )}
        </Panel>
        <Panel>
          <div className="tm-wait" data-here={here || undefined} aria-live="polite">
            {here ? <Icon name="check-circle" size={52} fill /> : <Spinner size={44} />}
            <h2>{here ? 'Connected' : 'Waiting for the first contact'}</h2>
            {d && here && (
              <>
                <p>
                  {d.terminal.name} called in at {moment(d.linkedAt)}.{' '}
                  {d.memory.readAt ? (
                    <>
                      It holds {d.memory.faces == null ? 'an unknown number of faces' : `${count(d.memory.faces)} ${d.memory.faces === 1 ? 'face' : 'faces'}`}. {d.terminal.openJobs > 0 ? `${plural(d.terminal.openJobs, 'job is', 'jobs are')} on the way.` : `${people(d.terminal.people)} can be found on it.`}
                    </>
                  ) : (
                    'FaceMarQ is now asking which people it already knows, then sends the rest by itself.'
                  )}
                </p>
                <div className="row wrap" style={{ justifyContent: 'center' }}>
                  <Button to="/devices/install">
                    Install another
                  </Button>
                  <Button kind="primary" to={`/devices/${id}`}>
                    Open device
                  </Button>
                </div>
              </>
            )}
            {!here && (
              <>
                <p>
                  This page notices it by itself, usually within a minute after saving the settings. You can also leave; the device is already in the list.
                </p>
                {slow && (
                  <ul className="tm-help">
                    <li>Is the CPU ID the one in the device's menu? If not, correct it on this page. If the device calls in with another one, it shows up on the page Devices as new.</li>
                    <li>Are the device and this server in the same network?</li>
                    <li>Does the server listen on the ports that are set on the device, and does its firewall let them in? Whoever runs the server knows.</li>
                    <li>Restart the device. Some models read new settings only then.</li>
                  </ul>
                )}
                <Button to={`/devices/${id}`}>Continue without waiting</Button>
              </>
            )}
          </div>
        </Panel>
      </div>
    </Page>
  )
}

/** What is set on this one device. The CPU ID can be corrected until the device has called in. */
function OnDevice({ d }: { d: TerminalDetail }) {
  const { can } = useSession()
  const { id, serial } = d.terminal
  const link = useApi<TerminalList>('terminals').data?.link
  const [cpu, setCpu] = useState(serial)
  const [port, setPort] = useState<number | null>(d.port)
  const [udpPort, setUdpPort] = useState<number | null>(d.udpPort)
  const save = useSend(() => call('PUT', `terminals/${id}/connection`, { serial: cpu.trim(), port, udpPort } satisfies ConnectionInput), { areas: ['terminals'], done: 'Saved' })
  const may = can('terminals.manage') && d.terminal.own
  const dirty = cpu.trim() !== serial || port !== d.port || udpPort !== d.udpPort
  const other = link && (port !== link.port || udpPort !== link.udpPort)
  const send = () => dirty && save.mutate()
  const onKeyDown = (e: React.KeyboardEvent) => e.key === 'Enter' && send()
  return (
    <>
      <dt>CPU ID</dt>
      <dd className="tm-set">{may && !d.linkedAt ? <TextField aria-label="CPU ID" value={cpu} onChange={setCpu} onKeyDown={onKeyDown} maxLength={60} autoComplete="off" error={fieldError(save.error, 'serial')} /> : <Copy text={serial} label="the CPU ID" />}</dd>
      <dt>Command port</dt>
      <dd className="tm-set">{may ? <NumberField aria-label="Command port" value={port} onChange={setPort} onKeyDown={onKeyDown} maxLength={5} autoComplete="off" error={fieldError(save.error, 'port')} /> : <Copy text={String(d.port)} label="the port" />}</dd>
      <dt>Heartbeat port</dt>
      <dd className="tm-set">{may ? <NumberField aria-label="Heartbeat port" value={udpPort} onChange={setUdpPort} onKeyDown={onKeyDown} maxLength={5} autoComplete="off" error={fieldError(save.error, 'udpPort')} /> : <Copy text={String(d.udpPort)} label="the heartbeat port" />}</dd>
      {may && (
        <>
          <dt />
          <dd className="tm-set">
            <Button kind={dirty ? 'primary' : 'secondary'} disabled={!dirty} busy={save.isPending} onClick={send}>
              Save
            </Button>
            <small className="muted">{other ? `FaceMarQ itself listens on ${link.port}. Other ports have to be opened on the server once; saving them here does not do that.` : 'Write here what is set on the device.'}</small>
          </dd>
        </>
      )}
    </>
  )
}
