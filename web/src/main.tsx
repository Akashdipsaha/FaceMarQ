import '@fontsource-variable/anek-latin/wdth.css'
import '@fontsource-variable/anek-bangla/wdth.css'
import '@fontsource-variable/anek-devanagari/wdth.css'
import './styles/index.css'
import { QueryClientProvider } from '@tanstack/react-query'
import { MotionConfig } from 'motion/react'
import { createRoot } from 'react-dom/client'
import { RouterProvider } from 'react-router/dom'
import { queries } from './app/api'
import { router } from './app/router'
import { startAgain } from './app/version'
import { ConfirmHost, ToastHost } from './ui'

// Somebody still had the old pages open when FaceMarQ was updated: their parts are gone from the server. At most once a minute.
addEventListener('vite:preloadError', () => {
  if (Date.now() - Number(sessionStorage.getItem('fm-reloaded')) < 60_000) return
  sessionStorage.setItem('fm-reloaded', String(Date.now()))
  void startAgain()
})

// Text would change its width when the font arrives, so wait for it, but never longer than half a second.
await Promise.race([document.fonts.load('500 16px "Anek Latin Variable"'), new Promise((r) => setTimeout(r, 500))])

createRoot(document.getElementById('root')!).render(
  <QueryClientProvider client={queries}>
    <MotionConfig reducedMotion="user">
      <RouterProvider router={router} />
      <ConfirmHost />
      <ToastHost />
    </MotionConfig>
  </QueryClientProvider>,
)
