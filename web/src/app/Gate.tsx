import { type ReactNode, useState } from 'react'
import type { SignInState } from '@/api/platform'
import { Button, Logo, Mark, Note, TextField } from '@/ui'
import { call, fieldError, useSend } from './api'

function Frame({ children }: { children: ReactNode }) {
  return (
    <div className="gate">
      <header className="gate-side">
        <div className="brand">
          <Logo size={44} />
        </div>
        <div className="gate-words">
          <h2>Every face, every shift, on time.</h2>
          <p>Attendance from every gate and every unit, as it happens.</p>
        </div>
      </header>
      <main className="gate-form">
        <span className="gate-mark" aria-hidden>
          <Mark size={680} />
        </span>
        <div className="gate-card">{children}</div>
      </main>
    </div>
  )
}

export function SignIn({ state }: { state: SignInState }) {
  const [name, setName] = useState('')
  const [password, setPassword] = useState('')
  const send = useSend(() => call('POST', 'auth/sign-in', { name, password }), { areas: ['auth/state'] })
  return (
    <Frame>
      <h1>Sign in</h1>
      <p className="muted" style={{ margin: '4px 0 24px' }}>
        {state.company}
      </p>
      <form
        className="stack"
        onSubmit={(e) => {
          e.preventDefault()
          send.mutate()
        }}
      >
        <TextField label="User name" value={name} onChange={setName} autoComplete="username" autoCapitalize="none" autoFocus required />
        <TextField label="Password" type="password" value={password} onChange={setPassword} autoComplete="current-password" required error={fieldError(send.error, 'password')} />
        <Button kind="primary" size="lg" submit busy={send.isPending} style={{ marginTop: 6 }}>
          Sign in
        </Button>
      </form>
    </Frame>
  )
}

/** The very first visit: nobody can sign in yet, so the first person makes the administrator account. */
export function FirstAccount({ state }: { state: SignInState }) {
  const [f, setF] = useState({ company: '', displayName: '', name: 'admin', password: '', again: '', code: '' })
  const set = (k: keyof typeof f) => (v: string) => setF({ ...f, [k]: v })
  const send = useSend(() => call('POST', 'auth/setup', { ...f, code: f.code || null }), { areas: ['auth/state'] })
  const differs = f.again !== '' && f.again !== f.password
  const err = (k: string) => fieldError(send.error, k)
  return (
    <Frame>
      <h1>Welcome to FaceMarq</h1>
      <p className="muted" style={{ margin: '4px 0 24px' }}>
        Create the administrator account. You can add everybody else afterwards.
      </p>
      <form
        className="stack"
        onSubmit={(e) => {
          e.preventDefault()
          if (!differs) send.mutate()
        }}
      >
        <TextField label="Company or group" hint="Only the name printed on reports. Your units are not affected, and you can change it later." value={f.company} onChange={set('company')} error={err('company')} autoFocus required />
        <TextField label="Your name" value={f.displayName} onChange={set('displayName')} error={err('displayName')} autoComplete="name" required />
        <TextField label="User name" value={f.name} onChange={set('name')} error={err('name')} autoComplete="username" autoCapitalize="none" required />
        <TextField label="Password" hint="At least 10 characters. A short sentence works well." type="password" value={f.password} onChange={set('password')} error={err('password')} autoComplete="new-password" required />
        <TextField label="Password again" type="password" value={f.again} onChange={set('again')} error={differs ? 'The two passwords are different.' : undefined} autoComplete="new-password" required />
        {state.needsCode && <TextField label="Setup code" hint="Written in the server's log" value={f.code} onChange={set('code')} error={err('code')} autoCapitalize="characters" autoComplete="off" required />}
        <Button kind="primary" size="lg" submit busy={send.isPending} style={{ marginTop: 6 }}>
          Create account
        </Button>
      </form>
    </Frame>
  )
}

export function NewPassword() {
  const [f, setF] = useState({ current: '', new: '', again: '' })
  const set = (k: keyof typeof f) => (v: string) => setF({ ...f, [k]: v })
  const differs = f.again !== '' && f.again !== f.new
  const send = useSend(() => call('POST', 'auth/password', f), { areas: ['auth/state'] })
  return (
    <Frame>
      <h1>Choose your password</h1>
      <div style={{ margin: '12px 0 20px' }}>
        <Note icon="lock-key">Someone else set the one you have. Only you should know the new one.</Note>
      </div>
      <form
        className="stack"
        onSubmit={(e) => {
          e.preventDefault()
          if (!differs) send.mutate()
        }}
      >
        <TextField label="Password you were given" type="password" value={f.current} onChange={set('current')} error={fieldError(send.error, 'current')} autoComplete="current-password" autoFocus required />
        <TextField label="New password" type="password" value={f.new} onChange={set('new')} error={fieldError(send.error, 'password') ?? fieldError(send.error, 'new')} autoComplete="new-password" required />
        <TextField label="New password again" type="password" value={f.again} onChange={set('again')} error={differs ? 'The two passwords are different.' : undefined} autoComplete="new-password" required />
        <Button kind="primary" size="lg" submit busy={send.isPending}>
          Save password
        </Button>
      </form>
    </Frame>
  )
}
