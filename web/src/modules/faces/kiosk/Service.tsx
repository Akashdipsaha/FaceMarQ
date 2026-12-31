import { useEffect, useState } from 'react'
import { ApiError } from '@/app/api'
import { Button, confirm, DefList, Dialog, Note, SelectField, Segmented, Switch, TextField, toast } from '@/ui'
import type { CameraChoice, CameraState } from '../engine/camera.ts'
import { moment, plural } from '../parts.tsx'
import { fillScreen, type Prefs, tone } from './device.ts'
import { link, type LinkView } from './link.ts'
import { type Language, languages } from './words.ts'

const LOCK = 'fm-kiosk-tries'
/** Checked on the device, because the service page is needed most when there is no network. */
async function right(code: string, salt: string, hash: string) {
  const text = new TextEncoder()
  const key = await crypto.subtle.importKey('raw', text.encode(code), 'PBKDF2', false, ['deriveBits'])
  const bits = await crypto.subtle.deriveBits({ name: 'PBKDF2', hash: 'SHA-256', salt: text.encode(salt), iterations: 10_000 }, key, 256)
  return btoa(String.fromCharCode(...new Uint8Array(bits))) === hash
}

type Props = { view: LinkView; prefs: Prefs; setPrefs: (p: Partial<Prefs>) => void; camera: CameraState; cameras: CameraChoice[]; frameTime: number | null; onClose: () => void }

export function Service(p: Props) {
  const [open, setOpen] = useState(false)
  const [code, setCode] = useState('')
  const [error, setError] = useState<string>()
  const { state } = p.view
  // nobody should leave this open at a gate
  useEffect(() => {
    let t = window.setTimeout(p.onClose, 120_000)
    const again = () => (clearTimeout(t), (t = window.setTimeout(p.onClose, 120_000)))
    window.addEventListener('pointerdown', again)
    window.addEventListener('keydown', again)
    return () => (clearTimeout(t), window.removeEventListener('pointerdown', again), window.removeEventListener('keydown', again))
  }, []) // eslint-disable-line react-hooks/exhaustive-deps

  const check = async () => {
    const tries = (JSON.parse(localStorage.getItem(LOCK) ?? '[]') as number[]).filter((t) => t > Date.now() - 300_000)
    if (tries.length >= 5) return setError('Too many attempts. Wait five minutes.')
    if (state && (await right(code.trim(), state.serviceSalt, state.serviceHash))) {
      localStorage.removeItem(LOCK)
      return setOpen(true)
    }
    localStorage.setItem(LOCK, JSON.stringify([...tries, Date.now()]))
    setCode('')
    setError('This is not the service code of this device.')
  }
  if (!open)
    return (
      <Dialog
        open
        onClose={p.onClose}
        title="Service page"
        width={440}
        dirty={false}
        onSubmit={() => void check()}
        footer={
          <>
            <Button onClick={p.onClose}>Close</Button>
            <Button kind="primary" submit>
              Open
            </Button>
          </>
        }
      >
        <TextField label="Service code" value={code} onChange={(v) => (setError(undefined), setCode(v))} error={error} hint="Six digits. They are shown in FaceMarQ under Device Manager, Kiosks." inputMode="numeric" autoComplete="off" maxLength={6} autoFocus />
      </Dialog>
    )
  return <Health {...p} />
}

function Health({ view, prefs, setPrefs, camera, cameras, frameTime, onClose }: Props) {
  const [busy, setBusy] = useState(false)
  const { state, people, online, queued, lastContact, clockOff } = view
  const send = async () => {
    setBusy(true)
    await link.beat()
    await link.flush()
    setBusy(false)
    if (!link.view.online) toast.error('The server still cannot be reached.')
    else if (link.view.queued) toast.info('Some punches are still waiting. They are tried again.')
    else toast.ok('Everything is sent.')
  }
  const leave = async () => {
    const body = queued ? `${plural(queued, 'punch', 'punches')} not sent yet would stay on this device until it is paired again.` : 'It then needs a new pairing code.'
    if (!(await confirm({ title: 'Unpair this device?', body, action: 'Unpair device', danger: true }))) return
    try {
      await link.leave()
    } catch (e) {
      toast.error(e instanceof ApiError ? e.message : 'That did not work. Try again.')
    }
  }
  return (
    <Dialog open onClose={onClose} title={state?.name ?? 'Service'} sub={state?.unit} width={620} footer={<Button kind="primary" onClick={onClose}>Close</Button>}>
      <div className="stack">
        {!online && <Note tone="late">The server cannot be reached. Punches are stored on this device, encrypted, and are sent when it is back.</Note>}
        <DefList
          rows={[
            ['Server', online ? 'Connected' : `Last contact ${moment(lastContact ? new Date(lastContact).toISOString() : null)}`],
            ['Waiting to be sent', queued ? plural(queued, 'punch', 'punches') : 'None'],
            ['People it knows', people ? `${plural(Object.keys(people.names).length, 'person', 'people')}, ${plural(people.ids.length, 'picture')}` : 'None yet'],
            ['Clock of the device', clockOff == null ? 'Not compared yet' : Math.abs(clockOff) < 3 ? 'Right' : `${plural(Math.abs(clockOff), 'second')} ${clockOff > 0 ? 'ahead' : 'behind'}. Punches use the server's time.`],
            ['Camera', camera === 'live' ? 'Works' : 'Does not work'],
            ['Time per picture', frameTime == null ? 'Not measured yet' : `${Math.round(frameTime)} ms`],
            ['Check for photos', state?.live ? 'On' : 'Off'],
          ]}
        />
        <div>
          <Segmented<Language> label="Language" value={prefs.language} onChange={(language) => setPrefs({ language })} options={languages.map((l) => ({ value: l.key, label: l.name }))} />
        </div>
        {cameras.length > 1 && <SelectField label="Camera" value={prefs.camera ?? cameras[0]!.id} onChange={(c) => setPrefs({ camera: c })} options={cameras.map((c) => ({ value: c.id, label: c.label }))} />}
        <Switch checked={prefs.sound} onChange={(sound) => (setPrefs({ sound }), sound && tone(true))} label="Sound" hint="A soft tone, and a voice if the device has one for the language." />
        <div className="row wrap">
          <Button icon="paper-plane-tilt" busy={busy} onClick={() => void send()}>
            Send now
          </Button>
          <Button icon="arrows-out" onClick={fillScreen}>
            Full screen
          </Button>
          <Button kind="danger-quiet" icon="link-break" disabled={!online} onClick={() => void leave()}>
            Unpair device
          </Button>
        </div>
      </div>
    </Dialog>
  )
}
