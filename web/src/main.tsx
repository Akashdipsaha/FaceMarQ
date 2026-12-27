import '@fontsource-variable/anek-latin/wdth.css'
import '@fontsource-variable/anek-bangla/wdth.css'
import '@fontsource-variable/anek-devanagari/wdth.css'
import './styles/index.css'
import { QueryClientProvider } from '@tanstack/react-query'
import { MotionConfig } from 'motion/react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router'
import { queries } from './app/api'
import { App } from './app/App'
import { ConfirmHost, ToastHost } from './ui'

createRoot(document.getElementById('root')!).render(
  <QueryClientProvider client={queries}>
    <MotionConfig reducedMotion="user">
      <BrowserRouter>
        <App />
        <ConfirmHost />
        <ToastHost />
      </BrowserRouter>
    </MotionConfig>
  </QueryClientProvider>,
)
