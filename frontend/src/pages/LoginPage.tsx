import { useState, type SubmitEvent } from 'react'
import { Navigate, useLocation, useNavigate } from 'react-router'
import { ApiError, NetworkError } from '../api/client'
import { useAuth } from '../auth/useAuth'
import { OfflineIcon, TruckIcon, WarningIcon } from '../components/Icons'

/** Traduce el fallo del login a un texto para la persona. El 401 es genérico a propósito (no dice si falló el correo). */
function describe(error: unknown): string {
  if (error instanceof NetworkError) {
    return 'No hay conexión con el servidor. Para iniciar sesión necesitas estar en línea.'
  }
  if (error instanceof ApiError) {
    if (error.status === 401) return 'Correo o contraseña incorrectos.'
    if (error.status === 429) return 'Demasiados intentos. Espera un minuto y vuelve a probar.'
  }
  return 'No se pudo iniciar sesión. Inténtalo de nuevo.'
}

/** Formulario de entrada. Si ya hay sesión, no se muestra: se va directo al panel. */
export function LoginPage() {
  const { session, sessionExpired, login } = useAuth()
  const navigate = useNavigate()
  // RequireAuth guarda aquí la ruta a la que se intentaba ir (p. ej. /alertas).
  const location = useLocation()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [submitting, setSubmitting] = useState(false)

  if (session) return <Navigate to="/" replace />

  const handleSubmit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault()
    setError(null)
    setSubmitting(true)
    try {
      // login guarda el JWT y, si cambia el usuario, borra la caché local del anterior.
      await login(email, password)
      const from = (location.state as { from?: string } | null)?.from
      navigate(from ?? '/', { replace: true })
    } catch (loginError) {
      setError(describe(loginError))
      setSubmitting(false)
    }
  }

  return (
    <div className="login">
      <form className="login__card" onSubmit={handleSubmit}>
        <div className="brand">
          <TruckIcon size={26} />
          Simon Fleet
        </div>
        <h1>Monitoreo de flota</h1>
        <p className="muted">Inicia sesión para ver los vehículos en vivo.</p>

        {sessionExpired && !error && (
          <div className="notice" role="status">
            <OfflineIcon />
            Tu sesión expiró. Vuelve a iniciar sesión; los cambios pendientes se conservan.
          </div>
        )}
        {error && (
          <div className="notice" data-tone="error" role="alert">
            <WarningIcon />
            {error}
          </div>
        )}

        <div className="field">
          <label htmlFor="email">Correo</label>
          <input
            id="email"
            type="email"
            autoComplete="username"
            required
            value={email}
            onChange={(event) => setEmail(event.target.value)}
          />
        </div>
        <div className="field">
          <label htmlFor="password">Contraseña</label>
          <input
            id="password"
            type="password"
            autoComplete="current-password"
            required
            value={password}
            onChange={(event) => setPassword(event.target.value)}
          />
        </div>

        <button type="submit" className="button button--primary" disabled={submitting}>
          {submitting ? 'Entrando…' : 'Iniciar sesión'}
        </button>
        <p className="login__hint">Los usuarios de demostración están en SETUP.md.</p>
      </form>
    </div>
  )
}
