// Filled by the production build. Only these public static files may be cached.
const shell = 'hegu-shell-dev'
const manifest = /* shell-manifest */ {}
const owned = /^hegu-shell-[0-9a-f]{12}$/
const activated = '/.hegu-shell-activated'

self.addEventListener('install', event => event.waitUntil(installShell()))
async function installShell() {
  const existed = await caches.has(shell)
  const cache = await caches.open(shell)
  try {
    const files = Object.entries(manifest)
    if (!files.length) throw Error('Missing MES shell manifest')
    // Cache.addAll commits atomically. SRI rejects mixed releases, including
    // HTML error pages served with status 200 instead of a requested chunk.
    await cache.addAll(files.map(([url, integrity]) =>
      new Request(url, { integrity, cache: 'no-store', credentials: 'same-origin' })))
  } catch (error) {
    if (!existed) await caches.delete(shell)
    throw error
  }
  // Legacy workers fetch the newest HTML but only know the old chunk list.
  // Switch that worker after verification, without reloading open production
  // tabs. Cache-first versions can wait naturally for all old tabs to close.
  if (self.registration.active) {
    const old = (await caches.keys()).filter(key => owned.test(key) && key !== shell)
    for (const key of old) {
      if (await caches.match(activated, {cacheName:key})) return
    }
    if (old.length) await self.skipWaiting()
  }
}

self.addEventListener('activate', event => event.waitUntil(activateShell()))
async function activateShell() {
  const current = await caches.open(shell)
  if (!await current.match('/')) throw Error('Missing MES offline entry')
  // Remember activation order across rollbacks. Old (pre-5.2.4) caches have
  // no marker, so fall back to creation order for the first upgrade.
  const old = (await caches.keys()).filter(key => owned.test(key) && key !== shell)
  let previous, latest = -1
  for (const key of old) {
    const cache = await caches.open(key)
    const stamp = await cache.match(activated)
    const time = stamp ? Number(await stamp.text()) : 0
    if (time >= latest && await cache.match('/')) {
      previous = key
      latest = time
    }
  }
  await current.put(activated, new Response(String(Date.now())))
  await self.clients.claim()
  await Promise.allSettled(old.filter(key => key !== previous).map(key => caches.delete(key)))
}

self.addEventListener('fetch', event => {
  const { request } = event
  const url = new URL(request.url)
  if (request.method !== 'GET' || url.origin !== self.location.origin) return
  if (!Object.hasOwn(manifest, url.pathname)) {
    // A still-running legacy tab may lazy-load a previous content-hashed chunk.
    if (/^\/assets\/[a-zA-Z0-9_-]+-[a-zA-Z0-9_-]{8}\.(js|css)$/.test(url.pathname)) {
      event.respondWith((async () => {
        for (const key of await caches.keys()) {
          if (!owned.test(key) || key === shell) continue
          const asset = await caches.match(url.pathname, { cacheName: key })
          if (asset) return asset
        }
        return fetch(request)
      })())
    }
    return
  }
  // Serve one coherent version, never an arbitrary cache or an API response.
  event.respondWith(caches.match(url.pathname, {cacheName: shell})
    .then(cached => cached || fetch(request)))
})
