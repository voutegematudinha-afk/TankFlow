/* TankFlow service worker — shell offline + cache de assets estáticos */
const CACHE = 'tankflow-0.6.0';
const ASSETS = [
  '/',
  '/index.html',
  '/styles.css?v=0.6.0',
  '/app.js',
  '/js/theme.js?v=0.6.0',
  '/manifest.webmanifest',
  '/icon-192.png?v=0.6.0',
  '/icon-512.png?v=0.6.0',
  '/img-polo-logo-lp.jpg',
  '/js/config.js?v=0.6.0',
  '/js/utils.js',
  '/js/ui.js',
  '/js/auth.js',
  '/js/api.js',
  '/js/intelligence.js?v=0.6.0',
  '/js/floor.js?v=0.6.0',
  '/js/polo-qr.js?v=0.6.0',
  '/js/app.main.js?v=0.6.0',
  '/js/pending-followup.js?v=0.6.0',
  '/js/factory-overview.js?v=0.6.0'
];

self.addEventListener('install', (e) => {
  e.waitUntil(
    caches.open(CACHE)
      .then((c) => c.addAll(ASSETS).catch(() => {}))
      .then(() => self.skipWaiting())
  );
});

self.addEventListener('activate', (e) => {
  e.waitUntil(
    caches.keys()
      .then((keys) => Promise.all(keys.filter((k) => k !== CACHE).map((k) => caches.delete(k))))
      .then(() => self.clients.claim())
  );
});

self.addEventListener('fetch', (e) => {
  const req = e.request;
  if (req.method !== 'GET') return;
  const url = new URL(req.url);
  if (url.pathname.startsWith('/api/') || url.pathname.startsWith('/uploads/')) return;

  e.respondWith(
    caches.match(req).then((cached) =>
      fetch(req)
        .then((res) => {
          if (res && res.ok && (url.origin === self.location.origin)) {
            const copy = res.clone();
            caches.open(CACHE).then((c) => c.put(req, copy)).catch(() => {});
          }
          return res;
        })
        .catch(() => cached || caches.match('/index.html'))
    )
  );
});
