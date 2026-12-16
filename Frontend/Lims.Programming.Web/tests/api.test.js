import { test, afterEach } from 'node:test';
import assert from 'node:assert/strict';
import { LimsApi, ApiError, createRequestId, validateApiOrigin } from '../api.js';
const originalFetch = globalThis.fetch;
afterEach(() => { globalThis.fetch = originalFetch; });
const json = (value, status = 200) => new Response(JSON.stringify(value), { status, headers: { 'Content-Type': 'application/json' } });
const session = (token = 'access-one', refreshToken = 'refresh-one') => ({ accessToken: token, refreshToken, profile: { id: 1, name: 'Synthetic user', permissions: ['planning.daily.view'] } });

test('An expired access token refreshes through the existing LIMS endpoint and replays the exact mutation identity', async () => {
  const calls = [];
  let marked = 0;
  globalThis.fetch = async (url, init) => {
    calls.push({ url, init });
    if (url.endsWith('/login')) return json(session());
    if (url.endsWith('/refresh')) return json(session('access-two', 'refresh-two'));
    if (url.endsWith('/marks') && !marked++) return json({ message: 'Expired' }, 401);
    return json({ ids: ['synthetic'] });
  };
  const api = new LimsApi({}, () => assert.fail('Session must not expire'));
  await api.login('synthetic', 'not-a-real-password');
  const body = { requestId: 'same-request', items: [{ id: 'synthetic', version: 2 }], action: 'Prepare' };
  await api.request('/api/planning/daily/marks', { method: 'POST', body });
  const writes = calls.filter(c => c.url.endsWith('/marks'));
  assert.equal(writes.length, 2); assert.equal(writes[0].init.body, writes[1].init.body);
  assert.equal(writes[1].init.headers.Authorization, 'Bearer access-two');
  assert.ok(calls.every(c => c.init.credentials === 'omit' && c.init.cache === 'no-store'));
});
test('A failed write reports uncertainty and never substitutes demonstration data', async () => {
  globalThis.fetch = async () => { throw new TypeError('Synthetic network loss'); };
  const api = new LimsApi({}, () => {});
  await assert.rejects(api.request('/api/planning/daily/marks', { method: 'POST', body: { requestId: 'retain-me' } }), e => e instanceof ApiError && e.status === 0 && e.message.includes('confirmar'));
});
test('The portal rejects a static HTML response instead of treating it as a successful LIMS operation', async () => {
  globalThis.fetch = async () => new Response('<html>Netlify index</html>', { headers: { 'Content-Type': 'text/html' } });
  await assert.rejects(new LimsApi({}, () => {}).request('/api/planning/daily'), e => e.status === 502);
});
test('Server authorization errors preserve the actionable reason and correlation reference', async () => {
  globalThis.fetch = async () => new Response(JSON.stringify({ detail: 'Asignación ajena', correlationId: 'synthetic-reference' }), { status: 403, headers: { 'Content-Type': 'application/problem+json' } });
  await assert.rejects(new LimsApi({}, () => {}).request('/api/planning/daily'), e => e.status === 403 && e.message === 'Asignación ajena' && e.correlationId === 'synthetic-reference');
});
test('An invalid refresh ends the session without retrying a write anonymously', async () => {
  const calls = []; let expired = 0;
  globalThis.fetch = async (url, init) => { calls.push({ url, init }); return url.endsWith('/login') ? json(session()) : json({ message: 'Revoked' }, 401); };
  const api = new LimsApi({}, () => expired++);
  await api.login('synthetic', 'synthetic');
  await assert.rejects(api.request('/api/planning/daily/marks', { method: 'POST', body: { requestId: 'retain' } }), e => e.status === 401);
  assert.equal(expired, 1); assert.equal(calls.filter(c => c.url.endsWith('/marks')).length, 1); assert.equal(api.profile, undefined);
});
test('The authenticated portal refuses an insecure browser context before sending credentials', () => {
  globalThis.window = { isSecureContext: false };
  try {
    globalThis.fetch = () => assert.fail('An insecure context must never send credentials');
    assert.throws(() => new LimsApi({}, () => {}), /HTTPS/);
  } finally { delete globalThis.window; }
});

test('The same internal HTTP endpoint approved by C# can use the existing LIMS login and bearer session', async () => {
  globalThis.window = { isSecureContext: false, location: { origin: 'http://10.226.248.191:8080' } };
  const calls = [];
  try {
    globalThis.fetch = async (url, init) => { calls.push({ url, init }); return json(url.endsWith('/login') ? session() : { items: [] }); };
    const api = new LimsApi({}, () => {});
    await api.login('existing-account', 'test-only-password');
    await api.request('/api/planning/daily?Day=2026-12-16');
    assert.equal(calls[0].url, '/api/auth/login');
    assert.equal(calls[1].init.headers.Authorization, 'Bearer access-one');
    assert.equal(validateApiOrigin({ apiBaseUrl: 'http://10.226.248.191:8080/' }), 'http://10.226.248.191:8080');
  } finally { delete globalThis.window; }
});

test('The internal exception rejects other HTTP hosts, ports, origins, URL credentials and mixed content from Netlify', () => {
  const internal = { isSecureContext: false, location: { origin: 'http://10.226.248.191:8080' } };
  for (const origin of ['http://10.226.248.191', 'http://10.226.248.192:8080', 'http://10.226.248.191.evil.test:8080', 'http://example.com'])
    assert.throws(() => validateApiOrigin({}, { ...internal, location: { origin } }), /HTTPS/);
  for (const apiBaseUrl of ['http://10.226.248.192:8080', 'http://name:password@10.226.248.191:8080', 'http://10.226.248.191:8080/api', 'http://10.226.248.191:8080/?other=1', 'http://10.226.248.191:8080/#other'])
    assert.throws(() => validateApiOrigin({ apiBaseUrl }, internal));
  assert.throws(() => validateApiOrigin({ apiBaseUrl: internal.location.origin }, { isSecureContext: true, location: { origin: 'https://magenta-tarsier-d2b085.netlify.app' } }), /HTTPS/);
});

test('Browsers without randomUUID produce unique RFC 4122 v4 request IDs with getRandomValues', () => {
  const source = { getRandomValues: bytes => globalThis.crypto.getRandomValues(bytes) };
  const ids = Array.from({ length: 1000 }, () => createRequestId(source));
  assert.equal(new Set(ids).size, ids.length);
  for (const id of ids) assert.match(id, /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
  assert.throws(() => createRequestId({}), /identificar el guardado/);
});

function browserStorage() {
  const values = new Map();
  globalThis.window = { isSecureContext: false, location: { origin: 'http://10.226.248.191:8080' }, sessionStorage: {
    getItem: key => values.get(key) || null, setItem: (key, value) => values.set(key, value), removeItem: key => values.delete(key)
  } };
  return values;
}
test('Reload restores the same server session using a cookie while tab storage contains only a public UUID', async () => {
  const storage = browserStorage(), calls = [];
  try {
    globalThis.fetch = async (url, init) => { calls.push({ url, init }); return json({ accessToken: 'browser-access', profile: session().profile }); };
    const first = new LimsApi({}, () => {});
    await first.login('existing', 'test-password');
    const tab = storage.get('lims-programming-tab');
    assert.match(tab, /^[0-9a-f-]{36}$/); assert.equal(storage.size, 1);
    assert.ok(!JSON.stringify([...storage]).includes('browser-access'));
    const reloaded = new LimsApi({}, () => {});
    assert.equal((await reloaded.restore()).id, 1);
    assert.equal(calls.at(-1).url, '/api/auth/refresh');
    assert.equal(calls.at(-1).init.credentials, 'same-origin');
    assert.equal(calls.at(-1).init.headers['X-Lims-Web-Session'], tab);
    assert.equal(calls.at(-1).init.body, '{"refreshToken":""}');
    await reloaded.logout(); assert.equal(storage.size, 0);
    const count = calls.length; assert.equal(await new LimsApi({}, () => {}).restore(), null); assert.equal(calls.length, count);
  } finally { delete globalThis.window; }
});
test('An expired or revoked cookie returns to login; a network failure preserves recovery for retry', async () => {
  const storage = browserStorage();
  storage.set('lims-programming-tab', '12345678-1234-4234-8234-123456789012');
  try {
    globalThis.fetch = async () => { throw new TypeError('Network offline'); };
    await assert.rejects(new LimsApi({}, () => {}).restore(), /recuperar tu sesión/);
    assert.equal(storage.size, 1);
    globalThis.fetch = async () => json({ message: 'Revoked' }, 401);
    assert.equal(await new LimsApi({}, () => {}).restore(), null); assert.equal(storage.size, 0);
  } finally { delete globalThis.window; }
});
test('A failed logout never pretends the server session was revoked', async () => {
  const storage = browserStorage();
  try {
    globalThis.fetch = async () => json({ accessToken: 'browser-access', profile: session().profile });
    const api = new LimsApi({}, () => {}); await api.login('existing', 'test-password');
    globalThis.fetch = async () => { throw new TypeError('Network offline'); };
    await assert.rejects(api.logout(), ApiError);
    assert.equal(api.profile.id, 1); assert.equal(storage.size, 1);
  } finally { delete globalThis.window; }
});
