jest.mock('react-native', () => ({
  Platform: { OS: 'android', Version: 37 },
  PermissionsAndroid: {
    PERMISSIONS: { ACCESS_LOCAL_NETWORK: 'android.permission.ACCESS_LOCAL_NETWORK' },
    check: jest.fn(),
    request: jest.fn(),
  },
  AppState: { addEventListener: jest.fn() },
}))

type Subject = typeof import('./localNetwork')

interface ReactNativeMock {
  Platform: { OS: string; Version: number }
  PermissionsAndroid: { check: jest.Mock; request: jest.Mock }
  AppState: { addEventListener: jest.Mock }
}

/** Dirección de la API en un equipo dado. En la red local la demo se sirve sin TLS. */
const apiAt = (host: string, scheme = 'http') => `${scheme}://${host}:5080`

// Direcciones de ejemplo: son los datos de la prueba, no destinos reales (por eso NOSONAR).
const LOCAL_HOSTS = ['10.0.2.2', '192.168.1.50', '172.16.0.4', '172.31.255.1', '169.254.10.1', 'mi-equipo.local'] // NOSONAR
const OTHER_HOSTS = ['api.simonfleet.co', 'localhost', '127.0.0.1', '172.32.0.1', '8.8.8.8', '10.example.com'] // NOSONAR

const LOCAL_API = apiAt(LOCAL_HOSTS[0])
const NEVER = new Promise<never>(() => {})

/** El módulo recuerda si ya preguntó en este arranque: cada prueba parte de una copia nueva. */
function load() {
  jest.resetModules()
  const reactNative = jest.requireMock<ReactNativeMock>('react-native')
  const subject = jest.requireActual<Subject>('./localNetwork')

  // Captura el oyente de AppState para simular que el diálogo tapa la app y luego se cierra.
  const appState = { emit: (_state: string) => {}, remove: jest.fn() }
  reactNative.AppState.addEventListener.mockImplementation((_event: string, listener: (state: string) => void) => {
    appState.emit = listener
    return { remove: appState.remove }
  })

  return { ...reactNative, ...subject, appState }
}

const settle = () => new Promise((resolve) => setTimeout(resolve, 0))

afterEach(() => jest.useRealTimers())

describe('isLocalNetworkUrl', () => {
  const { isLocalNetworkUrl } = load()

  it.each(LOCAL_HOSTS)('reconoce %s como red local', (host) => {
    expect(isLocalNetworkUrl(apiAt(host))).toBe(true)
    expect(isLocalNetworkUrl(apiAt(host, 'ws'))).toBe(true)
  })

  it.each(OTHER_HOSTS)('no trata %s como red local', (host) => {
    expect(isLocalNetworkUrl(apiAt(host))).toBe(false)
    expect(isLocalNetworkUrl(apiAt(host, 'https'))).toBe(false)
  })

  it('descarta lo que no es una URL', () => {
    expect(isLocalNetworkUrl('no es una url')).toBe(false)
    expect(isLocalNetworkUrl(`${LOCAL_HOSTS[0]}:5080`)).toBe(false)
  })
})

describe('ensureLocalNetworkAccess', () => {
  it('no pide nada fuera de Android 17 o si la API no está en la red local', async () => {
    const { Platform, PermissionsAndroid, ensureLocalNetworkAccess } = load()

    Platform.OS = 'ios'
    await expect(ensureLocalNetworkAccess(LOCAL_API)).resolves.toBe(true)

    Platform.OS = 'android'
    Platform.Version = 36
    await expect(ensureLocalNetworkAccess(LOCAL_API)).resolves.toBe(true)

    Platform.Version = 37
    await expect(ensureLocalNetworkAccess('https://api.simonfleet.co')).resolves.toBe(true)

    expect(PermissionsAndroid.check).not.toHaveBeenCalled()
    expect(PermissionsAndroid.request).not.toHaveBeenCalled()
  })

  it('no muestra el diálogo si el permiso ya está concedido', async () => {
    const { PermissionsAndroid, ensureLocalNetworkAccess } = load()
    PermissionsAndroid.check.mockResolvedValue(true)

    await expect(ensureLocalNetworkAccess(LOCAL_API)).resolves.toBe(true)
    expect(PermissionsAndroid.request).not.toHaveBeenCalled()
  })

  it('pregunta una sola vez por arranque y después solo consulta el permiso', async () => {
    const { PermissionsAndroid, ensureLocalNetworkAccess, appState } = load()
    PermissionsAndroid.check.mockResolvedValue(false)
    PermissionsAndroid.request.mockResolvedValue('denied')

    // Dos peticiones a la vez comparten el mismo diálogo.
    const answers = await Promise.all([ensureLocalNetworkAccess(LOCAL_API), ensureLocalNetworkAccess(LOCAL_API)])
    expect(answers).toEqual([false, false])
    await expect(ensureLocalNetworkAccess(LOCAL_API)).resolves.toBe(false)
    expect(PermissionsAndroid.request).toHaveBeenCalledTimes(1)
    expect(appState.remove).toHaveBeenCalledTimes(1)

    // El usuario lo concede más tarde desde los ajustes: basta con volver a consultarlo.
    PermissionsAndroid.check.mockResolvedValue(true)
    await expect(ensureLocalNetworkAccess(LOCAL_API)).resolves.toBe(true)
    expect(PermissionsAndroid.request).toHaveBeenCalledTimes(1)
  })

  it('si el diálogo no devuelve respuesta (Expo Go), continúa cuando la app vuelve a primer plano', async () => {
    const { PermissionsAndroid, ensureLocalNetworkAccess, appState } = load()
    PermissionsAndroid.check.mockResolvedValueOnce(false).mockResolvedValue(true)
    PermissionsAndroid.request.mockReturnValue(NEVER)

    let answer: boolean | undefined
    void ensureLocalNetworkAccess(LOCAL_API).then((granted) => (answer = granted))
    await settle()

    appState.emit('background')
    await settle()
    expect(answer).toBeUndefined()

    appState.emit('active')
    await settle()
    expect(answer).toBe(true)
    expect(appState.remove).toHaveBeenCalledTimes(1)
  })

  it('si el diálogo ni siquiera aparece, no deja la petición esperando', async () => {
    jest.useFakeTimers()
    const { PermissionsAndroid, ensureLocalNetworkAccess } = load()
    PermissionsAndroid.check.mockResolvedValue(false)
    PermissionsAndroid.request.mockReturnValue(NEVER)

    let answer: boolean | undefined
    void ensureLocalNetworkAccess(LOCAL_API).then((granted) => (answer = granted))

    await jest.advanceTimersByTimeAsync(1000)
    expect(answer).toBeUndefined()
    await jest.advanceTimersByTimeAsync(1000)
    expect(answer).toBe(false)
  })
})
