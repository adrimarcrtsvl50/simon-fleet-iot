import { BrowserRouter, Navigate, Route, Routes } from 'react-router'
import { AuthProvider } from './auth/AuthProvider'
import { RequireAuth, RequireRole } from './auth/guards'
import { AppLayout } from './components/AppLayout'
import { AlertsPage } from './features/alerts/AlertsPage'
import { DashboardPage } from './pages/DashboardPage'
import { LoginPage } from './pages/LoginPage'
import { SyncProvider } from './sync/SyncProvider'

/** Sesión en localStorage; con sesión, IndexedDB se llena por REST y se actualiza por WebSocket. Las pantallas leen esa base. */
export function App() {
  return (
    <BrowserRouter>
      <AuthProvider>
        <SyncProvider>
          <Routes>
            {/* Pública: el login no exige token. */}
            <Route path="/login" element={<LoginPage />} />
            {/* El resto exige sesión. AppLayout es el marco y Outlet pinta la página. */}
            <Route element={<RequireAuth><AppLayout /></RequireAuth>}>
              <Route index element={<DashboardPage />} />
              {/* /alertas solo administradores. El servidor también responde 403 al resto. */}
              <Route path="alertas" element={<RequireRole role="admin"><AlertsPage /></RequireRole>} />
            </Route>
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </SyncProvider>
      </AuthProvider>
    </BrowserRouter>
  )
}
