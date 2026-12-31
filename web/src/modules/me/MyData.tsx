import { useState } from 'react'
import type { MyConsent, MyProfile, MySession } from '@/api/requests'
import { call, fieldError, file, url, useApi, useSend } from '@/app/api'
import { showDay } from '@/lib/dates'
import { Avatar, Button, confirm, DefList, Dialog, Icon, Note, Page, Panel, Pill, TextField } from '@/ui'
import { gap, Loading } from '../requests/parts'
import { when } from '../requests/words'
import './me.css'

/** What is stored about the person, and what they decide about it themselves. */
export default function MyData() {
  const { data: d, error, refetch } = useApi<MyProfile>('me/profile')
  const [password, setPassword] = useState(false)
  const p = d?.details
  return (
    <Page
      title="My data"
      lead="Something wrong? Your HR office can change it."
      actions={
        <Button icon="download-simple" href={url('me/download')}>
          Download everything
        </Button>
      }
    >
      {error && !d && (
        <Note tone="absent" action={<Button size="sm" onClick={() => void refetch()}>Try again</Button>}>
          {error.message}
        </Note>
      )}
      {!d && !error && (
        <Panel>
          <Loading rows={6} />
        </Panel>
      )}
      {d && (
        <div className="split me-split">
          <div className="stack" style={gap(20)}>
            {p && (
              <Panel>
                <div className="stack" style={gap(22)}>
                  <div className="me-person">
                    <Avatar name={p.name} src={file(p.photoId)} size={72} />
                    <div>
                      <h2>{p.name}</h2>
                      <p className="muted">{[p.empNo, p.designation, p.department].filter(Boolean).join(' · ')}</p>
                      <p className="muted">{p.unit}</p>
                    </div>
                  </div>
                  <div className="me-facts">
                    <Group title="Work" rows={[['Unit', p.unit], ['Department', p.department], ['Designation', p.designation], ['Grade', p.grade], ['Category', p.category], ['Joined', p.joinDate && showDay(p.joinDate)]]} />
                    <Group title="Contact" rows={[['Phone', p.phone], ['E-mail', p.email], ['Address', p.address], ['Emergency contact', p.emergencyContact]]} />
                    <Group title="Personal" rows={[['Birth date', p.birthDate && showDay(p.birthDate)], ['Father’s name', p.fatherName], ['Blood group', p.bloodGroup]]} />
                    <Group title="Numbers" rows={[['PF', p.pfNo], ['ESI', p.esiNo], ['UAN', p.uan], ['PAN', p.panNo], ['Aadhaar', p.aadhaarLast4 && `Ends in ${p.aadhaarLast4}`]]} />
                  </div>
                </div>
              </Panel>
            )}
            {d.consent && <Consent consent={d.consent} />}
          </div>
          <div className="stack" style={gap(20)}>
            <Panel title="Sign-in" sub={`${d.userName} · ${d.role}`}>
              <Button icon="key" onClick={() => setPassword(true)}>
                Change password
              </Button>
            </Panel>
            <Devices sessions={d.sessions} />
          </div>
        </div>
      )}
      {password && d && <Password least={d.passwordLength} onClose={() => setPassword(false)} />}
    </Page>
  )
}

const Group = ({ title, rows }: { title: string; rows: [string, string | null | undefined | false][] }) => (
  <section className="stack" style={gap(6)}>
    <h4>{title}</h4>
    <DefList rows={rows.map(([k, v]) => [k, v || null])} />
  </section>
)

function Consent({ consent: c }: { consent: MyConsent }) {
  const send = useSend((given: boolean) => call('POST', 'me/consent', { given }), { areas: ['me', 'people', 'terminals'], done: 'Saved' })
  const back = async () => {
    if (await confirm({ title: 'Take your consent back?', body: 'Your stored face is deleted at once and terminals no longer recognise you. Agree with your HR office how you punch from then on.', action: 'Take it back', danger: true })) send.mutate(false)
  }
  return (
    <Panel
      title="Use of my face"
      sub={c.given && c.since ? `Agreed: ${when(c.since)}` : c.withdrawnAt ? `Taken back: ${when(c.withdrawnAt)}` : 'You have not been asked here yet'}
      actions={c.given ? <Pill tone="ok" icon="check-circle">Agreed</Pill> : <Pill>Not agreed</Pill>}
    >
      <div className="stack" style={gap(16)}>
        <ul className="me-consent">
          {c.text.map((t) => (
            <li key={t}>{t}</li>
          ))}
        </ul>
        <p className="muted">
          <Icon name="user-focus" size={17} style={{ display: 'inline', verticalAlign: '-3px', marginRight: 6 }} />
          {c.hasFace ? 'Your face is stored for the terminals.' : 'No face is stored here.'}
        </p>
        <div>
          {c.given ? (
            <Button kind="danger-quiet" busy={send.isPending} onClick={() => void back()}>
              Take it back
            </Button>
          ) : (
            <Button kind="primary" icon="check" busy={send.isPending} onClick={() => send.mutate(true)}>
              I agree
            </Button>
          )}
        </div>
      </div>
    </Panel>
  )
}

function Devices({ sessions }: { sessions: MySession[] }) {
  const end = useSend((id: string | null) => call('POST', 'me/sessions/end', { id }), { areas: ['me'], done: 'Signed out there' })
  const others = sessions.filter((s) => !s.this)
  const [all, setAll] = useState(false)
  return (
    <Panel title="Signed-in devices" sub="Sign out what you do not know, and change your password.">
      <ul className="rq-lines">
        {[...sessions.filter((s) => s.this), ...(all ? others : others.slice(0, 4))].map((s) => (
          <li key={s.id}>
            <Icon name={/Android|iPhone/.test(s.device) ? 'device-mobile' : /iPad/.test(s.device) ? 'device-tablet' : 'desktop'} size={22} className="faint" />
            <span className="grow rq-two">
              <b>{s.device}</b>
              <small>{s.this ? 'This device' : `Last used ${when(s.lastSeen).replace(/^(Today|Yesterday)/, (w) => w.toLowerCase())}`}</small>
            </span>
            {!s.this && (
              <Button size="sm" disabled={end.isPending} onClick={() => end.mutate(s.id)}>
                Sign out
              </Button>
            )}
          </li>
        ))}
      </ul>
      {others.length > 1 && (
        <div className="row wrap" style={{ marginTop: 12 }}>
          {!all && others.length > 4 && (
            <Button size="sm" kind="quiet" onClick={() => setAll(true)}>
              Show {others.length - 4} more
            </Button>
          )}
          <Button size="sm" kind="danger-quiet" icon="sign-out" busy={end.isPending} onClick={() => end.mutate(null)}>
            Sign out everywhere else
          </Button>
        </div>
      )}
    </Panel>
  )
}

function Password({ least, onClose }: { least: number; onClose: () => void }) {
  const [x, set] = useState({ current: '', password: '', repeat: '' })
  const [tried, setTried] = useState(false)
  const send = useSend(() => call('POST', 'auth/password', { current: x.current, new: x.password }), { areas: ['me', 'auth/state'], done: 'Password changed. Your other devices are signed out.', after: onClose })
  const differs = x.repeat !== x.password
  const put = (part: Partial<typeof x>) => (set({ ...x, ...part }), send.reset())
  return (
    <Dialog
      open
      title="Change password"
      width={420}
      onClose={onClose}
      onSubmit={() => (setTried(true), !differs && send.mutate())}
      footer={
        <>
          <Button kind="quiet" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="primary" submit busy={send.isPending}>
            Change
          </Button>
        </>
      }
    >
      <div className="stack" style={gap(16)}>
        <TextField type="password" label="Password now" autoComplete="current-password" data-autofocus value={x.current} onChange={(current) => put({ current })} error={fieldError(send.error, 'current')} />
        <TextField type="password" label="New password" autoComplete="new-password" hint={`At least ${least} characters`} value={x.password} onChange={(password) => put({ password })} error={fieldError(send.error, 'password') ?? fieldError(send.error, 'new')} />
        <TextField type="password" label="New password again" autoComplete="new-password" value={x.repeat} onChange={(repeat) => put({ repeat })} error={tried && differs ? 'This is not the same as above.' : undefined} />
      </div>
    </Dialog>
  )
}
