import { useCallback, useEffect, useRef, useState } from 'react'
import type { MyConsent, MyProfile, MyPunchDone, MyPunchState } from '@/api/requests'
import { call, useApi, useSend } from '@/app/api'
import { showDay, today } from '@/lib/dates'
import { Button, Empty, Icon, Note, Page, Panel, Skeleton, Spinner } from '@/ui'
import { gap } from '../requests/parts'
import { span, time } from '../requests/words'
import './me.css'

type Where = { state: 'asking' } | { state: 'none'; why: string } | { state: 'here'; latitude: number; longitude: number; accuracy: number; at: number }
type Look = 'starting' | 'live' | 'denied' | 'missing' | 'insecure'

/** Punching with the own phone: a look at the camera, one press, done. */
export default function Punch() {
  const { data: d, error, refetch } = useApi<MyPunchState>('me/punch')
  const consent = useApi<MyProfile>(d && d.may && !d.blocked && !d.consent ? 'me/profile' : null).data?.consent
  return (
    <Page title="Punch" lead={d ? d.unit : ' '}>
      {error && !d && (
        <Note tone="absent" action={<Button size="sm" onClick={() => void refetch()}>Try again</Button>}>
          {error.message}
        </Note>
      )}
      <div className="me-punch">
        {!d && !error && (
          <Panel>
            <Skeleton h={420} r={15} />
          </Panel>
        )}
        {d &&
          (!d.may ? (
            <Panel>
              <Empty
                icon="device-mobile"
                title="Not switched on for you"
                action={
                  <Button icon="clock-countdown" to="/me/requests?new=MissedPunch">
                    A punch is missing
                  </Button>
                }
              >
                You punch at the terminal. If you work outside, ask your HR office to switch on punching by phone.
              </Empty>
            </Panel>
          ) : d.blocked ? (
            <Panel>
              <Empty icon="prohibit" title="No punch at the moment">
                {d.blocked}
              </Empty>
            </Panel>
          ) : !d.consent ? (
            <Agree consent={consent} />
          ) : (
            <Camera state={d} />
          ))}
        {d && <Marks state={d} />}
      </div>
    </Page>
  )
}

function Agree({ consent }: { consent: MyConsent | null | undefined }) {
  const send = useSend(() => call('POST', 'me/consent', { given: true }), { areas: ['me'] })
  return (
    <Panel title="Before your first punch">
      <div className="stack" style={gap(16)}>
        <ul className="me-consent">{consent ? consent.text.map((t) => <li key={t}>{t}</li>) : Array.from({ length: 4 }, (_, i) => <Skeleton key={i} h={38} />)}</ul>
        <Button kind="primary" size="lg" icon="check" busy={send.isPending} disabled={!consent} onClick={() => send.mutate()}>
          I agree
        </Button>
        <p className="faint sm">You can take this back at any time under My data.</p>
      </div>
    </Panel>
  )
}

function useClock(now: string) {
  // the server's clock, carried on here; what counts is the server's time when the punch arrives
  const start = useRef({ at: Date.parse(`${now.slice(0, 19)}Z`), read: performance.now() })
  useEffect(() => void (start.current = { at: Date.parse(`${now.slice(0, 19)}Z`), read: performance.now() }), [now])
  const [, tick] = useState(0)
  useEffect(() => {
    const t = setInterval(() => tick((n) => n + 1), 1000)
    return () => clearInterval(t)
  }, [])
  return new Date(start.current.at + performance.now() - start.current.read).toISOString().slice(0, 19)
}

function Camera({ state }: { state: MyPunchState }) {
  const video = useRef<HTMLVideoElement>(null)
  const [look, setLook] = useState<Look>('starting')
  const [where, setWhere] = useState<Where>({ state: 'asking' })
  const [again, setAgain] = useState(0)
  const [shot, setShot] = useState<{ url: string; done: MyPunchDone } | null>(null)
  const clock = useClock(state.now)

  useEffect(() => {
    if (!isSecureContext || !navigator.mediaDevices) return setLook('insecure')
    let stream: MediaStream | null = null
    let gone = false
    setLook('starting')
    navigator.mediaDevices.getUserMedia({ video: { facingMode: 'user', width: { ideal: 960 }, height: { ideal: 960 } }, audio: false }).then(
      (s) => {
        if (gone) return s.getTracks().forEach((t) => t.stop())
        stream = s
        if (video.current) video.current.srcObject = s
      },
      (e: DOMException) => !gone && setLook(e.name === 'NotAllowedError' ? 'denied' : 'missing'),
    )
    return () => {
      gone = true
      stream?.getTracks().forEach((t) => t.stop())
    }
  }, [again])

  useEffect(() => {
    if (!isSecureContext || !navigator.geolocation) return setWhere({ state: 'none', why: 'This phone does not tell where it is' })
    setWhere({ state: 'asking' })
    const id = navigator.geolocation.watchPosition(
      // the best answer of the last minute stays: the first ones are often rough
      (p) => setWhere((old) => (old.state === 'here' && old.accuracy < p.coords.accuracy && Date.now() - old.at < 60_000 ? old : { state: 'here', latitude: p.coords.latitude, longitude: p.coords.longitude, accuracy: p.coords.accuracy, at: Date.now() })),
      (e) => setWhere((old) => (old.state === 'here' ? old : { state: 'none', why: e.code === 1 ? 'Location is not allowed for this page' : 'The phone cannot find where it is' })),
      { enableHighAccuracy: true, maximumAge: 10_000, timeout: 20_000 },
    )
    return () => navigator.geolocation.clearWatch(id)
  }, [again])

  const take = useCallback(async () => {
    const v = video.current!
    const side = Math.min(v.videoWidth, v.videoHeight)
    const canvas = document.createElement('canvas')
    canvas.width = canvas.height = Math.min(640, side)
    canvas.getContext('2d')!.drawImage(v, (v.videoWidth - side) / 2, (v.videoHeight - side) / 2, side, side, 0, 0, canvas.width, canvas.height)
    const blob = await new Promise<Blob | null>((r) => canvas.toBlob(r, 'image/jpeg', 0.85))
    const form = new FormData()
    form.append('photo', blob!, 'punch.jpg')
    if (where.state === 'here') {
      form.append('latitude', String(where.latitude))
      form.append('longitude', String(where.longitude))
      form.append('accuracy', String(where.accuracy))
    }
    const done = await call<MyPunchDone>('POST', 'me/punch', form)
    setShot({ url: canvas.toDataURL('image/jpeg', 0.85), done })
    return done
  }, [where])
  const send = useSend(take, { areas: ['me', 'time'] })

  const trouble = look === 'denied' ? 'The camera is not allowed for this page. Press the lock beside the address, allow the camera and try again.' : look === 'missing' ? 'No camera answers. Close other apps that use it and try again.' : look === 'insecure' ? 'The camera only works over a secure address that begins with https. Ask your administrator.' : null

  return (
    <Panel className="me-camera">
      <div className="me-lens finder" data-done={shot ? (shot.done.counted ? 'ok' : 'late') : undefined}>
        <video ref={video} autoPlay playsInline muted onPlaying={() => setLook('live')} data-live={look === 'live' || undefined} />
        {shot && <img src={shot.url} alt="The picture of this punch" />}
        {look !== 'live' && !shot && <div className="me-lens-note">{trouble ? <Icon name="camera-slash" size={34} /> : <Spinner size={26} />}</div>}
      </div>

      {shot ? (
        <div className="me-result" role="status" data-tone={shot.done.counted ? 'ok' : 'late'}>
          <Icon name={shot.done.counted ? 'check-circle' : 'hourglass-medium'} size={34} fill />
          <div>
            <b className="num">{shot.done.counted ? 'Punched at' : 'Saved at'} {time(shot.done.at)}</b>
            <p>{shot.done.counted ? 'It counts already.' : `${shot.done.why}. Your office looks at it, and the time is kept.`}</p>
          </div>
        </div>
      ) : (
        <div className="me-clock">
          <b className="num">
            {clock.slice(11, 16)}
            <small>{clock.slice(16, 19)}</small>
          </b>
          <span className="muted">{showDay(clock.slice(0, 10), 'long')}</span>
        </div>
      )}

      {shot ? (
        <Button size="lg" to="/me">
          Done
        </Button>
      ) : trouble ? (
        <>
          <Note tone="late">{trouble}</Note>
          <Button size="lg" icon="arrow-clockwise" onClick={() => setAgain((n) => n + 1)}>
            Try again
          </Button>
        </>
      ) : (
        <Button kind="primary" size="lg" icon="fingerprint" disabled={look !== 'live'} busy={send.isPending} onClick={() => send.mutate()}>
          Punch now
        </Button>
      )}

      {shot ? (
        <p className="me-after muted sm">You can close this page now.</p>
      ) : (
        <p className="me-where sm" data-good={(where.state === 'here' && state.hasArea) || undefined} aria-live="polite">
          <Icon name="map-pin" size={17} fill={where.state === 'here'} />
          <span>
            {where.state === 'asking'
              ? 'Looking for your location'
              : where.state === 'none'
                ? `${where.why}. You can punch, and your office confirms it.`
                : state.hasArea
                  ? `Location found, accurate to ${where.accuracy < 1000 ? `${Math.max(1, Math.round(where.accuracy))} m` : `${Math.round(where.accuracy / 1000)} km`}`
                  : 'Location found. Your office confirms punches by phone.'}
          </span>
        </p>
      )}
    </Panel>
  )
}

function Marks({ state: s }: { state: MyPunchState }) {
  const counted = s.punches.filter((p) => !p.waiting)
  const first = counted[0]
  const last = counted.at(-1)
  return (
    <Panel title={s.day === today() ? 'Today' : 'Since yesterday'} sub={first && last && last !== first ? `${span(Math.round((Date.parse(last.at) - Date.parse(first.at)) / 60_000))} from the first to the last punch` : undefined}>
      {s.punches.length ? (
        <ul className="rq-lines">
          {s.punches.map((p) => (
            <li key={p.at}>
              <Icon name={p.waiting ? 'hourglass-medium' : 'check-circle'} size={19} fill className="faint" />
              <b className="num">{time(p.at)}</b>
              <span className="grow muted">{p.waiting ? 'Waits for approval' : p.source === 'Phone' ? 'By phone' : 'At a terminal'}</span>
            </li>
          ))}
        </ul>
      ) : (
        <p className="muted">No punch yet today.</p>
      )}
    </Panel>
  )
}
