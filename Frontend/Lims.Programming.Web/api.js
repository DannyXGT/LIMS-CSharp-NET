export class ApiError extends Error {
  constructor(message, status = 0, correlationId = null) { super(message); this.status = status; this.correlationId = correlationId; }
}

// Match the internal HTTP endpoint already approved by DesktopOptions. The
// exception applies only when the portal itself is served by that same API.
const internalOrigin = 'http://10.226.248.191:8080';
export function validateApiOrigin(config, browser = globalThis.window) {
  const origin = config.apiBaseUrl || '';
  const pageOrigin = browser?.location?.origin;
  let destination;
  try { destination = origin ? new URL(origin) : null; }
  catch { throw new Error('La dirección de la API del LIMS no es válida.'); }
  const internal = pageOrigin === internalOrigin && (!destination || destination.origin === internalOrigin);
  if (browser && !browser.isSecureContext && !internal)
    throw new Error('Abre el portal desde el servidor interno del LIMS o mediante HTTPS.');
  if (origin) {
    const url = destination;
    const local = url.protocol === 'http:' && ['localhost', '127.0.0.1', '[::1]'].includes(url.hostname);
    if (url.username || url.password || url.pathname !== '/' || url.search || url.hash ||
        (url.protocol !== 'https:' && !local && !internal))
      throw new Error('La dirección de la API debe usar HTTPS o el mismo servidor interno autorizado.');
    return url.origin;
  }
  return '';
}

export function createRequestId(source = globalThis.crypto) {
  if (typeof source?.randomUUID === 'function') return source.randomUUID();
  if (typeof source?.getRandomValues !== 'function')
    throw new Error('Este navegador no permite identificar el guardado. Actualiza el navegador y vuelve a intentar.');
  const bytes = source.getRandomValues(new Uint8Array(16));
  bytes[6] = (bytes[6] & 0x0f) | 0x40;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex = Array.from(bytes, value => value.toString(16).padStart(2, '0')).join('');
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

export class LimsApi {
  #session = null;
  #refreshing = null;
  #storage = null;
  #tab = null;
  #authEpoch = 0;
  constructor(config, expired) {
    this.base = validateApiOrigin(config);
    this.timeout = Math.min(Math.max(config.requestTimeoutMs || 25000, 5000), 120000);
    this.expired = expired;
    // Only same-origin browser sessions use HttpOnly cookies. Native clients and
    // explicitly configured cross-origin clients keep their existing contract.
    if (typeof window !== 'undefined' && (!this.base || this.base === window.location?.origin)) {
      try {
        this.#storage = window.sessionStorage || null;
        const tab = this.#storage?.getItem('lims-programming-tab');
        if (/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(tab || '')) this.#tab = tab;
      } catch { /* Storage disabled: the session remains in memory. */ }
    }
  }
  get profile() { return this.#session?.profile; }
  async restore() {
    if (!this.#tab) return null;
    const epoch = this.#authEpoch;
    try {
      const session = await this.request('/api/auth/refresh', { method: 'POST', body: { refreshToken: '' }, anonymous: true });
      if (epoch !== this.#authEpoch) return null;
      this.#session = session;
      return this.profile;
    } catch (error) {
      if (error.status === 401) { this.#clear(); return null; }
      throw new ApiError('No se pudo recuperar tu sesión. Revisa la conexión y vuelve a intentar.', error.status);
    }
  }
  #clear() {
    this.#authEpoch++; this.#session = null; this.#tab = null;
    try { this.#storage?.removeItem('lims-programming-tab'); } catch { /* Optional storage. */ }
  }
  async login(identifier, password) {
    this.#authEpoch++;
    if (this.#storage && !this.#tab) {
      try { this.#tab = createRequestId(); this.#storage.setItem('lims-programming-tab', this.#tab); }
      catch { this.#tab = null; this.#storage = null; }
    }
    this.#session = await this.request('/api/auth/login', { method: 'POST', body: { identifier, password, clientName: 'LIMS Programación física web' }, anonymous: true });
    return this.profile;
  }
  async logout() {
    const session = this.#session;
    if (session) await this.request('/api/auth/logout', { method: 'POST', body: {} });
    this.#clear();
  }
  async request(path, { method = 'GET', body, signal, anonymous = false, retry = true } = {}) {
    const session = this.#session;
    let response;
    try {
      response = await fetch(this.base + path, {
        method, credentials: this.#tab ? 'same-origin' : 'omit', cache: 'no-store',
        headers: { Accept: 'application/json', ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}),
          ...(this.#tab ? { 'X-Lims-Web-Session': this.#tab } : {}),
          ...(!anonymous && session ? { Authorization: `Bearer ${session.accessToken}` } : {}) },
        body: body === undefined ? undefined : JSON.stringify(body),
        signal: signal ? AbortSignal.any([signal, AbortSignal.timeout(this.timeout)]) : AbortSignal.timeout(this.timeout)
      });
    } catch (e) {
      if (signal?.aborted) throw e;
      throw new ApiError(method === 'GET'
        ? 'No se pudo actualizar la programación. Revisa tu conexión y vuelve a intentar.'
        : 'No se pudo confirmar el guardado. Reintenta esta misma operación para comprobar su resultado.');
    }
    if (response.status === 401 && !anonymous && session && retry) {
      const epoch = this.#authEpoch;
      try {
        this.#refreshing ||= this.request('/api/auth/refresh', { method: 'POST', body: { refreshToken: this.#tab ? '' : session.refreshToken }, anonymous: true });
        const refreshed = await this.#refreshing;
        if (epoch !== this.#authEpoch || (this.#session !== session && this.#session !== refreshed)) throw new Error('La sesión cambió.');
        this.#session = refreshed;
      } catch (error) {
        // Connection failures must not erase a still recoverable server session.
        if (error instanceof ApiError && error.status !== 401) throw error;
        if (epoch === this.#authEpoch) { this.#clear(); this.expired(); }
        throw new ApiError('Tu sesión terminó. Vuelve a ingresar al LIMS.', 401);
      } finally { this.#refreshing = null; }
      return this.request(path, { method, body, signal, retry: false });
    }
    const contentType = response.headers.get('content-type') || '';
    const data = contentType.includes('json') ? await response.json().catch(() => null) : null;
    if (!response.ok) throw new ApiError(data?.detail || data?.message || data?.error?.message ||
      (response.status === 403 ? 'Tu usuario no tiene permiso para realizar esta operación.' : `La API no pudo completar la operación (${response.status}).`),
      response.status, data?.correlationId || response.headers.get('x-correlation-id'));
    if (!data && response.status !== 204) throw new ApiError('La dirección configurada no respondió como una API del LIMS. Revisa la configuración del portal.', 502);
    return data;
  }
}
