import { type RefObject, useLayoutEffect } from 'react'

export type Placement = 'bottom-start' | 'bottom-end' | 'bottom' | 'top' | 'right'

/**
 * Keeps a floating element next to its anchor and inside the window. The element is expected to be
 * position: fixed (menus and lists use the Popover API, so they sit above dialogs too).
 */
export function useFloating(anchor: RefObject<HTMLElement | null>, float: RefObject<HTMLElement | null>, open: boolean, placement: Placement, opts: { gap?: number; matchWidth?: boolean } = {}) {
  const { gap = 6, matchWidth = false } = opts
  useLayoutEffect(() => {
    if (!open) return
    const place = () => {
      const a = anchor.current?.getBoundingClientRect()
      const f = float.current
      if (!a || !f) return
      f.style.position = 'fixed'
      f.style.margin = '0'
      if (matchWidth) f.style.minWidth = `${a.width}px`
      const w = f.offsetWidth
      const h = f.offsetHeight
      const vw = document.documentElement.clientWidth
      const vh = window.innerHeight
      let x = placement === 'bottom-end' ? a.right - w : placement === 'bottom-start' ? a.left : a.left + a.width / 2 - w / 2
      let y = placement === 'top' ? a.top - h - gap : a.bottom + gap
      if (placement === 'right') {
        x = a.right + gap
        y = a.top + a.height / 2 - h / 2
      } else if (placement === 'top' && y < 8) y = a.bottom + gap
      else if (placement !== 'top' && y + h > vh - 8 && a.top - h - gap > 8) y = a.top - h - gap
      x = Math.max(8, Math.min(x, vw - w - 8))
      y = Math.max(8, Math.min(y, vh - h - 8))
      f.style.left = `${Math.round(x)}px`
      f.style.top = `${Math.round(y)}px`
    }
    place()
    const watch = new ResizeObserver(place)
    if (float.current) watch.observe(float.current)
    window.addEventListener('scroll', place, true)
    window.addEventListener('resize', place)
    return () => {
      watch.disconnect()
      window.removeEventListener('scroll', place, true)
      window.removeEventListener('resize', place)
    }
  }, [anchor, float, open, placement, gap, matchWidth])
}
