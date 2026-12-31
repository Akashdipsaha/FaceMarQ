// Drawn by tools/logo.mjs. Change it there.
import { useId } from 'react'

const HEAD = 'M21 3.21C25.6 6.2 28.3 10.2 28.5 14.3C28.6 16.2 27.9 17.1 28.3 18.7C28.8 20.5 30.8 22.3 32 24C32.7 25 32.2 25.7 31.1 26C30.4 26.2 30.3 26.6 30.6 27.2C31 28 30.9 28.5 30.2 28.9C30.8 29.4 30.7 30.2 30.1 30.7C29.5 31.2 29.6 31.7 29.8 32.5C30.4 34.9 28.9 36.3 26.4 36.2C23.6 36.1 22.3 36.9 22.1 39C21.95 40.8 22.2 42.9 22.7 44.96A21 21 0 0 1 21 3.21Z'
const RING = 'M29.08 3.62A21 21 0 0 1 41.96 34.89L38.13 31.06A15.8 15.8 0 0 0 30.55 9.62ZM34.89 41.96A21 21 0 0 1 25.1 44.97L24.66 39.79A15.8 15.8 0 0 0 31.06 38.13Z'

/** The FaceMarQ mark. Follows the theme; `tone="white"` is for coloured grounds. */
export function Mark({ size = 30, tone = 'color' }: { size?: number; tone?: 'color' | 'white' }) {
  const id = useId()
  const white = tone === 'white'
  const blue = white ? '#fff' : `url(#${id}b)`
  const green = white ? '#7ff0cb' : `url(#${id}g)`
  return (
    <svg viewBox="2 2 44 44" width={size} height={size} aria-hidden style={{ flex: 'none', display: 'block' }}>
      {!white && (
        <defs>
          <linearGradient id={`${id}b`} x1="8" y1="6" x2="28" y2="44" gradientUnits="userSpaceOnUse">
            <stop style={{ stopColor: 'var(--logo-blue-1)' }} />
            <stop offset="1" style={{ stopColor: 'var(--logo-blue-2)' }} />
          </linearGradient>
          <linearGradient id={`${id}g`} x1="28" y1="4" x2="42" y2="44" gradientUnits="userSpaceOnUse">
            <stop style={{ stopColor: 'var(--logo-green-1)' }} />
            <stop offset="1" style={{ stopColor: 'var(--logo-green-2)' }} />
          </linearGradient>
        </defs>
      )}
      <path fill={blue} d={HEAD} />
      <path fill={green} d={RING} />
      <path d="M35.4 35.4 43 43" stroke={green} strokeWidth="5.2" strokeLinecap="round" />
    </svg>
  )
}

export function Logo({ size = 30 }: { size?: number }) {
  return (
    <>
      <Mark size={size} />
      <span className="word">
        Face<b>MarQ</b>
      </span>
    </>
  )
}
