# Web loading: code size, caching, loading page, startup

Goal (user, 2026-11-28): the first visit by anyone opens as fast as possible, with the same or better quality and
systems. On this PC the line gives about 0.94 MB/s with 2.2 s to the first byte, so the bytes before the menu decide
everything. Moving the art into download-on-demand content packs is described in `docs/web-loading.md`. This page
covers everything else.

## Before (live site, measured 2026-11-28 with curl)

| File | On the wire | Notes |
|---|---|---|
| `WebGL.data.unityweb` | 89.6 MB (85.5 MiB) gzip | all art in Resources |
| `WebGL.wasm.unityweb` | 15.5 MB (14.7 MiB) gzip | **62.9 MB raw** (`wasmFileSize` in the loader) |
| `WebGL.framework.js.unityweb` | 94 KB gzip | |
| `WebGL.loader.js` | 17 KB (Pages gzips it) | |

- About 105 MB before the game can start, which is roughly 110 s at 0.94 MB/s.
- `Cache-Control: max-age=600` on every file, and we cannot change it.
- Unity's cache (IndexedDB) kept only the data file. It asked the server again on every visit. The wasm and the
  framework were not kept at all.
- Default Unity page: a white page with a small Unity logo until the loader arrives, and an `alert()` on failure.

## What changed

All build settings are applied **only while the web build runs** and restored afterwards
(`Assets/ChibiClash/Editor/WebBuildPerf.cs`, called from `WebBuild.cs`). Every `old -> new` value is written to
`build-info.txt` next to `index.html`.

| Setting | Before | Now | Why |
|---|---|---|---|
| Compression | Gzip + fallback | **Brotli + fallback** | smallest download; Pages cannot send Content-Encoding for pre-compressed files |
| Name files as hashes | off | **on** | a file's name changes only when its content does, so the page can cache it forever |
| Data caching | on | on | needed for the browser cache below |
| Wasm 2023 | off | **on** | native wasm exceptions + SIMD: less code and faster code |
| Managed stripping (WebGL) | Minimal | **Medium** | Minimal copied every package assembly whole |
| IL2CPP code generation | OptimizeSpeed | OptimizeSpeed (kept) | rollback netcode re-simulates frames, so runtime speed matters |
| WebGL code optimization | default (logged) | **DiskSizeLTO** | smallest wasm; LTO makes the build slower |
| Page template | Default | **PROJECT:ChibiClash** | instant branded page (below) |
| Package `com.unity.visualscripting` | installed | **removed** | no script, scene, prefab or asset uses it (its script GUIDs were checked); nothing depends on it |

`Assets/link.xml` keeps what the linker cannot see:

- the game (`Assembly-CSharp`: JsonUtility saves, Loc tables);
- the Unity Gaming Services we use, kept whole (Core, Authentication, Multiplayer with Lobby and Relay, QoS, Cloud Code,
  Friends, Wire, and Cloud Save if it is ever added), because they create their JSON models by reflection;
- **Inference Engine: only the model asset types**, not the whole assembly. It builds layers and ops in plain code. Its
  only reflection is the iOS BLAS plugin and the HuggingFace tokenizers, and neither is used here. The model now comes
  from the `pose` content pack, which the linker cannot see.

### Loading page (`Assets/WebGLTemplates/ChibiClash/`)

- Paints at once: the CSS and the splash (CHIBI in red, CLASH in white with a blue outline, on navy) are inline. There
  is no image and no font to wait for.
- Progress bar with %, then "Starting the game..." once every file has arrived. The status line is in the browser's
  language (our 16 languages, else English).
- If loading fails, a clear message with a "Try again" button replaces Unity's `alert()`.
- A browser without wasm SIMD or exceptions is asked to update, and the game is not downloaded.
- Repeat visits: `cacheControl` returns `immutable` for the three hashed build files, so they come from IndexedDB with
  **no network request**. Content packs and UnityWebRequest keep Unity's default rule.
- The tab title is "Unity Web Player | Chibi Clash" straight from the template. The 960x600 window, the footer, the
  fullscreen button and the mobile full-window layout are the Default template's.
- Hook points for the HTML onboarding (owned by the onboarding agent, `TemplateData/onboarding.js`/`.css`):
  `#chibi-onboarding`, `ChibiOnboarding.start / progress / unityReady / failed`. Both files load **without blocking**,
  so the splash and the game download never wait for them. Calls made before `onboarding.js` arrives are replayed.
- Console timings: `[Web] page script started`, `loader script ready`, `all build files downloaded`,
  `game engine running`, and `menu on screen` (the page sees the game's log line). The same values are in
  `window.chibiLoadTimes`, in ms since navigation.

### Startup work

The game logs `[Startup] menu ready in N ms` once: `Time.realtimeSinceStartup` at the first repaint of the main menu
or a first-launch dialog (`GameManager.Startup.cs`, a one-line hook in `DrawMenus`). On the web the engine clock
starts after the download, so this measures the game's own startup only.

Nothing else needed deferring:

- Fonts already load lazily, the first time a script is drawn.
- Unity Services start only on demand. The account restore returns at once without a saved account.
- `Loc` reads two tables (English and the current language).
- The first scene holds only GameManager and the camera.
- The one preloaded asset is the Input System actions, which the menu needs.

The only other work before the menu is the game's own loading page (weapon art, every fighter's art, a 0.45 s hold, a
wipe). It is designed UX, so it was left alone. Shortening it is a design call.

## GitHub Pages facts (measured 2026-11-28, curl, `Server: GitHub.com`)

- Pages **gzips on the fly** when asked for `application/wasm` and `application/octet-stream`. It never uses Brotli.
  Measured: `kripken.github.io` ammo.wasm 750 KB -> 293 KB, `webassembly.github.io` libwabt.wasm 629 KB -> 213 KB,
  `emilk.github.io` egui wasm **12.0 MB -> 4.5 MB**, `threejs.org` DamagedHelmet.bin 559 KB -> 276 KB.
- `.unityweb` files are served as `application/vnd.unity` with no Content-Encoding.
- Unity 6000.6.7 loader: **with** the decompression fallback, it downloads the wasm itself and compiles it only after
  the download finishes. It unpacks every file in JavaScript (in a worker), and **does so again on every visit**, because
  IndexedDB stores the compressed bytes. **Without** the fallback, the framework uses `instantiateStreaming`, so it
  compiles while downloading.

## Open decision: Brotli + fallback (chosen) vs. Disabled

| | Brotli + fallback (now) | Disabled (Pages gzips) |
|---|---|---|
| First-visit bytes | smallest (Brotli is usually 15-20% below gzip on wasm, less on textures) | gzip size |
| Unpacking | JavaScript, after each file, every visit | browser, native, while downloading |
| Wasm compile | after the download | during the download (streaming) |
| Repeat visit | no network (immutable cache) + JS unpack | data from IndexedDB; wasm from the HTTP cache (a 304 after 10 min) |
| Unknowns | none | Pages' on-the-fly gzip tested only up to 12 MB; raw files are 3-4x bigger on disk |

To switch: set `WebBuildPerf.Compression = Disabled` and `DecompressionFallback = false`. Decide with one A/B
measurement on the real line. The bytes column comes from `build-info.txt`, the time from the console lines above.

## After (fill in from the next build's `build-info.txt`)

| File | Before | After |
|---|---|---|
| data | 89.6 MB | |
| wasm | 15.5 MB gzip (62.9 MB raw) | |
| framework | 94 KB | |
| `[Startup] menu ready` | not logged | |
| `[Web] menu on screen` | not logged | |

## How to verify

1. Let Unity import, then commit the new `.meta` files under `Assets/WebGLTemplates/ChibiClash/`. Visual Scripting
   leaves the project on this import.
2. EditMode tests: `WebLoadingPerfTests` (and the whole suite: Medium stripping does not affect the editor).
3. Web build: menu **Chibi Clash/Build Web Version (GitHub Pages)**. Then read `build/WebGL/WebGL/build-info.txt`:
   the "web settings" lines must show `wasm2023`, `codeOptimization` and `template` changed, the `Build/` sizes, the
   kept engine modules and the largest assets.
4. Serve the build folder and open it in Chrome. Look for the splash, the % and the `[Web]` / `[Startup]` console lines.
   Play one match vs CPU, open the online menu, and turn on the camera if possible: that tests Medium stripping
   against UGS, content packs and the pose model. Reload: the console should say "served from the browser cache
   without revalidation" for the three build files.
5. If `git status` shows `ProjectSettings/ProjectSettings.asset` changed after a local build, discard it. The settings
   are restored in memory, but Unity may have saved the build-time values to disk mid-build.
