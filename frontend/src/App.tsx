import { BrowserRouter, Navigate, Route, Routes } from 'react-router'
import { AuthProvider } from './auth/AuthProvider'
import { RequireAuth, RequireRole } from './auth/guards'
import { AppLayout } from './components/AppLayout'
import { AlertsPage } from './features/alerts/AlertsPage'
import { DashboardPage } from './pages/DashboardPage'
import { LoginPage } from './pages/LoginPage'
import { SyncProvider } from './sync/SyncProvider'

/**
 * Árbol de la aplicación web.
 *
 * AuthProvider guarda la sesión (JWT en localStorage).
 * SyncProvider, solo con sesión, llena IndexedDB por REST y la mantiene al día por WebSocket.
 * Las pantallas no llaman a la API: leen de esa base local, así siguen funcionando sin red.
 */
export function App() {
  return (
    <BrowserRouter>
      <AuthProvider>
        <SyncProvider>
          <Routes>
            {/* Pública: el login no exige token. */}
            <Route path="/login" element={<LoginPage />} />
            {/* El resto exige sesión. AppLayout es el marco (barra, avisos) y Outlet pinta la página. */}
            <Route
              element={
                <RequireAuth>
                  <AppLayout />
                </RequireAuth>
              }
            >
              {/* /  Mapa y lista de la flota. */}
              <Route index element={<DashboardPage />} />
              {/* /alertas  Solo administradores. El servidor también rechaza a los demás con 403. */}
              <Route
                path="alertas"
                element={
                  <RequireRole role="admin">
                    <AlertsPage />
                  </RequireRole>
                }
              />
            </Route>
            {/* Cualquier otra URL vuelve al panel. */}
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </SyncProvider>
      </AuthProvider>
    </BrowserRouter>
  )
}
