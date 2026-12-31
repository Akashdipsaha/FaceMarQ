import { useState } from 'react'
import { ApiError } from '@/app/api'
import { Button, Icon, Logo, Note, Spinner } from '@/ui'
import { deviceName, fillScreen } from './device.ts'
import { link } from './link.ts'

/** The first screen on a new device: eight digits turn it into a terminal. For administrators, so in English. */
export function Pair({ queued }: { queued: number }) {
  const [code, setCode] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const digits = code.replace(/\D/g, '').slice(0, 8)
  const pair = async () => {
    if (digits.length < 8) return setError('The code has eight digits.')
    setBusy(true)
    setError(null)
    fillScreen()
    try {
      await link.pair(digits, deviceName())
    } catch (e) {
      setError(e instanceof ApiError ? e.message : 'Pairing did not work. Try again.')
      setCode('')
    } finally {
      setBusy(false)
    }
  }
  return (
    <div className="fc-kiosk-page fc-center">
      <form
        className="fc-pairing"
        onSubmit={(e) => {
          e.preventDefault()
          void pair()
        }}
      >
        <Logo size={44} />
        <h1>Make this device a kiosk</h1>
        <p className="muted">In FaceMarQ, open Device Manager, then Kiosks. Add a kiosk there and type its pairing code here.</p>
        <label className="fc-codefield" data-wrong={!!error || undefined}>
          <span className="sr">Pairing code</span>
          <input
            inputMode="numeric"
            autoComplete="one-time-code"
            autoFocus
            value={digits.length > 4 ? `${digits.slice(0, 4)} ${digits.slice(4)}` : digits}
            placeholder="0000 0000"
            onChange={(e) => (setError(null), setCode(e.target.value))}
            aria-invalid={!!error}
            aria-describedby="fc-code-note"
          />
        </label>
        <p id="fc-code-note" className="fc-code-note" role={error ? 'alert' : undefined} data-wrong={!!error || undefined}>
          {error ? (
            <>
              <Icon name="warning-circle" size={18} fill /> {error}
            </>
          ) : (
            'It works once, within 15 minutes.'
          )}
        </p>
        <Button kind="primary" size="lg" submit busy={busy}>
          Pair this device
        </Button>
        {!isSecureContext && <Note tone="late">This address is not secure, so the browser will not allow the camera. Open it with https.</Note>}
        {queued > 0 && <Note tone="late">{queued === 1 ? 'One punch is' : `${queued} punches are`} still stored on this device. They are sent after pairing.</Note>}
      </form>
    </div>
  )
}

export function Wait({ unreachable }: { unreachable: boolean }) {
  return (
    <div className="fc-kiosk-page fc-center">
      <div className="fc-pairing" role="status">
        <Logo size={44} />
        {unreachable ? (
          <>
            <h1>The server cannot be reached</h1>
            <p className="muted">Check the network of this device. It tries again by itself every few seconds.</p>
            <Button icon="arrow-clockwise" onClick={() => void link.hello()}>
              Try now
            </Button>
          </>
        ) : (
          <Spinner size={30} />
        )}
      </div>
    </div>
  )
}
