
const CACHE_NAME = 'clinicadmin-v2';

// Install updated service worker immediately
self.addEventListener('install', (event) => {
  event.waitUntil(self.skipWaiting());
});

// Remove old application caches
self.addEventListener('activate', (event) => {
  event.waitUntil(
    (async () => {
      const keys = await caches.keys();

      await Promise.all(
        keys
          .filter((key) => key.startsWith('clinicadmin-'))
          .map((key) => caches.delete(key))
      );

      await self.clients.claim();
    })()
  );
});

// Always fetch fresh data from the server.
// Do not cache API responses or authenticated data.
self.addEventListener('fetch', (event) => {
  const { request } = event;

  if (request.method !== 'GET') return;

  const url = new URL(request.url);

  if (url.origin !== self.location.origin) return;

  event.respondWith(fetch(request));
});
