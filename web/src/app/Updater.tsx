import { useEffect, useRef, useState } from 'react'
import type { UpdateState, UpdateStep } from '@/api/setup'
import { Button, Dialog, Icon, Meter, Note, Steps, confirm, toast } from '@/ui'
import { call, refresh, useApi, useSend } from './api'
import { useSession } from './session'

const STEPS: UpdateStep[] = ['Download', 'Unpack', 'Save', 'Restart']
const SAYS: Record<UpdateStep, string> = {
  None: '',
  Download: 'Fetching the new version. Everybody can go on working.',
  Unpack: 'Checking the download. Everybody can go on working.',
  Save: 'Saving the database first. Everybody can go on working.',
  GoBack: 'FaceMarQ is starting again with the version before. This takes about a minute, and this page comes back by itself.',
  Restart: 'FaceMarQ is starting again. This takes about a minute, and this page comes back by itself.',
}

/** What can be installed, for administrators. Asks every second while an update runs, also by somebody else. */
export function useUpdate() {
  const { isAdmin } = useSession()
  const [every, setEvery] = useState(30 * 60_000)
  const { data } = useApi<UpdateState>(isAdmin ? 'setup/update' : null, {}, { every })
  const runs = !!data && data.step !== 'None'
  useEffect(() => setEvery(runs ? 1000 : 30 * 60_000), [runs])
  return data?.offered ? data : undefined
}

/** In the bar at the top, only while there is something to install. */
export function UpdateButton() {
  const s = useUpdate()
  const [open, setOpen] = useState(false)
  useEffect(() => {
    const done = sessionStorage.getItem('fm-updated')
    if (!done) return
    sessionStorage.removeItem('fm-updated')
    toast.ok(`FaceMarQ now runs version ${done}`)
  }, [])
  // while it is open it stays, so that it notices the new version
  // nobody is reminded of a version that somebody went back from
  if (!s || (!open && (!s.latest || s.latest === s.left) && s.step === 'None')) return null
  return (
    <>
      <Button size="sm" className="update-btn" icon="download-simple" busy={s.step !== 'None'} aria-label="Update FaceMarQ" onClick={() => setOpen(true)}>
        <span>{s.step === 'None' ? 'Update' : s.step === 'GoBack' ? 'Going back' : 'Updating'}</span>
      </Button>
      {open && <UpdateDialog s={s} onClose={() => setOpen(false)} />}
    </>
  )
}

export function UpdateDialog({ s, onClose }: { s: UpdateState; onClose: () => void }) {
  const install = useSend(() => call('POST', 'setup/update/install', { version: s.latest }), { areas: ['setup'] })
  const runs = s.step !== 'None'
  // whoever watches gets the new pages at once
  const first = useRef(s.version)
  useEffect(() => {
    if (first.current === s.version) return
    sessionStorage.setItem('fm-updated', s.version)
    location.reload()
  }, [s.version])
  return (
    <Dialog
      open
      onClose={onClose}
      width={560}
      title={s.step === 'GoBack' ? 'Go back' : 'Update FaceMarQ'}
      sub={s.step === 'GoBack' ? `From version ${s.version}` : s.latest ? `Version ${s.latest}, you have ${s.version}` : `Version ${s.version}`}
      footer={
        runs ? (
          <Button onClick={onClose}>Go on working</Button>
        ) : (
          <>
            <Button onClick={onClose}>{s.latest ? 'Later' : 'Close'}</Button>
            {s.latest && (
              <Button kind="primary" icon="download-simple" busy={install.isPending} onClick={() => install.mutate()}>
                Update now
              </Button>
            )}
          </>
        )
      }
    >
      <div className="stack update">
        {runs ? (
          <>
            {s.step !== 'GoBack' && <Steps steps={['Download', 'Check', 'Save', 'Restart']} at={STEPS.indexOf(s.step)} />}
            <Meter label="Update" value={s.step === 'Download' ? s.percent * 0.6 : s.step === 'Unpack' ? 70 : s.step === 'Save' ? 80 : 92} />
            <p className="muted" aria-live="polite">
              {SAYS[s.step]}
            </p>
          </>
        ) : (
          <>
            {s.failed && <Failed version={s.failed} />}
            {s.latest && s.latest === s.left && <Note tone="late">Somebody went back from this version. Install it again only if the reason is gone.</Note>}
            {s.error && <Note tone="absent">{s.error}</Note>}
            {!!s.news.length && (
              <div>
                <h3>What is new</h3>
                <ul className="update-news">
                  {s.news.map((n) => (
                    <li key={n}>
                      <Icon name="check-circle" size={18} fill />
                      {n}
                    </li>
                  ))}
                </ul>
              </div>
            )}
            {s.latest && <p className="muted">The database is saved first and all data stays. FaceMarQ is away for about a minute; devices keep their punches and send them afterwards.</p>}
          </>
        )}
      </div>
    </Dialog>
  )
}

/** Starts the version before again. Asks first, and then shows that it happens. */
export function GoBack({ s, onGoing }: { s: UpdateState; onGoing: () => void }) {
  const back = useSend((version: string) => call('POST', 'setup/update/go-back', { version }), { areas: ['setup'], after: onGoing })
  if (!s.back) return null
  return (
    <Button
      size="sm"
      icon="arrow-counter-clockwise"
      busy={back.isPending || s.step === 'GoBack'}
      disabled={s.step !== 'None'}
      onClick={async () => {
        const version = s.back!
        if (await confirm({ title: `Go back to version ${version}?`, body: `FaceMarQ is away for about a minute and then works as before the update. All data stays: people, punches, devices and settings. What version ${s.version} added is gone until you update again.`, action: 'Go back' })) back.mutate(version)
      }}
    >
      Go back to {s.back}
    </Button>
  )
}

export function Failed({ version }: { version: string }) {
  return (
    <Note tone="late">
      Version {version} did not start, so FaceMarQ went back to the one before. Nothing is lost.
    </Note>
  )
}

/** Looks for a new version now, not only every few hours. */
export const useLook = () =>
  useSend(() => call<UpdateState>('POST', 'setup/update/check'), {
    after: (s) => {
      void refresh('setup')
      if (s.checkError) toast.error(s.checkError)
      else if (!s.latest) toast.ok('This is the newest version')
    },
  })
