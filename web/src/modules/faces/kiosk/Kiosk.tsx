import { AnimatePresence, motion } from 'motion/react'
import { useCallback, useEffect, useMemo, useRef, useState, useSyncExternalStore } from 'react'
import type { Direction, KioskResult } from '@/api/faces'
import { outdated, startAgain } from '@/app/version'
import { Avatar, Button, Icon, type IconName, Mark, Spinner } from '@/ui'
import { setZone } from '@/lib/dates'
import { type CameraState, useCamera } from '../engine/camera.ts'
import { Engine, engineTrouble } from '../engine/engine.ts'
import { toText } from '../engine/vector.ts'
import type { Seen } from '../engine/watch.ts'
import { base64 } from '../parts.tsx'
import { keepPage, speak, tone, useAwake, usePrefs } from './device.ts'
import { link } from './link.ts'
import { Pad } from './Pad.tsx'
import { Pair, Wait } from './Pair.tsx'
import { Service } from './Service.tsx'
import { type Language, languages, type Words, words } from './words.ts'
import '../faces.css'

/** What is shown large after a punch or an attempt. */
type Card = { kind: 'in' | 'out' | 'done' | 'wait' | 'stop'; title: string; name?: string | null; sub?: string; time?: string; photo?: string; pad?: boolean }
const cardIcons: Record<Card['kind'], IconName> = { in: 'sign-in', out: 'sign-out', done: 'check-circle', wait: 'clock-countdown', stop: 'hand-palm' }

/** A tablet, phone or PC at the gate. It opens without a sign-in and knows the server by its own key. */
export default function Kiosk() {
  const view = useSyncExternalStore(link.subscribe, link.snapshot)
  useEffect(() => {
    document.title = 'FaceMarQ kiosk'
    void keepPage()
    void link.start()
  }, [])
  if (view.phase === 'unpaired') return <Pair queued={view.queued} />
  if (view.phase !== 'ready' || !view.state) return <Wait unreachable={view.phase === 'unreachable'} />
  return <Terminal key={view.state.serviceSalt} />
}

function Terminal() {
  const view = useSyncExternalStore(link.subscribe, link.snapshot)
  const state = view.state!
  setZone(state.zone)
  useAwake()
  const [prefs, setPrefs] = usePrefs()
  const [language, setLanguage] = useState<Language>(prefs.language)
  const w = words[language]
  const video = useRef<HTMLVideoElement>(null)
  const camera = useCamera(video, true, prefs.camera)
  const { engine, trouble } = useEngine(state.live)
  const [seen, setSeen] = useState<Seen>({ state: 'empty' })
  const [card, setCard] = useState<Card | null>(null)
  /** The latest card, for the line under the camera while the person is still there. */
  const [last, setLast] = useState<Card | null>(null)
  const [pad, setPad] = useState(false)
  const [wrong, setWrong] = useState<{ text: string; pin: boolean } | null>(null)
  const [busy, setBusy] = useState(false)
  const [service, setService] = useState(false)
  const [dim, setDim] = useState(false)
  const [frameTime, setFrameTime] = useState<number | null>(null)
  // FaceMarQ was updated: the new pages come in a moment when nobody stands here
  const quiet = seen.state === 'empty' && !card && !pad && !busy && !service
  useEffect(() => {
    if (!quiet) return
    const t = setInterval(() => outdated() && void startAgain(), 20_000)
    return () => clearInterval(t)
  }, [quiet])
  const active = useRef(Date.now())

  useEffect(() => void (document.documentElement.lang = language), [language])
  // text in the other scripts must not change its width when its font arrives late
  useEffect(() => void Promise.all(['"Anek Bangla Variable"', '"Anek Devanagari Variable"', '"Anek Latin Variable"'].map((f) => document.fonts.load(`600 20px ${f}`, 'aঅअ'))), [])
  useEffect(() => setLanguage(prefs.language), [prefs.language])
  useEffect(() => void (link.health.camera = camera.state === 'live' && !trouble), [camera.state, trouble])
  useEffect(() => {
    if (engine && view.people) void engine.people(view.people.owners, view.people.vectors)
  }, [engine, view.people])
  useEffect(() => void engine?.rules({ match: state.match, margin: state.margin, live: state.live }), [engine, state.match, state.margin, state.live])

  // after a while without anybody the light goes down and the language returns to the one of the device
  useEffect(() => {
    const touch = () => ((active.current = Date.now()), setDim(false))
    const t = setInterval(() => {
      const quiet = Date.now() - active.current
      if (quiet > 20_000) setLanguage(prefs.language)
      if (quiet > 60_000) setDim(true)
    }, 1000)
    window.addEventListener('pointerdown', touch)
    window.addEventListener('keydown', touch)
    return () => (clearInterval(t), window.removeEventListener('pointerdown', touch), window.removeEventListener('keydown', touch))
  }, [prefs.language])

  const time = useMemo(() => new Intl.DateTimeFormat('en-GB', { timeZone: state.zone, hour: '2-digit', minute: '2-digit' }), [state.zone])
  const cardTimer = useRef(0)
  const show = useCallback(
    (c: Card, ms: number, say?: string) => {
      setLast(c)
      setCard((old) => (old?.photo && old.photo !== c.photo && URL.revokeObjectURL(old.photo), c))
      if (prefs.sound) {
        tone(c.kind === 'in' || c.kind === 'out' || c.kind === 'done')
        if (say) speak(say, language)
      }
      clearTimeout(cardTimer.current)
      cardTimer.current = window.setTimeout(() => setCard(null), ms)
    },
    [prefs.sound, language],
  )
  useEffect(() => () => clearTimeout(cardTimer.current), [])

  /** Turns the server's answer into the large card. */
  const tell = (r: KioskResult | 'kept', at: number, name: string | null, photo?: string): boolean => {
    const clock = time.format(at)
    if (r === 'kept') return show({ kind: 'wait', title: w.kept, name, sub: w.keptHint, time: clock, photo }, 4500, w.kept), true
    const shown = r.name ?? name
    const when = r.at?.slice(11, 16) ?? clock
    const way = (d: Direction): Card['kind'] => (d === 'In' ? 'in' : d === 'Out' ? 'out' : 'done')
    switch (r.answer) {
      case 'Counted':
        return show({ kind: way(r.direction), title: r.direction === 'In' ? w.in : r.direction === 'Out' ? w.out : w.done, name: shown, time: when, photo }, 3200, r.direction === 'Out' ? w.bye : w.welcome), true
      case 'Repeat':
        return show({ kind: 'done', title: w.repeat, name: shown, sub: w.repeatAt.replace('{t}', when), photo }, 3200), true
      case 'Waiting':
        return show({ kind: 'wait', title: w.waiting, name: shown, sub: w.waitingHint, time: when, photo }, 4500, w.waiting), true
      case 'SeeOffice':
        return show({ kind: 'stop', title: w.office, name: shown, sub: w.officeHint, photo }, 6000, w.office), true
      case 'NotSame':
        void link.beat() // the faces here may be out of date
        void engine?.reset()
        return show({ kind: 'stop', title: w.notSame }, 2500), true
      case 'UnknownNumber':
      case 'WrongPin':
      case 'Locked':
        return false
    }
  }
  const latest = useRef(tell)
  latest.current = tell

  // ------------------------------------------------------ the camera's loop
  const paused = pad || service
  useEffect(() => {
    if (!engine || camera.state !== 'live' || paused) return
    let stopped = false
    void engine.reset()
    setSeen({ state: 'empty' })
    const pace = { mean: 0, reported: 0 }
    let shown = ''
    const run = async () => {
      while (!stopped) {
        const v = video.current
        const from = performance.now()
        const idle = Date.now() - active.current > 10_000
        if (v && v.readyState >= 2 && document.visibilityState === 'visible') {
          const long = Math.max(v.videoWidth, v.videoHeight)
          const f = Math.min(1, 640 / long)
          const image = await createImageBitmap(v, { resizeWidth: Math.round(v.videoWidth * f), resizeHeight: Math.round(v.videoHeight * f), resizeQuality: 'medium' }).catch(() => null)
          const r = image && (await engine.watch(image, performance.now(), idle).catch(() => null))
          if (stopped) return
          if (r) {
            if (r.face) {
              active.current = Date.now()
              setDim(false)
              pace.mean = pace.mean ? pace.mean * 0.9 + r.time * 0.1 : r.time
              link.health.frameTime = Math.round(pace.mean)
              if (from - pace.reported > 2000) ((pace.reported = from), setFrameTime(pace.mean))
            }
            const now = r.seen.state === 'hint' ? r.seen.trouble : r.seen.state
            if (now !== shown) ((shown = now), setSeen(r.seen))
            if (r.seen.state === 'known') {
              const at = link.now()
              const name = link.view.people?.names[r.seen.person]?.name ?? null
              const photo = r.portrait && URL.createObjectURL(r.portrait)
              const answer = await link.punch({ personId: r.seen.person, vector: toText(r.seen.vector), number: null, pin: null, photo: r.portrait ? await base64(r.portrait) : null }).catch(() => null)
              if (stopped) return
              if (answer) latest.current(answer, at, name, photo)
              else (void engine.reset(), setCard(null))
            }
          }
        }
        // slowly when nobody is there, so that the device stays cool
        await new Promise((ok) => setTimeout(ok, Math.max(idle ? 300 : 20, 90 - (performance.now() - from))))
      }
    }
    void run()
    return () => void (stopped = true)
  }, [engine, camera.state, paused])

  const byNumber = async (number: string, pin: string) => {
    setBusy(true)
    setWrong(null)
    try {
      const v = video.current
      const picture = v && v.readyState >= 2 && engine ? await engine.portrait(await createImageBitmap(v)).catch(() => null) : null
      const at = link.now()
      const r = await link.punch({ personId: null, vector: null, number, pin: pin || null, photo: picture && (await base64(picture)) })
      if (tell(r, at, null, picture ? URL.createObjectURL(picture) : undefined)) return setPad(false)
      const why = (r as KioskResult).answer
      setWrong({ text: why === 'WrongPin' ? w.wrongPin : why === 'Locked' ? w.locked : w.noNumber, pin: why === 'WrongPin' })
      if (prefs.sound) tone(false)
    } catch {
      setWrong({ text: w.notSame, pin: false })
    } finally {
      setBusy(false)
    }
  }

  const line = pad && camera.state === 'live' ? { text: w.look, icon: 'camera' as const, tone: undefined, sub: undefined } : seen.state === 'done' && last ? { text: last.title, icon: cardIcons[last.kind], tone: last.kind === 'wait' ? ('late' as const) : last.kind === 'stop' ? ('absent' as const) : ('ok' as const) } : status(seen, w, camera.state, !!engine, !!trouble)
  return (
    <div className="fc-kiosk-page fc-terminal" data-pad={pad || undefined}>
      <header className="fc-top">
        <LongPress onOpen={() => setService(true)} label={`${state.company}, ${state.name}. Hold for the service page.`}>
          <Mark size={38} />
          <span className="fc-two">
            <b>{state.company}</b>
            <small>
              {state.name}
              {state.mode !== 'Automatic' && `, ${state.mode === 'In' ? w.entry : w.exit}`}
            </small>
          </span>
        </LongPress>
        <div className="fc-langs" role="group" aria-label="Language">
          {languages.map((l) => (
            <button key={l.key} type="button" lang={l.key} aria-pressed={l.key === language} onClick={() => setLanguage(l.key)}>
              {l.name}
            </button>
          ))}
        </div>
      </header>

      <main className="fc-stage">
        <section className="fc-eye" data-tone={line.tone}>
          <video ref={video} muted playsInline data-flip={camera.flip || undefined} data-on={camera.state === 'live' || undefined} />
          <span className="fc-ring" aria-hidden />
          <p className="fc-status" role="status">
            {line.icon ? <Icon name={line.icon} size={40} fill /> : <Spinner size={34} />}
            <span>
              <b>{line.text}</b>
              {line.sub && <small>{line.sub}</small>}
            </span>
          </p>
        </section>
        <section className="fc-side">
          {pad ? (
            <Pad w={w} wrong={wrong} busy={busy} onSend={(n, p) => void byNumber(n, p)} onBack={() => (setPad(false), setWrong(null))} />
          ) : (
            <>
              <Clock zone={state.zone} locale={languages.find((l) => l.key === language)!.locale} />
              <Button size="lg" className="fc-number" icon="keyboard" onClick={() => (setWrong(null), setCard(null), setPad(true))}>
                {w.typeNumber}
              </Button>
            </>
          )}
          <p className="fc-net" data-off={!view.online || undefined} role="status">
            {!view.online && (
              <>
                <Icon name="cloud-slash" size={22} fill /> {w.offline} {view.queued > 0 && <b className="num">{view.queued}</b>}
              </>
            )}
          </p>
        </section>
      </main>

      <AnimatePresence>
        {card && (
          <motion.div key="card" className="fc-card-wrap" initial={{ opacity: 0 }} animate={{ opacity: 1 }} exit={{ opacity: 0 }} transition={{ duration: 0.2 }} onClick={() => setCard(null)}>
            <div className="fc-card" data-kind={card.kind} role="alert">
              {card.photo ? <img src={card.photo} alt="" width={260} height={260} /> : card.name ? <Avatar name={card.name} size={200} /> : null}
              <div>
                <p className="fc-card-way">
                  <Icon name={cardIcons[card.kind]} size={56} fill /> {card.title}
                </p>
                {card.name && <p className="fc-card-name">{card.name}</p>}
                {card.time && <p className="fc-card-time num">{card.time}</p>}
                {card.sub && <p className="fc-card-sub">{card.sub}</p>}
              </div>
            </div>
          </motion.div>
        )}
      </AnimatePresence>
      <div className="fc-dim" data-on={dim || undefined} aria-hidden />
      {service && <Service view={view} prefs={prefs} setPrefs={setPrefs} camera={camera.state} cameras={camera.cameras} frameTime={frameTime} onClose={() => setService(false)} />}
    </div>
  )
}

/** The one sentence under the camera, always with an icon. */
function status(seen: Seen, w: Words, camera: CameraState, ready: boolean, broken: boolean): { text: string; sub?: string; icon?: IconName; tone?: 'ok' | 'late' | 'absent' } {
  if (broken || camera === 'denied' || camera === 'missing' || camera === 'insecure') return { text: w.noCamera, sub: w.noCameraHint, icon: 'camera-slash', tone: 'late' }
  if (!ready || camera === 'starting') return { text: w.ready }
  switch (seen.state) {
    case 'empty':
      return { text: w.come, icon: 'scan-smiley' }
    case 'checking':
    case 'known':
      return { text: w.checking, icon: 'user-focus' }
    case 'left':
      return { text: w.left, icon: 'arrow-left', tone: 'late' }
    case 'right':
      return { text: w.right, icon: 'arrow-right', tone: 'late' }
    case 'done':
      return { text: w.done, icon: 'check-circle', tone: 'ok' }
    case 'unknown':
      return { text: w.unknown, sub: w.unknownHint, icon: 'question', tone: 'absent' }
    case 'picture':
      return { text: w.picture, sub: w.pictureHint, icon: 'prohibit', tone: 'absent' }
    case 'hint':
      return { text: w[seen.trouble], icon: seen.trouble === 'dark' ? 'moon' : seen.trouble === 'bright' ? 'sun' : seen.trouble === 'many' ? 'users' : 'user-focus', tone: 'late' }
  }
}

function useEngine(live: boolean) {
  const [engine, setEngine] = useState<Engine | null>(null)
  const [trouble, setTrouble] = useState<string | null>(null)
  useEffect(() => {
    let gone = false
    let timer = 0
    let e: Engine
    const open = () => {
      e = new Engine()
      const mine = e
      mine.load(live).then(
        () => !gone && (setTrouble(null), setEngine(mine)),
        (x) => {
          if (gone) return
          setTrouble(engineTrouble(x))
          mine.close()
          timer = window.setTimeout(open, 15_000)
        },
      )
    }
    open()
    return () => {
      gone = true
      clearTimeout(timer)
      e.close()
      setEngine(null)
    }
  }, [live])
  return { engine, trouble }
}

function Clock({ zone, locale }: { zone: string; locale: string }) {
  const [now, setNow] = useState(() => link.now())
  useEffect(() => {
    const t = setInterval(() => setNow(link.now()), 1000)
    return () => clearInterval(t)
  }, [])
  const f = useMemo(() => ({ time: new Intl.DateTimeFormat('en-GB', { timeZone: zone, hour: '2-digit', minute: '2-digit' }), day: new Intl.DateTimeFormat(locale, { timeZone: zone, weekday: 'long', day: 'numeric', month: 'long' }) }), [zone, locale])
  return (
    <div className="fc-clock">
      <time className="num">{f.time.format(now)}</time>
      <span>{f.day.format(now)}</span>
    </div>
  )
}

/** Opens after holding for a second and a half, so nobody gets there by accident. The keyboard opens it with Enter. */
function LongPress({ onOpen, label, children }: { onOpen: () => void; label: string; children: React.ReactNode }) {
  const t = useRef(0)
  const stop = () => clearTimeout(t.current)
  return (
    <button type="button" className="fc-brand" aria-label={label} onPointerDown={() => (stop(), (t.current = window.setTimeout(onOpen, 1500)))} onPointerUp={stop} onPointerLeave={stop} onPointerCancel={stop} onContextMenu={(e) => e.preventDefault()} onKeyDown={(e) => e.key === 'Enter' && onOpen()}>
      {children}
    </button>
  )
}
