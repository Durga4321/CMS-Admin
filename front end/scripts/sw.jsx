
const CACHE_NAME = 'clinicadmin-v3';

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
// Do not cache API responses, uploads, or authenticated data.
self.addEventListener('fetch', (event) => {
  const { request } = event;

  if (request.method !== 'GET') return;
  if (request.cache === 'only-if-cached' && request.mode !== 'same-origin') return;
  if (request.mode === 'navigate') return;

  const url = new URL(request.url);

  if (url.origin !== self.location.origin) return;
  if (
    url.pathname.startsWith('/api/') ||
    url.pathname.startsWith('/uploads/') ||
    url.pathname.startsWith('/images/')
  ) {
    return;
  }

  event.respondWith(
    fetch(request).catch(() =>
      caches.match(request).then((cached) => cached || Response.error())
    )
  );
});
