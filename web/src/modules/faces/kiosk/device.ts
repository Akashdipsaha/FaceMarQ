import { useEffect, useState } from 'react'
import { type Language, languages } from './words.ts'

/** Choices made for this one device. They stay in its browser. */
export type Prefs = { language: Language; sound: boolean; camera: string | null }
const KEY = 'fm-kiosk'
export const readPrefs = (): Prefs => {
  try {
    return { language: 'en', sound: true, camera: null, ...(JSON.parse(localStorage.getItem(KEY) ?? '{}') as Partial<Prefs>) }
  } catch {
    return { language: 'en', sound: true, camera: null }
  }
}
export function usePrefs() {
  const [prefs, set] = useState(readPrefs)
  return [prefs, (change: Partial<Prefs>) => set((p) => {
    const next = { ...p, ...change }
    localStorage.setItem(KEY, JSON.stringify(next))
    return next
  })] as const
}

/** Keeps the screen on while the page is seen. */
export function useAwake() {
  useEffect(() => {
    let lock: WakeLockSentinel | null = null
    let gone = false
    const hold = async () => {
      if (document.visibilityState !== 'visible' || !navigator.wakeLock) return
      lock = await navigator.wakeLock.request('screen').catch(() => null)
      if (gone) void lock?.release()
    }
    void hold()
    document.addEventListener('visibilitychange', hold)
    return () => {
      gone = true
      document.removeEventListener('visibilitychange', hold)
      void lock?.release()
    }
  }, [])
}

export const fillScreen = () => void document.documentElement.requestFullscreen?.({ navigationUI: 'hide' }).catch(() => null)

let audio: AudioContext | null = null
/** Two soft tones: rising for a punch, one low tone when something has to be done. */
export function tone(good: boolean) {
  try {
    audio ??= new AudioContext()
    void audio.resume()
    for (const [i, hz] of (good ? [660, 880] : [330]).entries()) {
      const at = audio.currentTime + i * 0.13
      const [o, g] = [audio.createOscillator(), audio.createGain()]
      o.frequency.value = hz
      g.gain.setValueAtTime(0, at)
      g.gain.linearRampToValueAtTime(0.16, at + 0.02)
      g.gain.exponentialRampToValueAtTime(0.001, at + 0.32)
      o.connect(g).connect(audio.destination)
      o.start(at)
      o.stop(at + 0.34)
    }
  } catch {
    // a device without sound still shows everything
  }
}

/** Speaks with a voice that is on the device. Voices that need the internet are left alone. */
export function speak(text: string, language: Language) {
  const all = window.speechSynthesis?.getVoices() ?? []
  const want = languages.find((l) => l.key === language)!.voice
  const voice = all.find((v) => v.localService && v.lang.toLowerCase().startsWith(want) && /in/i.test(v.lang.slice(3))) ?? all.find((v) => v.localService && v.lang.toLowerCase().startsWith(want))
  if (!voice) return
  const u = new SpeechSynthesisUtterance(text)
  ;[u.voice, u.lang, u.rate] = [voice, voice.lang, 0.95]
  speechSynthesis.cancel()
  speechSynthesis.speak(u)
}

/** Keeps the page on the device, so that it opens without a network. */
export async function keepPage() {
  if (!('serviceWorker' in navigator)) return
  try {
    await navigator.serviceWorker.register('/api/faces/kiosk/worker.js', { scope: '/kiosk', updateViaCache: 'none' })
    void navigator.storage?.persist?.()
    const first = !navigator.serviceWorker.controller
    if (first) await new Promise((r) => navigator.serviceWorker.addEventListener('controllerchange', r, { once: true }))
    // what was loaded before the worker was in charge has to pass through it once
    if (first) {
      const seen = performance.getEntriesByType('resource').map((e) => e.name).filter((n) => n.startsWith(location.origin) && !n.includes('/api/'))
      for (const address of new Set([`${location.origin}/kiosk`, ...seen])) await fetch(address).catch(() => null)
    }
  } catch {
    // without it the page still works, as long as there is a network
  }
}

/** The device in a few words, such as "Android, Chrome". */
export const deviceName = () => {
  const a = navigator.userAgent
  const system = /Android/.test(a) ? 'Android' : /iPad|iPhone/.test(a) || (/Mac/.test(a) && navigator.maxTouchPoints > 1) ? 'iPad or iPhone' : /Windows/.test(a) ? 'Windows' : /CrOS/.test(a) ? 'ChromeOS' : /Mac/.test(a) ? 'Mac' : /Linux/.test(a) ? 'Linux' : 'Device'
  const browser = /Edg\//.test(a) ? 'Edge' : /SamsungBrowser/.test(a) ? 'Samsung Internet' : /Firefox/.test(a) ? 'Firefox' : /Chrome|CriOS/.test(a) ? 'Chrome' : /Safari/.test(a) ? 'Safari' : 'browser'
  return `${system}, ${browser}`
}
