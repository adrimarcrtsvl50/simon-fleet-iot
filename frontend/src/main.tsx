import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { registerSW } from 'virtual:pwa-register'
import { App } from './App'
import './index.css'

// Service worker: guarda en caché la propia aplicación y las teselas del mapa para poder abrirla
// sin conexión. Los datos de la flota no pasan por aquí: viven en IndexedDB.
registerSW({ immediate: true })

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
