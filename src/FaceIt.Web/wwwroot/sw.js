const offlineCache = "faceit-offline-v1";
self.addEventListener("install", event => {
  event.waitUntil(caches.open(offlineCache).then(cache => cache.add("/offline.html")));
});
self.addEventListener("activate", event => {
  event.waitUntil(caches.keys().then(names => Promise.all(names.filter(name => name.startsWith("faceit-offline-") && name !== offlineCache).map(name => caches.delete(name)))));
});
self.addEventListener("fetch", event => {
  if (event.request.mode !== "navigate") return;
  event.respondWith(fetch(event.request).catch(async () => (await caches.match("/offline.html")) || Response.error()));
});
