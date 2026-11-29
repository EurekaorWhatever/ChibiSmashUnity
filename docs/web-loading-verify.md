# Web loading: how to verify it

Goal: the first visit to https://eurekaorwhatever.github.io/ChibiSmashUnity/ loads as fast as possible, with no loss of quality.
This page says how to measure that and what the numbers were before the work.

## The tool

`tools/web/smoke_load.mjs` (planned path; see "Status" below) is one Node script with no dependencies (Node 22 or newer).
It starts headless Chrome (or Edge on Windows) with a fresh empty profile, so every run is a first visit, loads the game,
and records: first contentful paint, every console line, uncaught exceptions, failed requests, bytes received, and the time
(since navigation start) of these milestones:

- `[Startup] menu ready`
- `[ContentPacks] index loaded`
- `[ContentPacks] all packs ready`
- `[SelfTest] PASS`
- the loading bar hidden (the old template hides `#unity-loading-container` when Unity has started; this works on the old site too)

It exits 0 only if every `--wait-for` matched in time and there was no `[SelfTest] FAIL`, `[ContentPacks] FAILED` or uncaught
exception. It always kills Chrome and deletes the profile.

### Run it locally

```
# the live site, first visit, until Unity started + 20 s, then a repeat visit
node tools/web/smoke_load.mjs --url https://eurekaorwhatever.github.io/ChibiSmashUnity/ --wait-bar --settle 20 --warm --quiet --screenshot out/cold.png

# a built folder (served like GitHub Pages: no Content-Encoding), with the self-test
node tools/web/smoke_load.mjs --dir build/WebGL --query selftest=1 --timeout 600 \
  --wait-for "\[Startup\] menu ready" --wait-for "\[ContentPacks\] all packs ready" --wait-for "\[SelfTest\] PASS"

# throttled first visit (1 MB/s, 100 ms latency)
node tools/web/smoke_load.mjs --dir build/WebGL --throttle 1 --latency 100 --wait-for "\[Startup\] menu ready"
```

Options: `--dir`, `--url`, `--query`, `--throttle <MB/s>`, `--latency <ms>`, `--wait-for <regex>` (repeatable), `--wait-bar`,
`--settle <s>`, `--timeout <s>`, `--screenshot <png>`, `--warm`, `--gh`, `--out <json>`, `--chrome <path>`, `--quiet`.
It prints a short summary and one JSON line at the end.

Run one browser at a time on a small PC. A run downloads about 100 MB from the live site.

### In CI

The web-build workflow (planned, see "Status") runs the tool on the built folder before upload: first with `?selftest=1`
(menu ready, all packs ready, self-test pass), then a throttled first visit. A failure fails the job, so the live site is
left unchanged. Results appear as `::notice` annotations (annotations are public, logs need a sign-in).

## Before numbers (live site, measured 2026-11-28, headless Chrome with SwiftShader)

The old site has no `[Startup]` or `[ContentPacks]` lines, so "Unity started" is the loading bar being hidden.
This PC's real link was slow that day (about 0.3 MB/s), so the unthrottled and the 1 MB/s throttled runs look the same:
the throttle is a cap, it cannot make the link faster than it is.

| Run | First paint | Unity started (bar hidden) | Received before start | Total received |
|---|---|---|---|---|
| Cold, no throttle | 1.2 s | 358.1 s | 100.4 MB | 100.4 MB (14 requests) |
| Warm repeat (same profile) | 0.7 s | 7.2 s | 0.0 MB | 0.0 MB (served from cache) |
| Cold, throttle 1 MB/s + 100 ms | 0.7 s | 349.9 s | 100.4 MB | 100.4 MB (14 requests) |

Other facts from the console of the old build: the server sends no `Content-Encoding`, so Unity warns it could start faster
for `WebGL.framework.js.unityweb`, `WebGL.wasm.unityweb` and `WebGL.data.unityweb`. Screenshot of the first screen (age
question) after start: scratchpad `web/shots/live_cold.png`.

## After numbers (live build 7408819, 2026-11-29)

| Run | First paint | Menu ready | Received before menu | All packs ready | Total received |
|---|---|---|---|---|---|
| Cold, this PC (link ~0.14 MB/s that hour) | 1.4 s | 115.5 s | 15.2 MB | (background) | 15.2 MB at menu |
| Warm repeat, this PC | 0.3 s | 9.3 s | 0.0 MB | | 0.0 MB |
| Cold, CI, throttle 1 MB/s + 100 ms | | 23.3 s | 15.2 MB | | |
| Cold, CI, no throttle | | 8.6 s | | 10.1 s | 93.9 MB |

- Download before the menu: 100.4 MB -> 15.2 MB (6.6x less).
- This PC's line was ~0.3 MB/s for the "before" run and ~0.14 MB/s for the "after" run, so compare bytes and the CI
  1 MB/s run, not the raw seconds of the two local runs. At 1 MB/s the old 100.4 MB alone takes ~100 s to download.
- First-time visitors see the HTML age screen at once (screenshot `web/shots/live_after.png` in the session scratchpad).

## Status

Done: tools/web/smoke_load.mjs, WebSelfTest.cs (+ tests), web-build.yml smoke gate. Every deploy now waits for menu
ready, all packs ready and `[SelfTest] PASS` in headless Chrome.
