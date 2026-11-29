import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError, setUnauthorizedHandler } from '../api/client'
import { clearLocalData, db, getMeta, META } from '../db/fleetDb'
import { makeAlert, makeSession, makeVehicle } from '../test/factories'
import { AuthProvider } from './AuthProvider'
import { useAuth } from './useAuth'
import { RequireAuth, RequireRole } from './guards'
import { isExpired, loadSession, saveSession } from './session'

function renderApp(initialPath: string) {
  return render(
    <MemoryRouter initialEntries={[initialPath]}>
      <AuthProvider>
        <Routes>
          <Route path="/login" element={<p>Pantalla de login</p>} />
          <Route
            path="/"
            element={
              <RequireAuth>
                <p>Panel de flota</p>
              </RequireAuth>
            }
          />
          <Route
            path="/alertas"
            element={
              <RequireAuth>
                <RequireRole role="admin">
                  <p>Alertas predictivas</p>
                </RequireRole>
              </RequireAuth>
            }
          />
        </Routes>
      </AuthProvider>
    </MemoryRouter>,
  )
}

describe('protección de rutas', () => {
  it('sin sesión redirige al login', () => {
    renderApp('/')

    expect(screen.getByText('Pantalla de login')).toBeInTheDocument()
  })

  it('un administrador puede abrir el panel de alertas', () => {
    saveSession(makeSession('admin'))

    renderApp('/alertas')

    expect(screen.getByText('Alertas predictivas')).toBeInTheDocument()
  })

  it('un operador no ve las alertas aunque escriba la URL', () => {
    saveSession(makeSession('user'))

    renderApp('/alertas')

    expect(screen.queryByText('Alertas predictivas')).not.toBeInTheDocument()
    expect(screen.getByText('Panel de flota')).toBeInTheDocument()
  })
})

describe('almacén de sesión', () => {
  it('descarta datos corruptos o con un rol desconocido', () => {
    localStorage.setItem('simonfleet.session', '{no es json')
    expect(loadSession()).toBeNull()

    localStorage.setItem(
      'simonfleet.session',
      JSON.stringify({ ...makeSession(), user: { id: '1', email: 'a@b.co', role: 'root' } }),
    )
    expect(loadSession()).toBeNull()
  })

  it('detecta una sesión caducada', () => {
    const session = makeSession()

    expect(isExpired(session)).toBe(false)
    expect(isExpired(session, Date.now() + 2 * 60 * 60 * 1000)).toBe(true)
  })
})

describe('cliente de la API', () => {
  const respond = (status: number, body: unknown = {}) =>
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(JSON.stringify(body), { status }))

  it('adjunta el token de la sesión guardada', async () => {
    saveSession(makeSession('user'))
    const fetchMock = respond(200, [])

    await api.vehicles()

    const headers = fetchMock.mock.calls[0][1]?.headers as Record<string, string>
    expect(headers.authorization).toBe('Bearer token-user')
  })

  it('el login no envía ningún token', async () => {
    saveSession(makeSession('user'))
    const fetchMock = respond(200, makeSession('admin'))

    await api.login('admin@simonfleet.test', 'x')

    const headers = fetchMock.mock.calls[0][1]?.headers as Record<string, string>
    expect(headers.authorization).toBeUndefined()
  })

  it('un 401 con el token vigente avisa de que la sesión caducó', async () => {
    const onUnauthorized = vi.fn()
    setUnauthorizedHandler(onUnauthorized)
    saveSession(makeSession('user'))
    respond(401)

    await expect(api.vehicles()).rejects.toBeInstanceOf(ApiError)

    expect(onUnauthorized).toHaveBeenCalledOnce()
  })

  it('un 401 de una petición sin sesión no cierra nada', async () => {
    const onUnauthorized = vi.fn()
    setUnauthorizedHandler(onUnauthorized)
    respond(401)

    await expect(api.vehicles()).rejects.toMatchObject({ status: 401 })

    expect(onUnauthorized).not.toHaveBeenCalled()
  })

  it('devuelve el detalle del error que envía el servidor', async () => {
    respond(422, { title: 'Lectura rechazada.', detail: 'latitude: fuera de rango' })

    await expect(api.vehicles()).rejects.toMatchObject({ status: 422, message: 'latitude: fuera de rango' })
  })
})

describe('inicio y cierre de sesión', () => {
  function Harness() {
    const { session, login, logout } = useAuth()
    return (
      <>
        <p>{session ? `Sesión de ${session.user.role}` : 'Sin sesión'}</p>
        <button onClick={() => void login('correo', 'clave')}>Entrar</button>
        <button onClick={() => void logout()}>Salir</button>
      </>
    )
  }

  const renderHarness = () =>
    render(
      <AuthProvider>
        <Harness />
      </AuthProvider>,
    )

  beforeEach(async () => {
    await clearLocalData()
  })

  it('al cerrar sesión se borran los datos guardados en el dispositivo', async () => {
    saveSession(makeSession('admin'))
    await db.vehicles.put(makeVehicle())
    await db.alerts.put(makeAlert())
    renderHarness()

    await userEvent.click(screen.getByText('Salir'))

    await waitFor(() => expect(screen.getByText('Sin sesión')).toBeInTheDocument())
    await waitFor(async () => expect(await db.vehicles.count()).toBe(0))
    expect(await db.alerts.count()).toBe(0)
    expect(loadSession()).toBeNull()
  })

  it('si entra un usuario distinto no hereda la caché del anterior', async () => {
    await db.meta.put({ key: META.ownerUserId, value: 'id-admin' })
    await db.alerts.put(makeAlert())
    vi.spyOn(api, 'login').mockResolvedValue(makeSession('user'))
    renderHarness()

    await userEvent.click(screen.getByText('Entrar'))

    await waitFor(() => expect(screen.getByText('Sesión de user')).toBeInTheDocument())
    expect(await db.alerts.count()).toBe(0)
    expect(await getMeta(META.ownerUserId)).toBe('id-user')
  })

  it('si vuelve a entrar el mismo usuario se conservan sus cambios pendientes', async () => {
    await db.meta.put({ key: META.ownerUserId, value: 'id-admin' })
    await db.outbox.add({ kind: 'ackAlert', alertId: 'alert-1', createdAt: new Date().toISOString(), attempts: 1 })
    vi.spyOn(api, 'login').mockResolvedValue(makeSession('admin'))
    renderHarness()

    await userEvent.click(screen.getByText('Entrar'))

    await waitFor(() => expect(screen.getByText('Sesión de admin')).toBeInTheDocument())
    expect(await db.outbox.count()).toBe(1)
  })
})
