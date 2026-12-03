// Chibi Clash offline helper (service worker). Venue Wi-Fi can be slow or drop out: after one visit, the page, its
// scripts, the build loader, the content index and the downloaded content packs are kept here, so the game opens and
// plays without a connection. Online it always tries the network first and saves what it gets, so a new deploy is
// picked up on the next visit; when the network fails, or answers too slowly, the saved copy is used instead.
// The large build files (Build/*.data, .wasm, .framework.js) are not kept here: their names change with every build
// and Unity already keeps them in its own browser cache (IndexedDB).
"use strict";
var CACHE = "chibi-clash-offline-v1";
var WAIT_MS = 5000;   // a slow answer: use the saved copy after this long (the network request still finishes and is saved)

self.addEventListener("install", function () {
  self.skipWaiting();
});

self.addEventListener("activate", function (event) {
  event.waitUntil(
    caches.keys().then(function (keys) {
      return Promise.all(keys.filter(function (k) { return k.indexOf("chibi-clash-offline-") === 0 && k !== CACHE; })
        .map(function (k) { return caches.delete(k); }));
    }).then(function () { return self.clients.claim(); })
  );
});

function isBigBuildFile(url) {
  return /\/Build\/[^/]+\.(data|wasm|framework\.js)(\.unityweb|\.br|\.gz)?$/i.test(url.pathname);
}

self.addEventListener("fetch", function (event) {
  var req = event.request;
  if (req.method !== "GET") return;
  var url = new URL(req.url);
  if (url.origin !== self.location.origin) return;            // Unity services, fonts: the network as usual
  if (isBigBuildFile(url)) return;                            // Unity's own cache keeps these
  if (req.headers.get("range")) return;
  event.respondWith(networkFirst(event, req));
});

function networkFirst(event, req) {
  return caches.open(CACHE).then(function (cache) {
    var key = req.mode === "navigate" ? new Request(new URL(req.url).pathname) : req;
    var fromNet = fetch(req).then(function (res) {
      // Conditional requests (304) and errors are not saved; a full 200 replaces the old copy.
      if (res && res.status === 200 && res.type === "basic") {
        var copy = res.clone();
        event.waitUntil(cache.put(key, copy).catch(function () {}));
      }
      return res;
    });
    var saved = cache.match(key, { ignoreVary: true });
    return new Promise(function (resolve, reject) {
      var done = false;
      function finish(res) { if (!done && res) { done = true; resolve(res); } }
      var timer = setTimeout(function () { saved.then(finish); }, WAIT_MS);
      fromNet.then(function (res) {
        clearTimeout(timer);
        // A server error with a saved copy: use the copy.
        if (res.status >= 500) saved.then(function (s) { finish(s || res); });
        else finish(res);
      }, function (err) {
        clearTimeout(timer);
        saved.then(function (s) { if (s) finish(s); else if (!done) { done = true; reject(err); } });
      });
    });
  });
}
