import { useEffect, useRef, useState } from 'react'
import { call, fieldError, useSend } from '@/app/api'
import { Button, Dialog, FileDrop, Note, TextField, toast } from '@/ui'

const SIDE = 640

type Shot = { src: string; image: HTMLImageElement }
/** Where the middle of the frame is on the picture, from 0 to 1, and how close it is. */
type Look = { x: number; y: number; zoom: number }

const load = (src: string) =>
  new Promise<HTMLImageElement>((ok, no) => {
    const i = new Image()
    i.onload = () => ok(i)
    i.onerror = no
    i.src = src
  })

/** Choose, move and cut a photo. The browser makes it small, so a phone picture is not sent whole. */
export function PhotoDialog({ id, name, photo, onClose }: { id: number; name: string; photo: string | null; onClose: () => void }) {
  const [shot, setShot] = useState<Shot | null>(null)
  const [look, setLook] = useState<Look>({ x: 0.5, y: 0.5, zoom: 1 })
  const frame = useRef<HTMLDivElement>(null)
  const drag = useRef<{ x: number; y: number; from: Look } | null>(null)
  useEffect(() => () => void (shot && URL.revokeObjectURL(shot.src)), [shot])

  const choose = async (f: File) => {
    const src = URL.createObjectURL(f)
    try {
      const image = await load(src)
      if (Math.min(image.naturalWidth, image.naturalHeight) < 120) {
        toast.error('This picture is too small. Choose one of at least 120 by 120 points.')
        return URL.revokeObjectURL(src)
      }
      setShot({ src, image })
      setLook({ x: 0.5, y: image.naturalHeight > image.naturalWidth ? 0.4 : 0.5, zoom: 1 })
    } catch {
      URL.revokeObjectURL(src)
      toast.error('This file cannot be read as a picture. Choose a JPEG or PNG file.')
    }
  }

  // the cut is a square whose side is the shorter side of the picture, divided by the zoom
  const cut = (() => {
    if (!shot) return null
    const { naturalWidth: w, naturalHeight: h } = shot.image
    const side = Math.min(w, h) / look.zoom
    const left = Math.max(0, Math.min(w - side, look.x * w - side / 2))
    const top = Math.max(0, Math.min(h - side, look.y * h - side / 2))
    return { w, h, side, left, top }
  })()
  const move = (dx: number, dy: number, from: Look) => {
    const box = frame.current?.clientWidth ?? 300
    if (!cut) return
    const half = { x: cut.side / 2 / cut.w, y: cut.side / 2 / cut.h }
    const hold = (v: number, m: number) => Math.max(m, Math.min(1 - m, v))
    setLook({ ...from, x: hold(from.x - (dx / box) * (cut.side / cut.w), half.x), y: hold(from.y - (dy / box) * (cut.side / cut.h), half.y) })
  }

  const save = useSend<void>(
    async () => {
      if (!shot || !cut) return
      const canvas = document.createElement('canvas')
      canvas.width = canvas.height = Math.min(SIDE, Math.round(cut.side))
      const pen = canvas.getContext('2d')!
      pen.fillStyle = '#fff'
      pen.fillRect(0, 0, canvas.width, canvas.height)
      pen.imageSmoothingQuality = 'high'
      pen.drawImage(shot.image, cut.left, cut.top, cut.side, cut.side, 0, 0, canvas.width, canvas.height)
      const blob = await new Promise<Blob | null>((ok) => canvas.toBlob(ok, 'image/jpeg', 0.88))
      const form = new FormData()
      form.append('file', blob!, 'photo.jpg')
      await call('POST', `people/${id}/photo`, form)
    },
    { areas: ['people', 'choices'], done: 'Photo saved', after: onClose },
  )
  const remove = useSend<void>(() => call('DELETE', `people/${id}/photo`), { areas: ['people', 'choices'], done: 'Photo removed', after: onClose })

  return (
    <Dialog
      open
      title={`Photo of ${name}`}
      sub="For lists and the profile. The face for terminals is enrolled separately."
      width={460}
      onClose={onClose}
      footer={
        <>
          {photo && !shot && (
            <Button kind="danger-quiet" icon="trash" busy={remove.isPending} onClick={() => remove.mutate()}>
              Remove photo
            </Button>
          )}
          {shot && (
            <Button kind="quiet" onClick={() => setShot(null)}>
              Choose another
            </Button>
          )}
          <Button kind="primary" disabled={!shot} busy={save.isPending} onClick={() => save.mutate()}>
            Save photo
          </Button>
        </>
      }
    >
      {!shot || !cut ? (
        <div className="stack">
          {photo && <img className="photo-now" src={photo} alt={name} />}
          <FileDrop accept="image/*" title={photo ? 'Drop a new picture here' : 'Drop a picture here'} hint="JPEG or PNG. On a phone you can take one now." onFile={(f) => void choose(f)} />
        </div>
      ) : (
        <div className="stack" style={{ gap: 12 }}>
          <div
            ref={frame}
            className="crop"
            tabIndex={0}
            role="group"
            aria-label="Drag the picture, or use the arrow keys, until the face is in the middle"
            onPointerDown={(e) => {
              e.currentTarget.setPointerCapture(e.pointerId)
              drag.current = { x: e.clientX, y: e.clientY, from: look }
            }}
            onPointerMove={(e) => drag.current && move(e.clientX - drag.current.x, e.clientY - drag.current.y, drag.current.from)}
            onPointerUp={() => (drag.current = null)}
            onPointerCancel={() => (drag.current = null)}
            onKeyDown={(e) => {
              const step = { ArrowLeft: [12, 0], ArrowRight: [-12, 0], ArrowUp: [0, 12], ArrowDown: [0, -12] }[e.key]
              if (step) (e.preventDefault(), move(step[0]!, step[1]!, look))
            }}
          >
            <img src={shot.src} alt="" draggable={false} style={{ width: `${(cut.w / cut.side) * 100}%`, left: `${(-cut.left / cut.side) * 100}%`, top: `${(-cut.top / cut.side) * 100}%` }} />
          </div>
          <input className="zoom" type="range" aria-label="Closer" min={1} max={4} step={0.02} value={look.zoom} onChange={(e) => setLook({ ...look, zoom: Number(e.target.value) })} />
          <p className="muted sm center">Drag the picture until the face is in the middle.</p>
        </div>
      )}
    </Dialog>
  )
}

export function PinDialog({ id, name, has, onClose }: { id: number; name: string; has: boolean; onClose: () => void }) {
  const [pin, setPin] = useState('')
  const [again, setAgain] = useState('')
  const [differs, setDiffers] = useState(false)
  const save = useSend<string | null>((p) => call('PUT', `people/${id}/pin`, { pin: p }), { areas: ['people'], done: (_, p) => (p ? 'PIN saved' : 'PIN removed'), after: onClose })
  const digits = (v: string) => v.replace(/\D/g, '').slice(0, 8)
  return (
    <Dialog
      open
      title={`Kiosk PIN for ${name}`}
      width={430}
      onClose={onClose}
      onSubmit={() => (pin !== again ? setDiffers(true) : save.mutate(pin))}
      footer={
        <>
          {has && (
            <Button kind="danger-quiet" busy={save.isPending} onClick={() => save.mutate(null)}>
              Remove PIN
            </Button>
          )}
          <Button kind="primary" submit busy={save.isPending} disabled={!pin}>
            Save PIN
          </Button>
        </>
      }
    >
      <div className="stack">
        <p className="muted">With a PIN this person can punch on a kiosk when their face is not recognised.</p>
        <TextField label={has ? 'New PIN' : 'PIN'} hint="4 to 8 digits" type="password" inputMode="numeric" autoComplete="new-password" value={pin} onChange={(v) => setPin(digits(v))} error={fieldError(save.error, 'pin')} />
        <TextField label="Once more" type="password" inputMode="numeric" autoComplete="new-password" value={again} onChange={(v) => (setAgain(digits(v)), setDiffers(false))} error={differs ? 'The two are not the same.' : undefined} />
        {has && <Note>There is already a PIN. It cannot be shown, only replaced.</Note>}
      </div>
    </Dialog>
  )
}
