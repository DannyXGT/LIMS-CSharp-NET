export class ApiError extends Error {
  constructor(message, status = 0, correlationId = null) { super(message); this.status = status; this.correlationId = correlationId; }
}

export class LimsApi {
  #session = null;
  #refreshing = null;
  constructor(config, expired) {
    if (typeof window !== 'undefined' && !window.isSecureContext)
      throw new Error('Abre el portal con HTTPS para iniciar sesión. El administrador debe habilitar la dirección segura del servidor.');
    const origin = config.apiBaseUrl || '';
    if (origin && !/^https:\/\//i.test(origin) && !/^http:\/\/(localhost|127\.0\.0\.1)(:\d+)?\/?$/i.test(origin))
      throw new Error('La dirección de la API debe usar HTTPS.');
    this.base = origin.replace(/\/$/, '');
    this.timeout = Math.min(Math.max(config.requestTimeoutMs || 25000, 5000), 120000);
    this.expired = expired;
  }
  get profile() { return this.#session?.profile; }
  async login(identifier, password) {
    this.#session = await this.request('/api/auth/login', { method: 'POST', body: { identifier, password }, anonymous: true });
    return this.profile;
  }
  async logout() {
    const session = this.#session;
    try { if (session) await this.request('/api/auth/logout', { method: 'POST', body: { refreshToken: session.refreshToken } }); }
    finally { this.#session = null; }
  }
  async request(path, { method = 'GET', body, signal, anonymous = false, retry = true } = {}) {
    const session = this.#session;
    let response;
    try {
      response = await fetch(this.base + path, {
        method, credentials: 'omit', cache: 'no-store',
        headers: { Accept: 'application/json', ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}),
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
      try {
        this.#refreshing ||= this.request('/api/auth/refresh', { method: 'POST', body: { refreshToken: session.refreshToken }, anonymous: true });
        const refreshed = await this.#refreshing;
        if (this.#session !== session && this.#session?.refreshToken !== refreshed.refreshToken) throw new Error('La sesión cambió.');
        this.#session = refreshed;
      } catch {
        this.#session = null; this.expired();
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
