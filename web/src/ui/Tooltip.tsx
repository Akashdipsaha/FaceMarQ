import { cloneElement, type ReactElement, type ReactNode, useEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { type Placement, useFloating } from './floating.ts'

type Trigger = ReactElement<{
  ref?: unknown
  onPointerEnter?: unknown
  onPointerLeave?: unknown
  onFocus?: unknown
  onBlur?: unknown
  onPointerDown?: unknown
}>

/** A short label on hover or keyboard focus. Never put anything here that the screen does not also say. */
export function Tooltip({ text, children, placement = 'bottom' }: { text: ReactNode; children: Trigger; placement?: Placement }) {
  const [open, setOpen] = useState(false)
  const timer = useRef(0)
  const anchor = useRef<HTMLElement | null>(null)
  const tip = useRef<HTMLDivElement>(null)
  useFloating(anchor, tip, open, placement, { gap: 7 })
  useEffect(() => () => window.clearTimeout(timer.current), [])

  const show = (el: HTMLElement, wait: number) => {
    anchor.current = el
    window.clearTimeout(timer.current)
    timer.current = window.setTimeout(() => setOpen(true), wait)
  }
  const hide = () => {
    window.clearTimeout(timer.current)
    setOpen(false)
  }
  // a dialog sits in the browser's top layer, so the tip must be rendered inside it to be visible
  const host = anchor.current?.closest('dialog') ?? document.body
  return (
    <>
      {cloneElement(children, {
        onPointerEnter: (e: React.PointerEvent<HTMLElement>) => e.pointerType !== 'touch' && show(e.currentTarget, 380),
        onPointerLeave: hide,
        onPointerDown: hide,
        onFocus: (e: React.FocusEvent<HTMLElement>) => e.currentTarget.matches(':focus-visible') && show(e.currentTarget, 120),
        onBlur: hide,
      })}
      {open &&
        text &&
        createPortal(
          <div ref={tip} className="tip" role="tooltip">
            {text}
          </div>,
          host,
        )}
    </>
  )
}
