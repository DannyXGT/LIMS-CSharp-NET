// Replace the previous Netlify worker. Authenticated data must never enter an asset cache.
self.addEventListener('install', event => event.waitUntil(self.skipWaiting()));
self.addEventListener('activate', event => event.waitUntil((async () => {
  for (const name of await caches.keys()) if (/^prog-v\d+$/.test(name)) await caches.delete(name);
  await self.registration.unregister();
  await self.clients.claim();
})()));
