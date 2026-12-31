import { AnimatePresence, motion } from 'motion/react'
import { type ReactElement, type ReactNode, cloneElement, useEffect, useId, useRef, useState, useSyncExternalStore } from 'react'
import { createPortal } from 'react-dom'
import { useBlocker } from 'react-router'
import { Button, IconButton } from './Button.tsx'
import { TextField } from './fields.tsx'
import { type Placement, useFloating } from './floating.ts'
import { Icon, type IconName } from './Icon.tsx'

/* ------------------------------------------------------------------ popover */

type PopProps = {
  /** The button that opens it. */
  trigger: ReactElement<{ onClick?: unknown; ref?: unknown; 'aria-expanded'?: boolean; 'aria-haspopup'?: string }>
  children: ReactNode | ((close: () => void) => ReactNode)
  placement?: Placement
  className?: string
  matchWidth?: boolean
  onOpenChange?: (open: boolean) => void
}

/** Anything that floats next to a button. Closes on an outside click or Escape. */
export function Popover({ trigger, children, placement = 'bottom-start', className = '', matchWidth, onOpenChange }: PopProps) {
  const [open, setOpen] = useState(false)
  const wrap = useRef<HTMLSpanElement>(null)
  const anchor = useRef<HTMLElement | null>(null)
  const pop = useRef<HTMLDivElement>(null)
  useFloating(anchor, pop, open, placement, { matchWidth })

  const change = (next: boolean) => {
    setOpen(next)
    onOpenChange?.(next)
  }
  useEffect(() => {
    const el = pop.current
    if (!open || !el) return
    el.showPopover?.()
    const sync = (e: Event) => (e as ToggleEvent).newState === 'closed' && change(false)
    el.addEventListener('toggle', sync)
    return () => el.removeEventListener('toggle', sync)
  }, [open])

  return (
    <span ref={wrap} style={{ display: 'contents' }}>
      {cloneElement(trigger, {
        'aria-expanded': open,
        'aria-haspopup': 'dialog',
        onPointerDown: (e: React.PointerEvent) => {
          // the browser closes the popover on pointer down; remember that so the click does not reopen it
          ;(e.currentTarget as HTMLElement).dataset.was = open ? '1' : ''
        },
        onClick: (e: React.MouseEvent<HTMLElement>) => {
          anchor.current = e.currentTarget
          const was = e.currentTarget.dataset.was === '1'
          e.currentTarget.dataset.was = ''
          change(!was && !open)
        },
      } as object)}
      {open && (
        <motion.div ref={pop} popover="auto" className={`pop ${className}`} initial={{ opacity: 0, y: -4 }} animate={{ opacity: 1, y: 0 }} transition={{ duration: 0.14, ease: [0.2, 0.8, 0.2, 1] }}>
          {typeof children === 'function' ? children(() => pop.current?.hidePopover?.()) : children}
        </motion.div>
      )}
    </span>
  )
}

/* --------------------------------------------------------------------- menu */

export type MenuItem =
  | { label: ReactNode; icon?: IconName; onSelect: () => void; danger?: boolean; disabled?: boolean; end?: ReactNode; hidden?: boolean }
  | { title: string; hidden?: boolean }
  | { separator: true; hidden?: boolean }

export function Menu({ trigger, items, placement = 'bottom-end' }: { trigger: PopProps['trigger']; items: MenuItem[]; placement?: Placement }) {
  const box = useRef<HTMLDivElement>(null)
  const move = (e: React.KeyboardEvent) => {
    const list = [...(box.current?.querySelectorAll<HTMLButtonElement>('button:not(:disabled)') ?? [])]
    const at = list.indexOf(document.activeElement as HTMLButtonElement)
    const to = { ArrowDown: at + 1, ArrowUp: at - 1, Home: 0, End: list.length - 1 }[e.key]
    if (to == null) return
    e.preventDefault()
    list[(to + list.length) % list.length]?.focus()
  }
  return (
    <Popover trigger={trigger} placement={placement} onOpenChange={(o) => o && requestAnimationFrame(() => box.current?.querySelector<HTMLButtonElement>('button:not(:disabled)')?.focus({ preventScroll: true }))}>
      {(close) => (
        <div ref={box} className="menu" role="menu" onKeyDown={move}>
          {items
            .filter((i) => !i.hidden)
            .map((i, n) =>
              'separator' in i ? (
                <div key={n} className="menu-sep" role="separator" />
              ) : 'title' in i ? (
                <div key={n} className="menu-title">
                  {i.title}
                </div>
              ) : (
                <button
                  key={n}
                  type="button"
                  role="menuitem"
                  className="menu-item"
                  data-danger={i.danger || undefined}
                  disabled={i.disabled}
                  onClick={() => {
                    close()
                    i.onSelect()
                  }}
                >
                  {i.icon && <Icon name={i.icon} size={19} />}
                  {i.label}
                  {i.end && <span className="end">{i.end}</span>}
                </button>
              ),
            )}
        </div>
      )}
    </Popover>
  )
}

/* -------------------------------------------------------- dialog and drawer */

type SheetProps = {
  open: boolean
  onClose: () => void
  title: ReactNode
  sub?: ReactNode
  /** Something to the left of the title, usually an avatar. */
  lead?: ReactNode
  children: ReactNode
  /** Buttons. Put the main one last. */
  footer?: ReactNode
  width?: number
  /** Ask before closing when there are unsaved changes. Without it, a form asks once something was entered. */
  dirty?: boolean
  /** Submit the form with Enter. */
  onSubmit?: () => void
}

function Sheet({ kind, open, onClose, title, sub, lead, children, footer, width, dirty, onSubmit }: SheetProps & { kind: 'drawer' | 'dialog' }) {
  const ref = useRef<HTMLDialogElement>(null)
  const id = useId()
  const asking = useRef(false)
  const touched = useRef(false)
  useEffect(() => void (touched.current = false), [open])

  const leave = async () => {
    if (asking.current) return
    if (dirty ?? touched.current) {
      asking.current = true
      const go = await confirm(leaving)
      asking.current = false
      if (!go) return
    }
    onClose()
  }

  const body = (
    <>
      <header className={`${kind}-head`}>
        {lead}
        <div className="grow">
          <h2 id={id}>{title}</h2>
          {sub && <div className="sub">{sub}</div>}
        </div>
        <IconButton icon="x" label="Close" onClick={leave} />
      </header>
      <div className={`${kind}-body`}>{children}</div>
      {footer && <footer className={`${kind}-foot`}>{footer}</footer>}
    </>
  )

  return createPortal(
    <AnimatePresence>
      {open && (
        <SheetDialog key={id} dialogRef={ref} onLeave={leave} labelledBy={id}>
          <motion.div className="overlay" initial={{ opacity: 0 }} animate={{ opacity: 1 }} exit={{ opacity: 0 }} transition={{ duration: 0.2 }} onPointerDown={leave} />
          <motion.div
            className={kind}
            style={{ '--w': width ? `${width}px` : undefined } as React.CSSProperties}
            initial={kind === 'drawer' ? { x: 48, opacity: 0 } : { y: 12, opacity: 0 }}
            animate={{ x: 0, y: 0, opacity: 1 }}
            exit={kind === 'drawer' ? { x: 40, opacity: 0, transition: { duration: 0.16 } } : { y: 6, opacity: 0, transition: { duration: 0.13 } }}
            transition={{ duration: 0.26, ease: [0.2, 0.8, 0.2, 1] }}
          >
            {onSubmit ? (
              <form
                style={{ display: 'contents' }}
                onInput={() => void (touched.current = true)}
                onSubmit={(e) => {
                  e.preventDefault()
                  e.stopPropagation()
                  onSubmit()
                }}
              >
                {body}
              </form>
            ) : (
              body
            )}
          </motion.div>
        </SheetDialog>
      )}
    </AnimatePresence>,
    document.body,
  )
}

/** The browser's own modal dialog gives us focus trapping, Escape and an inert page for free. */
function SheetDialog({ dialogRef, onLeave, labelledBy, children }: { dialogRef: React.RefObject<HTMLDialogElement | null>; onLeave: () => void; labelledBy: string; children: ReactNode }) {
  useEffect(() => {
    const d = dialogRef.current
    if (!d) return
    if (!d.open) d.showModal()
    // without a marked field the first one of a form, so that nobody types into the Close button
    ;(d.querySelector<HTMLElement>('[data-autofocus]') ?? d.querySelector<HTMLElement>('form :is(input:not([type=file]), select, textarea):not(:disabled)'))?.focus()
    const root = document.documentElement
    const before = root.style.overflow
    root.style.overflow = 'hidden'
    return () => {
      root.style.overflow = before
      if (d.open) d.close()
    }
  }, [dialogRef])
  return (
    <dialog
      ref={dialogRef}
      aria-labelledby={labelledBy}
      style={{ background: 'none', position: 'fixed', inset: 0, width: '100%', height: '100%', overflow: 'visible' }}
      onCancel={(e) => {
        e.preventDefault()
        onLeave()
      }}
    >
      {children}
    </dialog>
  )
}

/** Side sheet: details and edit forms, so people keep their place in the list behind it. */
export const Drawer = (p: SheetProps) => <Sheet kind="drawer" {...p} />
/** Centred dialog: short decisions only. */
export const Dialog = (p: SheetProps) => <Sheet kind="dialog" {...p} />

/* ------------------------------------------------------------------ confirm */

type Ask = {
  title: string
  body?: ReactNode
  /** Names the action, for example "Delete 3 people". Never "OK" or "Yes". */
  action: string
  danger?: boolean
  /** For actions that cannot be undone: the person types this word first. */
  type?: string
}
type Pending = Ask & { done: (ok: boolean) => void }

let pending: Pending | null = null
const watchers = new Set<() => void>()
const poke = () => watchers.forEach((w) => w())
const subscribe = (w: () => void) => {
  watchers.add(w)
  return () => void watchers.delete(w)
}

/** `if (await confirm({ title, action })) ...` */
export function confirm(ask: Ask): Promise<boolean> {
  pending?.done(false)
  return new Promise((done) => {
    pending = { ...ask, done }
    poke()
  })
}

const leaving: Ask = { title: 'Leave without saving?', body: 'What you changed here will be lost.', action: 'Discard changes', danger: true }

let editing = 0
/** Somebody has typed something that is not saved, or works in a dialog. */
export const beingEdited = () => editing > 0 || !!document.querySelector('dialog[open]')

/** For pages with a form of their own: asks before somebody goes elsewhere, reloads or closes the window with unsaved input. */
export function useUnsaved(unsaved: boolean, tab = 'tab') {
  // filters in the address leave the form where it is, another tab of the page does not
  const place = (l: { pathname: string; search: string }) => `${l.pathname} ${new URLSearchParams(l.search).get(tab) ?? ''}`
  const blocker = useBlocker(({ currentLocation, nextLocation }) => unsaved && place(currentLocation) !== place(nextLocation))
  useEffect(() => {
    if (blocker.state === 'blocked') void confirm(leaving).then((go) => (go ? blocker.proceed() : blocker.reset()))
  }, [blocker.state])
  useEffect(() => {
    if (!unsaved) return
    const warn = (e: BeforeUnloadEvent) => e.preventDefault()
    window.addEventListener('beforeunload', warn)
    editing++
    return () => {
      editing--
      window.removeEventListener('beforeunload', warn)
    }
  }, [unsaved])
}

export function ConfirmHost() {
  const now = useSyncExternalStore(subscribe, () => pending)
  const [typed, setTyped] = useState('')
  const shown = useRef<Pending | null>(null)
  if (now) shown.current = now
  const ask = now ?? shown.current
  const finish = (ok: boolean) => {
    now?.done(ok)
    pending = null
    setTyped('')
    poke()
  }
  const blocked = !!ask?.type && typed.trim().toLowerCase() !== ask.type.toLowerCase()
  return (
    <Dialog
      open={!!now}
      onClose={() => finish(false)}
      title={ask?.title ?? ''}
      width={460}
      dirty={false}
      onSubmit={() => !blocked && finish(true)}
      footer={
        <>
          <Button kind="quiet" onClick={() => finish(false)}>
            Cancel
          </Button>
          <Button kind={ask?.danger ? 'danger' : 'primary'} submit disabled={blocked} data-autofocus={ask?.type ? undefined : true}>
            {ask?.action}
          </Button>
        </>
      }
    >
      <div className="stack">
        {ask?.body && <div className="muted">{ask.body}</div>}
        {ask?.type && <TextField label={`Type ${ask.type} to go ahead`} value={typed} onChange={setTyped} autoFocus autoComplete="off" />}
      </div>
    </Dialog>
  )
}

/* -------------------------------------------------------------------- toast */

type Toast = { id: number; text: ReactNode; tone: 'ok' | 'absent' | 'info'; action?: { label: string; onClick: () => void } }
let toasts: Toast[] = []
let nextId = 1

function push(tone: Toast['tone'], text: ReactNode, action?: Toast['action'], ms = action ? 7000 : tone === 'absent' ? 6500 : 3600) {
  const id = nextId++
  toasts = [...toasts.slice(-2), { id, text, tone, action }]
  poke()
  window.setTimeout(() => dismiss(id), ms)
}
function dismiss(id: number) {
  if (!toasts.some((t) => t.id === id)) return
  toasts = toasts.filter((t) => t.id !== id)
  poke()
}

/** Says what just happened, in the words of the button that did it: "Saved", "3 people sent to Head Office". */
export const toast = {
  ok: (text: ReactNode, action?: Toast['action']) => push('ok', text, action),
  error: (text: ReactNode, action?: Toast['action']) => push('absent', text, action),
  info: (text: ReactNode, action?: Toast['action']) => push('info', text, action),
}

export function ToastHost() {
  const list = useSyncExternalStore(subscribe, () => toasts)
  const box = useRef<HTMLDivElement>(null)
  useEffect(() => {
    const el = box.current
    if (!el?.showPopover) return
    // re-enter the top layer so a new toast is visible above an open dialog
    if (el.matches(':popover-open')) el.hidePopover()
    if (list.length) el.showPopover()
  }, [list])
  return (
    <div ref={box} popover="manual" className="toasts" role="status" aria-live="polite" style={{ background: 'none', border: 0, inset: 'auto auto 24px 50%', overflow: 'visible' }}>
      <AnimatePresence initial={false}>
        {list.map((t) => (
          <motion.div key={t.id} layout="position" className="toast" initial={{ opacity: 0, y: 16 }} animate={{ opacity: 1, y: 0 }} exit={{ opacity: 0 }} transition={{ duration: 0.24, ease: [0.2, 0.8, 0.2, 1] }}>
            <Icon name={t.tone === 'ok' ? 'check-circle' : t.tone === 'absent' ? 'warning-circle' : 'info'} size={21} fill data-tone={t.tone} />
            <span className="grow">{t.text}</span>
            {t.action && (
              <button
                type="button"
                onClick={() => {
                  t.action?.onClick()
                  dismiss(t.id)
                }}
              >
                {t.action.label}
              </button>
            )}
            <button type="button" aria-label="Dismiss" onClick={() => dismiss(t.id)}>
              <Icon name="x" size={15} />
            </button>
          </motion.div>
        ))}
      </AnimatePresence>
    </div>
  )
}
