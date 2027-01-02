import { useEffect, useMemo, useRef, useState } from 'react'
import { useSearchParams } from 'react-router'
import type { CallKind, CallRow, CallsNow, ContactChoice, LinkInfo, PeopleInput, SerialInput, TerminalInput, TerminalRow } from '@/api/terminals'
import { type ApiError, call, fieldError, refresh, useApi, useChoices, useSend } from '@/app/api'
import { useLive } from '@/app/live'
import { Button, Combobox, Empty, Icon, type IconName, IconButton, Note, Pill, SelectField, TextField, count, toast } from '@/ui'
import './terminals.css'
import { modes, moment, states, unitTree } from './words'

/** Filters live in the address, so a list can be bookmarked. Another filter starts at the first page. */
export function useAddress() {
  const [params, setParams] = useSearchParams()
  const set = (patch: Record<string, string | number | readonly (string | number)[] | null | undefined>) =>
    setParams(
      (before) => {
        const next = new URLSearchParams(before)
        if (!('page' in patch)) next.delete('page')
        for (const [k, v] of Object.entries(patch)) {
          next.delete(k)
          if (Array.isArray(v)) for (const x of v) next.append(k, String(x))
          else if (v != null && v !== '') next.set(k, String(v))
        }
        return next
      },
      { replace: true },
    )
  const text = (k: string) => params.get(k) ?? ''
  return { text, number: (k: string) => Number(params.get(k)) || null, numbers: (k: string) => params.getAll(k).map(Number).filter(Boolean), page: Math.max(0, Number(params.get('page')) || 0), set }
}

/** Reloads when a terminal reports something, at most every two seconds. */
export function useFresh(only?: number) {
  const timer = useRef(0)
  const soon = (d: { id?: number; terminal?: number; terminalId?: number }) => {
    const id = d?.id ?? d?.terminal ?? d?.terminalId
    if (timer.current || (only != null && id != null && id !== only)) return
    timer.current = window.setTimeout(() => {
      timer.current = 0
      void refresh('terminals')
    }, 2000)
  }
  useLive('terminal', soon)
  useLive('job', soon)
  useEffect(() => () => window.clearTimeout(timer.current), [])
}

/**
 * Lists with the newest on top: rows that arrive while somebody reads stay out until they are asked for, so nothing slides away.
 * @param view what the list shows; another one starts afresh
 */
export function useHeld<T extends { id: number }>(rows: T[] | undefined, view: string, ready: boolean) {
  const [top, setTop] = useState<{ view: string; id: number } | null>(null)
  const newest = rows?.reduce((most, r) => Math.max(most, r.id), 0) ?? 0
  const limit = top?.view === view ? top.id : null
  if (ready && rows && (limit == null || (limit === 0 && newest > 0))) setTop({ view, id: newest })
  const newer = limit == null ? 0 : (rows?.filter((r) => r.id > limit).length ?? 0)
  // an empty list has nothing to slide away
  const held = newer > 0 && newer < (rows?.length ?? 0)
  return { rows: held ? rows?.filter((r) => r.id <= limit!) : rows, newer: held ? newer : 0, show: () => setTop({ view, id: newest }) }
}

/** Keeps its place in the row of filters, whether there is something new or not. */
export const Newer = ({ n, one, more, onShow }: { n: number; one: string; more: string; onShow: () => void }) => (
  <span className="tm-newer" data-on={n > 0 || undefined} aria-live="polite">
    {n > 0 && (
      <Button kind="tint" size="sm" icon="caret-up" onClick={onShow}>
        {n >= 100 ? 'Many' : count(n)} new {n === 1 ? one : more}
      </Button>
    )}
  </span>
)

/** Text that is searched a moment after the last key. */
export function useSlow(value: string, change: (v: string) => void) {
  const [text, setText] = useState(value)
  const latest = useRef(change)
  latest.current = change
  useEffect(() => setText(value), [value])
  useEffect(() => {
    if (text === value) return
    const t = window.setTimeout(() => latest.current(text), 300)
    return () => window.clearTimeout(t)
  }, [text, value])
  return [text, setText] as const
}

export function Pager({ page, size = 100, total, onPage }: { page: number; size?: number; total: number; onPage: (page: number) => void }) {
  if (total <= size && page === 0) return null
  const last = Math.max(0, Math.ceil(total / size) - 1)
  return (
    <div className="row between grow">
      <span className="muted sm num">
        {count(Math.min(total, page * size + 1))} to {count(Math.min(total, (page + 1) * size))} of {count(total)}
      </span>
      <span className="row">
        <IconButton icon="caret-left" label="Page before" size="sm" disabled={page === 0} onClick={() => onPage(page - 1)} />
        <IconButton icon="caret-right" label="Next page" size="sm" disabled={page >= last} onClick={() => onPage(page + 1)} />
      </span>
    </div>
  )
}

export function State({ t }: { t: TerminalRow }) {
  const s = states[t.state]
  return (
    <Pill tone={s.tone} icon={s.icon} live={t.state === 'Online'}>
      {s.label}
    </Pill>
  )
}

export const LinkOff = ({ link }: { link: LinkInfo | undefined }) =>
  link && !link.enabled ? (
    <Note tone="late">
      <b>This server does not listen for wall devices.</b> That is so while FaceMarQ is only being tried out; installing it turns the connection on (setting <code>Link:Enabled</code>). Until then nothing is received or sent; jobs wait.
    </Note>
  ) : null

export type Draft = { name: string; unitId: number | null; contactId: number | null; mode: TerminalInput['mode']; model: string; alsoUnits: number[] }
export const emptyDraft: Draft = { name: '', unitId: null, contactId: null, mode: 'Automatic', model: '', alsoUnits: [] }

/** Name, place and use of a terminal: the same when installing and when changing. */
export function PlaceFields({ value, onChange, error }: { value: Draft; onChange: (d: Draft) => void; error: ApiError | null }) {
  const choices = useChoices()
  const units = useMemo(() => unitTree(choices?.units), [choices])
  const contacts = useApi<ContactChoice[]>('terminals/contacts').data
  const set = (p: Partial<Draft>) => onChange({ ...value, ...p })
  return (
    <div className="fields">
      <TextField label="Name" value={value.name} onChange={(name) => set({ name })} placeholder="Main gate" hint="People see this name in lists and alerts." error={fieldError(error, 'name')} maxLength={120} />
      <Combobox label="Unit" options={units} value={value.unitId} onChange={(unitId) => set({ unitId, alsoUnits: value.alsoUnits.filter((u) => u !== unitId) })} placeholder="Choose the unit where it hangs" hint="Everyone in this unit is sent to it by itself." error={fieldError(error, 'unitId')} />
      <Combobox label="People of other units who punch here" optional className="full" multiple noun="units" options={units.filter((u) => u.value !== value.unitId)} value={value.alsoUnits} onChange={(alsoUnits) => set({ alsoUnits })} placeholder="None" hint="Their people are sent to this device as well." />
      <SelectField label="Used for" options={modes} value={value.mode} onChange={(mode) => set({ mode })} hint="In or out follows from the order of the punches. Entrance or exit only is noted with each punch." error={fieldError(error, 'mode')} />
      <Combobox label="Contact" optional clearable options={(contacts ?? []).map((c) => ({ value: c.id, label: c.name, hint: c.phone ?? undefined }))} value={value.contactId} onChange={(contactId) => set({ contactId })} placeholder="Nobody" emptyText="No contacts yet" hint="Who to call when it is offline." error={fieldError(error, 'contactId')} />
      <TextField label="Model" optional value={value.model} onChange={(model) => set({ model })} placeholder="As printed on the back" maxLength={60} />
    </div>
  )
}

/** Sending, keeping and removing on one terminal, with its messages. */
export function usePeopleOn<Out>(id: number, action: 'send' | 'remove' | 'keep' | 'enrol', done: (out: Out) => string, after?: () => void) {
  return useSend((employees: number[]) => call<Out>('POST', `terminals/${id}/people/${action}`, { employees } satisfies PeopleInput), { areas: ['terminals'], done, after })
}

export function Copy({ text, label }: { text: string; label: string }) {
  return (
    <span className="tm-copy">
      <b className="num">{text}</b>
      <IconButton
        icon="copy"
        size="sm"
        label={`Copy ${label}`}
        onClick={async () => {
          try {
            await navigator.clipboard.writeText(text)
            toast.ok('Copied.')
          } catch {
            toast.info('The browser did not allow copying. Select the text instead.')
          }
        }}
      />
    </span>
  )
}

export const Retry = ({ error, again }: { error: ApiError; again: () => void }) => (
  <Note tone="absent" action={<Button size="sm" onClick={again}>Try again</Button>}>
    {error.message}
  </Note>
)

const CALLS: Record<CallKind, { icon: IconName; tone?: 'ok' | 'late' | 'absent'; title: (c: CallRow) => string; text: string }> = {
  Connected: { icon: 'check-circle', tone: 'ok', title: (c) => `${c.name} is connected`, text: 'Everything in order.' },
  NotInstalled: { icon: 'plugs', tone: 'late', title: () => 'A device that is not installed', text: 'It reaches FaceMarQ, but no device here has this CPU ID.' },
  Retired: { icon: 'prohibit', tone: 'late', title: (c) => `${c.name} is retired`, text: 'Open it under Devices, Retired, and bring it back to let it in.' },
  Double: { icon: 'warning', tone: 'absent', title: (c) => `A second device says it is ${c.name}`, text: 'Two devices use the same CPU ID from different addresses. The first one was kept.' },
  NoNumber: { icon: 'warning', tone: 'late', title: () => 'A call without a usable CPU ID', text: 'The CPU ID on the device must be 4 to 60 letters or digits. If there is none, this may be no device at all.' },
  Silent: { icon: 'info', title: () => 'A call without a word', text: 'The way to FaceMarQ is open, but nothing was sent. A test of the port looks like this.' },
  Unreadable: { icon: 'warning', tone: 'absent', title: () => 'A call that cannot be read', text: 'The device probably has a communication password. Remove it on the device.' },
}

/** Every call that reached the server and what became of it. While a device is being connected, its number can be taken over. */
export function Heard({ fit }: { fit?: TerminalRow }) {
  const { data, error } = useApi<CallsNow>('terminals/calls', {}, { every: 4000 })
  const take = useSend((serial: string) => call('PUT', `terminals/${fit?.id}/serial`, { serial } satisfies SerialInput), { areas: ['terminals'], done: 'CPU ID saved. It connects with its next call.' })
  if (!data) return error ? <Note tone="absent">{error.message}</Note> : null
  return (
    <div className="stack">
      {data.problems.map((p) => (
        <Note key={p} tone="absent">
          {p}
        </Note>
      ))}
      {data.calls.length === 0 ? (
        <Empty icon="plugs" title="No device has called yet">
          Listening since {moment(data.since)}. A device that has the right Server IP shows up here within a minute or two, even with a wrong CPU ID.
        </Empty>
      ) : (
        <ul className="tm-heard">
          {data.calls.map((c) => {
            const say = CALLS[c.kind]
            return (
              <li key={`${c.kind} ${c.address} ${c.serial}`} data-tone={say.tone}>
                <Icon name={say.icon} size={20} fill />
                <span className="tm-two tm-wrap">
                  <b>{say.title(c)}</b>
                  <small>
                    {c.serial && (
                      <>
                        CPU ID <span className="num">{c.serial}</span>.{' '}
                      </>
                    )}
                    {say.text}
                    {c.began && (
                      <>
                        {' '}
                        It sent: <code>{c.began}</code>
                      </>
                    )}
                  </small>
                </span>
                <span className="tm-two end">
                  <span className="num">{moment(c.at, true)}</span>
                  <small className="num">
                    {c.address}
                    {c.times > 1 && `, ${count(c.times)} times`}
                  </small>
                </span>
                {fit && c.kind === 'NotInstalled' && c.serial && (
                  <Button size="sm" kind="tint" busy={take.isPending} onClick={() => take.mutate(c.serial!)}>
                    This is it
                  </Button>
                )}
              </li>
            )
          })}
        </ul>
      )}
    </div>
  )
}
