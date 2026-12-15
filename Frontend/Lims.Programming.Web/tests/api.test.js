import { test, afterEach } from 'node:test';
import assert from 'node:assert/strict';
import { LimsApi, ApiError } from '../api.js';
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
