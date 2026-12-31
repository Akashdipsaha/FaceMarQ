import { type RefObject, useEffect, useRef, useState } from 'react'

export type CameraState = 'starting' | 'live' | 'denied' | 'missing' | 'insecure'
export type CameraChoice = { id: string; label: string }

/**
 * Shows the camera in a video element. Comes back by itself when the camera was unplugged or another program had it.
 * `flip` is true for cameras that look at the person: people expect a mirror there.
 */
export function useCamera(video: RefObject<HTMLVideoElement | null>, on: boolean, device?: string | null) {
  const [state, setState] = useState<CameraState>('starting')
  const [flip, setFlip] = useState(true)
  const [cameras, setCameras] = useState<CameraChoice[]>([])
  const [again, setAgain] = useState(0)
  const failed = useRef(0)

  useEffect(() => {
    if (!on) return
    if (!isSecureContext || !navigator.mediaDevices) return setState('insecure')
    let stream: MediaStream | null = null
    let gone = false
    let timer = 0
    const retry = (after: number) => (timer = window.setTimeout(() => !gone && setAgain((n) => n + 1), after))
    const size = { width: { ideal: 1280 }, height: { ideal: 720 }, frameRate: { ideal: 24 } }
    navigator.mediaDevices.getUserMedia({ audio: false, video: device ? { ...size, deviceId: { ideal: device } } : { ...size, facingMode: 'user' } }).then(
      async (s) => {
        if (gone) return s.getTracks().forEach((t) => t.stop())
        stream = s
        failed.current = 0
        const track = s.getVideoTracks()[0]!
        track.onended = () => {
          setState('missing')
          retry(1500)
        }
        setFlip(track.getSettings().facingMode !== 'environment')
        const all = await navigator.mediaDevices.enumerateDevices()
        if (gone) return
        setCameras(all.filter((d) => d.kind === 'videoinput').map((d, i) => ({ id: d.deviceId, label: d.label || `Camera ${i + 1}` })))
        const v = video.current
        if (!v) return
        v.srcObject = s
        await v.play().catch(() => null)
        if (!gone) setState('live')
      },
      (e: DOMException) => {
        if (gone) return
        setState(e.name === 'NotAllowedError' ? 'denied' : 'missing')
        if (e.name !== 'NotAllowedError') retry(Math.min(30_000, 2000 * 2 ** failed.current++))
      },
    )
    return () => {
      gone = true
      clearTimeout(timer)
      stream?.getTracks().forEach((t) => t.stop())
    }
  }, [on, device, again, video])

  return { state, flip, cameras, retry: () => (setState('starting'), setAgain((n) => n + 1)) }
}
