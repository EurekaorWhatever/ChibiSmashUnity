// Chibi Clash offline helper (service worker). Venue Wi-Fi can be slow or drop out: after one visit, the page, its
// scripts, the build loader, the content index and the downloaded content packs are kept here, so the game opens and
// plays without a connection.
// - Content files whose URL carries their version (Content/...?h=<hash> packs, ?v=<build> index) never change: they
//   come from the saved copy first (no download again on slow Wi-Fi), else from the network, and are then saved.
// - Everything else (the page, scripts) tries the network first so a new deploy is picked up, and falls back to the
//   saved copy when the network fails or answers too slowly.
// The large build files (Build/*.data, .wasm, .framework.js) are not kept here: their names change with every build
// and Unity already keeps them in its own browser cache (IndexedDB). The page itself saves its first-visit files here
// too (index.html, ccWarmOfflineCache), because on the very first visit this helper starts after they were loaded.
"use strict";
var CACHE = "chibi-clash-offline-v2";
var WAIT_MS = 5000;   // a slow answer: use the saved copy after this long (the network answer is still saved)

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

/** A content file whose URL names its exact version: safe to serve from the saved copy without asking the network. */
function isVersionedContent(url) {
  return url.pathname.indexOf("/Content/") >= 0 && (url.searchParams.has("h") || url.searchParams.has("v"));
}

self.addEventListener("fetch", function (event) {
  var req = event.request;
  if (req.method !== "GET") return;
  var url = new URL(req.url);
  if (url.origin !== self.location.origin) return;            // Unity services, fonts: the network as usual
  if (isBigBuildFile(url)) return;                            // Unity's own cache keeps these
  if (req.headers.get("range")) return;
  if (url.searchParams.has("r")) return;                      // a forced fresh download (a damaged copy): network only
  var key = req.mode === "navigate" ? new Request(url.pathname) : req;
  if (isVersionedContent(url)) { event.respondWith(cacheFirst(event, req, key, url)); return; }

  // Network first. The save is registered with waitUntil NOW (inside the event), so the browser keeps this helper alive
  // until the copy is written, even when the saved copy already answered the page after WAIT_MS.
  var fromNet = fetch(req);
  event.waitUntil(fromNet.then(function (res) { return save(key, res); }).catch(function () {}));
  event.respondWith(raceSaved(fromNet, key));
});

/** Save a full 200 answer (never 304s or errors). Clones at once, before the page reads the body. */
function save(key, res, url) {
  if (!res || res.status !== 200 || res.type !== "basic") return Promise.resolve();
  var copy = res.clone();
  return caches.open(CACHE).then(function (cache) {
    return cache.put(key, copy).then(function () { return url ? dropOlderVersions(cache, url) : null; });
  });
}

/** Keep one version per content file: a new deploy's pack replaces the old one instead of piling up. */
function dropOlderVersions(cache, url) {
  return cache.keys().then(function (keys) {
    return Promise.all(keys.filter(function (k) {
      var u = new URL(k.url);
      return u.pathname === url.pathname && u.search !== url.search;
    }).map(function (k) { return cache.delete(k); }));
  });
}

function cacheFirst(event, req, key, url) {
  return caches.open(CACHE).then(function (cache) {
    return cache.match(key, { ignoreVary: true }).then(function (hit) {   // versioned: any saved copy of this URL is right
      if (hit) return hit;
      var fromNet = fetch(req);
      event.waitUntil(fromNet.then(function (res) { return save(key, res, url); }).catch(function () {}));
      return fromNet;
    });
  });
}

function raceSaved(fromNet, key) {
  var saved = caches.open(CACHE).then(function (cache) { return cache.match(key, { ignoreVary: true }); });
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
}
