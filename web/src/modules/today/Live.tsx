import { AnimatePresence, motion } from 'motion/react'
import { useEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import type { LivePage, LivePunch } from '@/api/today'
import { file, useApi } from '@/app/api'
import { useLive } from '@/app/live'
import { showDay, today } from '@/lib/dates'
import { Avatar, Button, Empty, Icon, IconButton, Mark, Note, Num, Page, Pill, Skeleton, Switch, count, hhmm } from '@/ui'
import { REFUSED, UnitFilter, brief, refusedIcon, reload, useAddress, useNow, useThrottled } from './parts.tsx'

/** Newest first, always. While somebody reads further down or points at the list, new ones wait above it. */
export default function Live() {
  const a = useAddress()
  const wall = a.get('wall') === 'true'
  const onlyRefused = a.get('refused') === 'true'
  const { data, error } = useApi<LivePage>('today/live', { unit: a.units, refused: onlyRefused, take: wall ? 14 : 60 }, { every: 30_000 })
  const again = useThrottled(() => reload('live'), 900)
  useLive('punch', again)

  const [held, setHeld] = useState<LivePunch[] | null>(null)
  const scroller = useRef<HTMLDivElement>(null)
  const rows = held ?? data?.rows
  const waiting = held && data ? data.rows.findIndex((r) => r.key === held[0]?.key) : 0
  const news = waiting < 0 ? data!.rows.length : waiting
  // another filter shows another list
  const filter = `${a.units.join()}|${onlyRefused}|${wall}`
  useEffect(() => setHeld(null), [filter])
  const hold = (on: boolean) => {
    if (on) setHeld((h) => h ?? data?.rows ?? null)
    else if ((scroller.current?.scrollTop ?? 0) < 8) setHeld(null)
  }

  if (wall) return <Wall data={data} error={!!error} onClose={() => a.set({ wall: null })} />
  return (
    <Page
      title="Live punches"
      lead={data ? (error ? `Not updated since ${data.asOf.slice(11, 16)}` : 'The newest punch comes first, a moment after it was made.') : 'The newest punch comes first.'}
      actions={
        <>
          <UnitFilter />
          <Button size="sm" kind="primary" icon="arrows-out" onClick={() => void openWall(() => a.set({ wall: 'true' }))}>
            Full screen
          </Button>
        </>
      }
    >
      {error && !data ? (
        <Note tone="absent">{error.message}</Note>
      ) : (
        <div className="td-live">
          <div className="stack td-col">
            <Newest row={rows?.[0]} loading={!data} />
            <div className="td-pair">
              <div className="panel td-count">
                <b className="num">
                  <Num value={data?.arrived} />
                </b>
                <span>arrived today</span>
              </div>
              <div className="panel td-count">
                <b className="num">
                  <Num value={data?.inside} />
                </b>
                <span>inside now</span>
              </div>
            </div>
            <div className="panel td-switch">
              <Switch label="Only refused punches" hint="Unknown faces and numbers, blocked people" checked={onlyRefused} onChange={(on) => a.set({ refused: on ? 'true' : null })} />
            </div>
          </div>
          <section className="panel clip td-feed" aria-label="Newest punches" onPointerEnter={(e) => e.pointerType === 'mouse' && hold(true)} onPointerLeave={() => hold(false)}>
            <div className="td-news" data-on={!!held && news > 0}>
              <Button
                size="sm"
                kind="primary"
                icon="arrow-up"
                tabIndex={held && news > 0 ? 0 : -1}
                onClick={() => {
                  scroller.current?.scrollTo({ top: 0 })
                  setHeld(null)
                }}
              >
                {news === 1 ? '1 new punch' : `${count(news)} new punches`}
              </Button>
            </div>
            <div className="td-scroll" ref={scroller} onScroll={(e) => (e.currentTarget.scrollTop > 8 ? hold(true) : e.currentTarget.matches(':hover') || hold(false))}>
              {!rows ? (
                <div className="stack" style={{ padding: 16, gap: 10 }}>
                  {Array.from({ length: 9 }, (_, i) => (
                    <Skeleton key={i} h={46} r={10} />
                  ))}
                </div>
              ) : !rows.length ? (
                <Empty icon="broadcast" title={onlyRefused ? 'Nothing was refused' : 'No punch in the last 24 hours'}>
                  {onlyRefused ? 'Every punch of the last 24 hours could be counted.' : 'Punches appear here as soon as a terminal sends them.'}
                </Empty>
              ) : (
                <Rows rows={rows} />
              )}
            </div>
          </section>
        </div>
      )}
    </Page>
  )
}

const status = (r: LivePunch) =>
  r.refused ? (
    <Pill tone="absent" icon={refusedIcon(r.refused)}>
      {REFUSED[r.refused]}
    </Pill>
  ) : r.direction === 'Out' ? (
    <Pill icon="sign-out">Out</Pill>
  ) : r.lateMinutes ? (
    <Pill tone="late" icon="sign-in">
      In, {brief(r.lateMinutes)} late
    </Pill>
  ) : (
    <Pill tone="ok" icon="sign-in">
      In
    </Pill>
  )
const nameOf = (r: LivePunch) => r.name ?? 'Unknown'

function Rows({ rows }: { rows: LivePunch[] }) {
  return (
    <ol className="td-rows">
      <AnimatePresence initial={false} mode="popLayout">
        {rows.map((r) => (
          <motion.li key={r.key} layout="position" initial={{ opacity: 0, y: -14 }} animate={{ opacity: 1, y: 0 }} exit={{ opacity: 0 }} transition={{ duration: 0.24, ease: [0.25, 0.7, 0.25, 1] }}>
            <time className="num" dateTime={r.at}>
              {r.at.slice(11, 19)}
              {r.at.slice(0, 10) !== today() && <small>{showDay(r.at, 'short')}</small>}
            </time>
            <Avatar name={r.employeeId ? (r.name ?? '?') : '?'} src={file(r.photoId)} size={42} />
            <span className="td-two grow">
              <b className="truncate">{nameOf(r)}</b>
              <span className="truncate">{[r.unit, r.department].filter(Boolean).join(', ')}</span>
            </span>
            <span className="td-where truncate">{r.terminal ?? 'Phone or by hand'}</span>
            <span className="td-status">{status(r)}</span>
          </motion.li>
        ))}
      </AnimatePresence>
    </ol>
  )
}

function Newest({ row, loading, big }: { row: LivePunch | undefined; loading: boolean; big?: boolean }) {
  return (
    <section className="panel td-newest" data-big={big || undefined} aria-label="Newest punch">
      <AnimatePresence initial={false}>
        {row ? (
          <motion.div key={row.key} className="td-newest-in" initial={{ opacity: 0, scale: 0.985 }} animate={{ opacity: 1, scale: 1 }} exit={{ opacity: 0 }} transition={{ duration: 0.26, ease: [0.25, 0.7, 0.25, 1] }}>
            <Avatar name={row.employeeId ? (row.name ?? '?') : '?'} src={file(row.photoId)} size={big ? 260 : 148} />
            <h2>{nameOf(row)}</h2>
            <p>{[row.unit, row.department].filter(Boolean).join(', ') || ' '}</p>
            <strong className="num">{row.at.slice(11, 16)}</strong>
            {status(row)}
            <p className="faint">{row.terminal ?? 'Phone or by hand'}</p>
          </motion.div>
        ) : (
          <div className="td-newest-in" key="none">
            {loading ? <Skeleton w={148} h={148} r={999} /> : <Icon name="broadcast" size={48} />}
            <p className="muted">{loading ? '' : 'Waiting for the next punch'}</p>
          </div>
        )}
      </AnimatePresence>
    </section>
  )
}

/** The page changes first: a browser that refuses full screen still shows the wall. */
async function openWall(show: () => void) {
  show()
  await document.documentElement.requestFullscreen?.().catch(() => undefined)
}

/** For a monitor at the gate: large, quiet, and without anything to press. */
function Wall({ data, error, onClose }: { data: LivePage | undefined; error: boolean; onClose: () => void }) {
  const now = useNow()
  const close = useRef(onClose)
  close.current = onClose
  useEffect(() => {
    let lock: WakeLockSentinel | undefined
    let gone = false
    const awake = () => {
      if (document.visibilityState === 'visible') void navigator.wakeLock?.request('screen').then((l) => (gone ? void l.release() : (lock = l)), () => undefined)
    }
    awake()
    const left = () => !document.fullscreenElement && close.current()
    const key = (e: KeyboardEvent) => e.key === 'Escape' && close.current()
    document.addEventListener('visibilitychange', awake)
    document.addEventListener('fullscreenchange', left)
    document.addEventListener('keydown', key)
    const before = document.documentElement.style.overflow
    document.documentElement.style.overflow = 'hidden'
    return () => {
      gone = true
      void lock?.release()
      document.removeEventListener('visibilitychange', awake)
      document.removeEventListener('fullscreenchange', left)
      document.removeEventListener('keydown', key)
      document.documentElement.style.overflow = before
      if (document.fullscreenElement) void document.exitFullscreen().catch(() => undefined)
    }
  }, [])
  return createPortal(
    <div className="td-wall">
      <header>
        <Mark size={40} />
        <span className="td-two">
          <b>{hhmm(now)}</b>
          <span>{showDay(today(), 'long')}</span>
        </span>
        <span className="grow" />
        {error && <Pill tone="miss">No contact with the server</Pill>}
        <span className="td-wall-count">
          <b className="num">
            <Num value={data?.arrived} />
          </b>
          arrived today
        </span>
        <span className="td-wall-count">
          <b className="num">
            <Num value={data?.inside} />
          </b>
          inside now
        </span>
        <IconButton icon="arrows-in" label="Leave full screen" onClick={onClose} />
      </header>
      <main>
        <Newest row={data?.rows[0]} loading={!data} big />
        <section className="panel clip td-feed">{data && <Rows rows={data.rows.slice(1, 14)} />}</section>
      </main>
    </div>,
    document.body,
  )
}
