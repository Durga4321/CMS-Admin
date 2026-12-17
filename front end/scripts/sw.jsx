
const CACHE_NAME = 'clinicadmin-v4';

// Install updated service worker immediately
self.addEventListener('install', (event) => {
  event.waitUntil(self.skipWaiting());
});

// Remove old application caches so fresh network responses are always served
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
