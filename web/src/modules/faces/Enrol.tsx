import { useEffect, useRef, useState } from 'react'
import type { ConsentTexts, PersonFaces, SameFace, StoreFaces } from '@/api/faces'
import { call, file, useApi, useSend } from '@/app/api'
import { Avatar, Button, Checkbox, Dialog, FileDrop, Icon, IconButton, Note, Segmented, Skeleton, Spinner, Steps, Switch } from '@/ui'
import { useCamera } from './engine/camera.ts'
import { Engine, engineTrouble } from './engine/engine.ts'
import type { Studied } from './engine/talk.ts'
import type { Trouble } from './engine/quality.ts'
import { alike, toText } from './engine/vector.ts'
import { base64, Retry } from './parts'
import './faces.css'

type Pose = 'straight' | 'left' | 'right'
type Shot = { pose: Pose | null; vector: Float32Array; portrait: Blob; src: string; quality: number; name?: string }
const poses: { key: Pose; title: string; ask: string }[] = [
  { key: 'straight', title: 'Straight', ask: 'Look straight into the camera' },
  { key: 'left', title: 'Left', ask: 'Turn your head a little to your left' },
  { key: 'right', title: 'Right', ask: 'Turn your head a little to your right' },
]
export const troubles: Record<Trouble, string> = {
  far: 'Come closer',
  near: 'Go back a little',
  edge: 'Move into the middle',
  dark: 'More light on the face, please',
  bright: 'Too much light on the face',
  turned: 'Hold the head upright and look ahead',
  blurred: 'Hold still for a moment',
}
/** Pictures of one person must be at least this alike, a little stricter than the server. */
const SAME = 0.4

type Props = { id: number; onClose: () => void; /** Goes on with another person after saving. */ onNext?: () => void }

/** Permission first, then pictures, then a look at whether the face is known already. */
export function EnrolDialog({ id, onClose, onNext }: Props) {
  const person = useApi<PersonFaces>(`faces/people/${id}`, {}, { keep: false })
  const p = person.data
  const [shots, setShots] = useState<Shot[]>([])
  const [camera, setCamera] = useState(true)
  const [checking, setChecking] = useState(false)
  const [asPhoto, setAsPhoto] = useState(true)
  const [although, setAlthough] = useState(false)
  const [saved, setSaved] = useState(false)
  useEffect(() => {
    setShots([])
    setChecking(false)
    setSaved(false)
    setAlthough(false)
  }, [id])
  useEffect(() => () => shots.forEach((s) => URL.revokeObjectURL(s.src)), []) // eslint-disable-line react-hooks/exhaustive-deps

  const same = useSend((s: Shot[]) => call<SameFace[]>('POST', `faces/people/${id}/same`, { vectors: s.map((x) => toText(x.vector)) }))
  const save = useSend(
    async () => {
      const body: StoreFaces = { faces: await Promise.all(shots.map(async (s) => ({ vector: toText(s.vector), photo: await base64(s.portrait), quality: s.quality }))), fromCamera: camera, asPhoto, althoughSame: although }
      return call('POST', `faces/people/${id}`, body)
    },
    { areas: ['faces', 'people', 'terminals', 'today'], after: () => setSaved(true) },
  )
  const check = (s: Shot[]) => {
    setChecking(true)
    setAlthough(false)
    same.mutate(s)
  }
  const again = () => {
    shots.forEach((s) => URL.revokeObjectURL(s.src))
    setShots([])
    setChecking(false)
    same.reset()
    save.reset()
  }
  const step = !p?.consent.given ? 0 : checking ? 2 : 1
  const found = same.data ?? []

  const footer = saved ? (
    <>
      <Button onClick={onClose}>Close</Button>
      {onNext && (
        <Button kind="primary" iconEnd="arrow-right" onClick={onNext} data-autofocus>
          Next person
        </Button>
      )}
    </>
  ) : step === 2 ? (
    <>
      <Button icon="arrow-counter-clockwise" onClick={again}>
        Take them again
      </Button>
      <Button kind="primary" busy={save.isPending} disabled={!same.data || (found.length > 0 && !although)} onClick={() => save.mutate()}>
        Save face
      </Button>
    </>
  ) : step === 1 && !camera ? (
    <Button kind="primary" disabled={!shots.length} onClick={() => check(shots)}>
      Go on with {shots.length === 1 ? 'this picture' : 'these pictures'}
    </Button>
  ) : undefined

  return (
    <Dialog open onClose={onClose} width={720} title={p ? p.name : 'Store a face'} sub={p ? `Employee number ${p.empNo}` : ' '} footer={footer} dirty={shots.length > 0 && !saved}>
      <div className="fc-enrol" data-foot={!!footer || undefined}>
        {person.error && !p && <Retry error={person.error} again={() => void person.refetch()} />}
        {!p && !person.error && <Skeleton h={420} r={14} />}
        {p && saved && (
          <div className="fc-saved" role="status">
            <span className="fc-saved-mark">
              <Icon name="check" size={44} />
            </span>
            <h3>{p.name} can now punch by face</h3>
            <p className="muted">Kiosks of this person's unit know the face within a minute.</p>
          </div>
        )}
        {p && !saved && (
          <>
            <Steps steps={['Permission', 'Pictures', 'Check and save']} at={step} />
            {step === 0 && <AskConsent id={id} onNo={onClose} />}
            {step === 1 && (
              <>
                <div className="row between wrap">
                  <Segmented label="Where the pictures come from" value={camera ? 'camera' : 'photos'} onChange={(v) => (again(), setCamera(v === 'camera'))} options={[{ value: 'camera', label: 'Camera', icon: 'camera' }, { value: 'photos', label: 'Photos', icon: 'image' }]} />
                  <span className="muted sm">{p.faces.length > 0 ? 'The new pictures replace the stored ones.' : 'Cap, mask and dark glasses off, please.'}</span>
                </div>
                {camera ? <CameraShots key={id} onDone={(s) => (setShots(s), check(s))} /> : <PhotoShots shots={shots} onChange={setShots} />}
              </>
            )}
            {step === 2 && (
              <div className="stack">
                <div className="fc-shots">
                  {shots.map((s) => (
                    <figure key={s.src}>
                      <img src={s.src} alt="" width={160} height={160} />
                      <figcaption>{s.pose ? poses.find((x) => x.key === s.pose)!.title : s.name}</figcaption>
                    </figure>
                  ))}
                </div>
                <div className="fc-result" aria-live="polite">
                  {same.isPending && (
                    <div className="row muted">
                      <Spinner size={20} /> Looking whether somebody else has this face
                    </div>
                  )}
                  {same.error && <Note tone="absent" action={<Button size="sm" onClick={() => check(shots)}>Try again</Button>}>{same.error.message}</Note>}
                  {same.data && !found.length && <Note tone="ok">Good pictures, and nobody else has this face.</Note>}
                  {found.length > 0 && (
                    <div className="stack">
                      <Note tone="absent">
                        <b>This face already belongs to somebody else.</b> Check whether the right person stands here. One face under two numbers would mix up their attendance.
                      </Note>
                      {found.map((f, i) => (
                        <div key={f.id ?? `x${i}`} className="row">
                          <Avatar name={f.name ?? '?'} src={file(f.photoId)} size={44} />
                          <span className="fc-two">
                            <b>{f.name ?? 'Somebody of another unit'}</b>
                            <small>{f.empNo ? `${f.empNo}, ${f.unit}` : 'Ask the office that looks after all units.'}</small>
                          </span>
                        </div>
                      ))}
                      <Checkbox checked={although} onChange={setAlthough}>
                        I have checked it: this is {p.name}, and the face may be stored
                      </Checkbox>
                    </div>
                  )}
                </div>
                {!p.hasPhoto && <Switch checked={asPhoto} onChange={setAsPhoto} label="Use the first picture as profile photo" hint="There is none yet." />}
              </div>
            )}
          </>
        )}
      </div>
    </Dialog>
  )
}

/** The person reads, or is read to, what happens with their face, and decides. */
function AskConsent({ id, onNo }: { id: number; onNo: () => void }) {
  const texts = useApi<ConsentTexts>('faces/consent-text')
  const [language, setLanguage] = useState('en')
  const give = useSend(() => call('POST', `faces/people/${id}/consent`, { language }), { areas: ['faces', 'people'] })
  const t = texts.data?.languages.find((l) => l.language === language)
  if (texts.error && !texts.data) return <Retry error={texts.error} again={() => void texts.refetch()} />
  return (
    <div className="stack">
      <div className="row between wrap">
        <span className="muted">Show this to the person or read it out.</span>
        <Segmented label="Language" value={language} onChange={setLanguage} options={(texts.data?.languages ?? [{ language: 'en', name: 'English' }]).map((l) => ({ value: l.language, label: l.name }))} />
      </div>
      <div className="fc-consent" lang={language}>
        {t ? (
          <>
            <h3>{t.title}</h3>
            <ul>
              {t.points.map((x) => (
                <li key={x}>{x}</li>
              ))}
            </ul>
          </>
        ) : (
          <Skeleton h={220} r={10} />
        )}
      </div>
      <div className="row between wrap">
        <Button onClick={onNo}>Not now</Button>
        <Button kind="primary" size="lg" icon="check" disabled={!t} busy={give.isPending} onClick={() => give.mutate()}>
          {t?.agree ?? 'I agree'}
        </Button>
      </div>
    </div>
  )
}

/** One engine as long as the dialog is open. Null while it loads. */
function useEngine() {
  const [engine, setEngine] = useState<Engine | null>(null)
  const [error, setError] = useState<string | null>(null)
  useEffect(() => {
    const e = new Engine()
    let gone = false
    e.load(false).then(
      () => !gone && setEngine(e),
      (x) => !gone && setError(engineTrouble(x)),
    )
    return () => {
      gone = true
      e.close()
    }
  }, [])
  return { engine, error }
}

const cameraWords = {
  denied: ['The browser may not use the camera', 'Allow the camera for this address in the browser, then try again.'],
  missing: ['No camera found', 'Connect one, or close the program that is using it. You can also use photos.'],
  insecure: ['The camera needs a secure address', 'Open FaceMarq with https. Photos work without it.'],
} as const

function CameraShots({ onDone }: { onDone: (shots: Shot[]) => void }) {
  const video = useRef<HTMLVideoElement>(null)
  const { engine, error } = useEngine()
  const [device, setDevice] = useState<string | null>(null)
  const camera = useCamera(video, true, device)
  const [shots, setShots] = useState<Shot[]>([])
  const [hint, setHint] = useState<{ text: string; good: boolean }>({ text: 'Getting ready', good: false })
  const done = useRef(onDone)
  done.current = onDone
  const at = shots.length
  const pose = poses[at]

  useEffect(() => {
    if (!engine || camera.state !== 'live') return
    let stopped = false
    const taken: Shot[] = []
    let steady = 0
    let best: Studied | null = null
    let shown = ''
    const say = (text: string, good = false) => {
      if (shown === text + good) return
      shown = text + good
      setHint({ text, good })
    }
    const judge = (s: Studied): string | null => {
      const ask = poses[taken.length]!
      if (!s.faces) return ask.ask
      if (s.faces > 1) return 'Only one person, please'
      if (s.trouble) return troubles[s.trouble]
      const turn = s.turn!
      // once the head is right it may tremble a little without starting again
      const slack = steady ? 0.06 : 0
      if (ask.key === 'straight' ? Math.abs(turn) > 0.17 + slack : (ask.key === 'left' ? turn : -turn) < 0.2 - slack) return ask.ask
      if (Math.abs(turn) > 0.62) return 'A little less, please'
      if (taken.length && alike(taken[0]!.vector, s.vector!) < SAME) return 'This does not look like the same person'
      return null
    }
    const run = async () => {
      while (!stopped && taken.length < poses.length) {
        const v = video.current
        if (!v || v.readyState < 2) {
          await new Promise((r) => setTimeout(r, 100))
          continue
        }
        const s = await engine.study(await createImageBitmap(v)).catch(() => null)
        if (stopped || !s) return
        const wrong = judge(s)
        if (wrong) {
          // one bad picture in between is forgiven
          steady = Math.max(0, steady - 2)
          if (!steady) {
            best = null
            say(wrong)
          }
        } else {
          steady++
          if (!best || s.quality! > best.quality!) best = s
          say('Good, hold still', true)
          // the best of a few, so that a blink or a blurred moment is not what every later punch is compared with
          if (steady >= 5) {
            taken.push({ pose: poses[taken.length]!.key, vector: best.vector!, portrait: best.portrait!, src: URL.createObjectURL(best.portrait!), quality: best.quality! })
            setShots([...taken])
            steady = 0
            best = null
            if (taken.length === poses.length) return void setTimeout(() => !stopped && done.current(taken), 500)
            say(poses[taken.length]!.ask)
            await new Promise((r) => setTimeout(r, 500))
          }
        }
        await new Promise((r) => setTimeout(r, 40))
      }
    }
    void run()
    return () => void (stopped = true)
  }, [engine, camera.state])

  const wrong = error ? (['Face recognition is not available', error] as const) : camera.state === 'live' || camera.state === 'starting' ? null : cameraWords[camera.state]
  return (
    <div className="fc-camera">
      <div className="fc-view" data-good={hint.good || undefined}>
        <video ref={video} muted playsInline data-flip={camera.flip || undefined} data-on={camera.state === 'live' || undefined} />
        <Guide step={at} />
        {wrong && (
          <div className="fc-view-trouble">
            <Icon name="camera-slash" size={34} />
            <b>{wrong[0]}</b>
            <span>{wrong[1]}</span>
            {!error && camera.state !== 'insecure' && <Button onClick={camera.retry}>Try again</Button>}
          </div>
        )}
        {!wrong && (
          <div className="fc-hint" role="status">
            {!engine || camera.state !== 'live' ? <Spinner size={20} /> : <Icon name={hint.good ? 'check-circle' : pose?.key === 'left' ? 'arrow-left' : pose?.key === 'right' ? 'arrow-right' : 'smiley'} size={24} fill={hint.good} />}
            {at === poses.length ? 'Done' : hint.text}
          </div>
        )}
      </div>
      <div className="fc-slots">
        {poses.map((x, i) => (
          <div key={x.key} className="fc-slot" data-now={i === at || undefined}>
            <span className="fc-slot-pic">{shots[i] ? <img src={shots[i].src} alt="" /> : <Icon name={x.key === 'left' ? 'arrow-left' : x.key === 'right' ? 'arrow-right' : 'user-focus'} size={26} />}</span>
            <span>
              {shots[i] && <Icon name="check-circle" size={16} fill />} {x.title}
            </span>
          </div>
        ))}
        {camera.cameras.length > 1 && (
          <Button size="sm" kind="quiet" icon="camera-rotate" onClick={() => setDevice(camera.cameras[(camera.cameras.findIndex((c) => c.id === (device ?? camera.cameras[0]!.id)) + 1) % camera.cameras.length]!.id)}>
            Other camera
          </Button>
        )}
      </div>
    </div>
  )
}

/** An oval to put the face into. Its ring fills with every picture taken. */
const Guide = ({ step }: { step: number }) => (
  <svg className="fc-guide" viewBox="0 0 400 300" preserveAspectRatio="xMidYMid slice" aria-hidden>
    <path d="M0 0H400V300H0ZM200 34C140 34 112 82 112 142C112 210 150 266 200 266C250 266 288 210 288 142C288 82 260 34 200 34Z" fillRule="evenodd" className="fc-guide-shade" />
    <path d="M200 34C140 34 112 82 112 142C112 210 150 266 200 266C250 266 288 210 288 142C288 82 260 34 200 34Z" className="fc-guide-line" />
    <path d="M200 34C260 34 288 82 288 142C288 210 250 266 200 266C150 266 112 210 112 142C112 82 140 34 200 34" pathLength={3} strokeDasharray={`${step} 3`} className="fc-guide-done" data-none={step === 0 || undefined} />
  </svg>
)

const MOST = 3
function PhotoShots({ shots, onChange }: { shots: Shot[]; onChange: (s: Shot[]) => void }) {
  const { engine, error } = useEngine()
  const [busy, setBusy] = useState(false)
  const [wrong, setWrong] = useState<string | null>(null)
  const add = async (f: File) => {
    if (!engine) return
    setBusy(true)
    setWrong(null)
    try {
      const image = await createImageBitmap(f, { imageOrientation: 'from-image' }).catch(() => null)
      if (!image) return setWrong(`${f.name} cannot be read as a picture. Choose a JPEG or PNG file.`)
      const s = await engine.study(image)
      const say = !s.faces ? 'No face was found' : s.faces > 1 ? 'There is more than one person' : s.trouble ? photoTroubles[s.trouble] : Math.abs(s.turn!) > 0.62 ? 'The face is seen from the side' : shots.length && alike(shots[0]!.vector, s.vector!) < SAME ? 'This is somebody else than in the first picture' : null
      if (say) return setWrong(`${f.name}: ${say}. Choose another one.`)
      onChange([...shots, { pose: null, vector: s.vector!, portrait: s.portrait!, src: URL.createObjectURL(s.portrait!), quality: s.quality!, name: `Picture ${shots.length + 1}` }])
    } finally {
      setBusy(false)
    }
  }
  return (
    <div className="stack fc-photos">
      {error && <Note tone="absent">{error}</Note>}
      {shots.length < MOST ? <FileDrop accept="image/jpeg,image/png,image/webp" busy={busy || (!engine && !error)} onFile={(f) => void add(f)} title={shots.length ? 'Add another picture' : 'Drop a photo of the face here'} hint={`One person, looking ahead, in good light. Up to ${MOST} pictures; more than one makes recognition safer.`} /> : <Note tone="ok">That is enough.</Note>}
      <div className="fc-photo-line" role="status">{wrong && <Note tone="late">{wrong}</Note>}</div>
      <div className="fc-shots">
        {shots.map((s, i) => (
          <figure key={s.src}>
            <img src={s.src} alt="" width={160} height={160} />
            <figcaption>
              {s.name}
              <IconButton size="sm" icon="trash" label={`Take ${s.name} out`} onClick={() => (URL.revokeObjectURL(s.src), onChange(shots.filter((_, k) => k !== i)))} />
            </figcaption>
          </figure>
        ))}
      </div>
    </div>
  )
}
const photoTroubles: Record<Trouble, string> = {
  far: 'The face is too small',
  near: 'The face does not fit into the picture',
  edge: 'The face is cut off',
  dark: 'It is too dark',
  bright: 'It is too bright',
  turned: 'The head is tilted too far',
  blurred: 'It is blurred',
}
