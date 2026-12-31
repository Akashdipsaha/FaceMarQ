import { useEffect, useRef, useState } from 'react'
import { Button, Icon } from '@/ui'
import type { Words } from './words.ts'

/** For people whose face is not recognised. Large keys, one question at a time. Also takes a keyboard or a badge reader. */
export function Pad({ w, wrong, busy, onSend, onBack }: { w: Words; wrong: { text: string; pin: boolean } | null; busy: boolean; onSend: (number: string, pin: string) => void; onBack: () => void }) {
  const [number, setNumber] = useState('')
  const [pin, setPin] = useState('')
  const [asks, setAsks] = useState<'number' | 'pin'>('number')
  const [seen, setSeen] = useState(true)
  const value = asks === 'number' ? number : pin
  const press = (d: string) => {
    setSeen(true)
    const change = (v: string) => (d === '<' ? v.slice(0, -1) : (v + d).slice(0, asks === 'number' ? 12 : 8))
    if (asks === 'number') setNumber(change)
    else setPin(change)
  }
  const go = () => {
    if (asks === 'number') return number && (setSeen(true), setAsks('pin'))
    if (!busy) (setSeen(false), onSend(number, pin))
  }
  // a wrong number starts again, a wrong PIN keeps the number
  useEffect(() => {
    if (!wrong) return
    setSeen(true)
    setPin('')
    if (!wrong.pin) (setNumber(''), setAsks('number'))
  }, [wrong])

  const latest = useRef({ press, go, onBack })
  latest.current = { press, go, onBack }
  useEffect(() => {
    let idle = 0
    const wait = () => (clearTimeout(idle), (idle = window.setTimeout(() => latest.current.onBack(), 30_000)))
    const key = (e: KeyboardEvent) => {
      wait()
      if (/^\d$/.test(e.key)) latest.current.press(e.key)
      else if (e.key === 'Backspace') latest.current.press('<')
      else if (e.key === 'Escape') latest.current.onBack()
      else if (e.key === 'Enter' && !(e.target instanceof HTMLButtonElement)) latest.current.go()
    }
    wait()
    window.addEventListener('keydown', key)
    window.addEventListener('pointerdown', wait)
    return () => (clearTimeout(idle), window.removeEventListener('keydown', key), window.removeEventListener('pointerdown', wait))
  }, [])

  const error = seen && !value ? wrong?.text : null
  return (
    <div className="fc-pad" role="group" aria-label={w.typeNumber}>
      <h2>{asks === 'number' ? w.number : w.pin}</h2>
      <output className="fc-pad-value num" aria-live="polite">
        {asks === 'number' ? value : '•'.repeat(value.length)}
        <i />
      </output>
      <p className="fc-pad-note" data-wrong={!!error || undefined} role={error ? 'alert' : undefined}>
        {error ? (
          <>
            <Icon name="warning-circle" size={22} fill /> {error}
          </>
        ) : asks === 'number' ? (
          w.picNote
        ) : (
          w.pinHint
        )}
      </p>
      <div className="fc-keys">
        {['1', '2', '3', '4', '5', '6', '7', '8', '9'].map((d) => (
          <button key={d} type="button" className="num" onClick={() => press(d)}>
            {d}
          </button>
        ))}
        <button type="button" aria-label={w.erase} onClick={() => press('<')}>
          <Icon name="arrow-left" size={30} />
        </button>
        <button type="button" className="num" onClick={() => press('0')}>
          0
        </button>
        <button type="button" className="fc-key-go" disabled={!number || busy} aria-label={asks === 'number' ? w.next : w.punch} onClick={go}>
          <Icon name={asks === 'number' ? 'arrow-right' : 'check'} size={30} />
        </button>
      </div>
      <Button size="lg" icon="arrow-left" className="fc-pad-back" onClick={onBack}>
        {w.back}
      </Button>
    </div>
  )
}
