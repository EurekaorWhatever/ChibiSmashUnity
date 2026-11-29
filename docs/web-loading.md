# Web loading: content packs

The web build used to ship all art in the first download (85.5 MB WebGL.data + 14.7 MB wasm). Now the heavy art lives in
**content packs** (AssetBundles) that are fetched on demand. The base build keeps only what the menus need. Quality is
unchanged: the packs hold the same assets with the same importer settings (the web crunch recipe is applied to them too).

## What is where

| Place | Content | In the first download |
|---|---|---|
| `Assets/ChibiClash/Resources` | Characters (portraits, body art), Weapons, Fonts (`Latn` NotoSans for Latin/Greek/Cyrillic and the tiny `HansNames`/`JpanNames`/`KoreNames` endonym subsets the language picker needs), Loc, Fx shaders, `Stages/Fx` (atmosphere atlas), `StageThumbs/<Id>.png` (480 px menu thumbnails), `Audio/Ui` (menu sounds), `Audio/sfx_meta.txt` | yes |
| `Assets/ChibiClash/Content` | the packs below | no |

| Pack | Source folder under `Content/` | Needed by |
|---|---|---|
| `anim_kaia`, `anim_bruna`, `anim_ren`, `anim_lyra`, `anim_taro` | `Animations/<Id>/` | a match with that fighter |
| `stage_mountain`, `stage_plain`, `stage_volcano`, `stage_birdlair`, `stage_ocean` | `Stages/<Id>/` | a match on that stage |
| `sfx` | `Audio/Sfx/` (every fight sound except `core_ui_*`) | every match |
| `pose` | `Models/` (MoveNet Sentis model) | the camera only |
| `fonts_hans`, `fonts_jpan`, `fonts_kore`, `fonts_thai` | `Fonts/<Script>/` (full Noto CJK / Thai font + OFL.txt, 0.3-1.0 MB each) | UI in that language |

Asset keys are unchanged: `"Animations/Kaia/Cast"`, `"Stages/Mountain/Full"`. `ContentPacks.PackOf(key)` is the one mapping
(runtime, `ContentBuild` and the tests all use it). A key that maps to no pack is a normal Resources asset.

## Runtime API (`Scripts/Core/ContentPacks.cs`)

- `Load<T>(path)` / `LoadAll<T>(folder)`: the asset, or null when its pack is not loaded. Never blocks, never throws.
  Callers already treat null as "art missing" (procedural fallback), and `SpriteAnimLibrary` remembers nothing while the
  pack is absent, so a clip loads as soon as the pack arrives.
- `Ensure(packs, progress)` returns a `ContentOp` (yieldable; `IsDone`, `Failed`, `Progress`). Failed packs are retried 3
  times (1 s, 2 s back-off); calling `Ensure` again after a failure restarts.
- `Prefetch(packs)`: background queue, one pack at a time, paused while any `Ensure` is waiting.
- Backends: **Editor** reads the Content folder with AssetDatabase (no bundle builds; every pack counts as ready). Menu
  `Chibi Clash/Content/Simulate Pack Download` makes the editor behave like the web (1.5 s per pack, progress bar,
  not-loaded fallbacks). **Standalone**: `StreamingAssets/Content/<platform>/` with `LoadFromFileAsync`. **WebGL**:
  `Content/WebGL/` next to index.html, `UnityWebRequestAssetBundle.GetAssetBundle(url, hash, crc)` so the browser
  (IndexedDB) keeps unchanged packs between visits. `index.txt` (pack, hash, crc, bytes) is fetched with a unique query
  string so it is never stale; the bundles themselves are cached by hash.
- Logs for CI: `[ContentPacks] index loaded: N packs`, `[ContentPacks] all packs ready: N packs, X.X MB in T ms`,
  `[ContentPacks] FAILED <pack>: <error>`.

## Fonts

`FontBank` loads the full script fonts through `ContentPacks`. Until the pack arrives `FontBank.Get` returns null, which is
the same fallback as before (normal font; CJK in the language list uses the Names subsets), so text never disappears.
The UI language's pack is requested the moment the language is known: `FontBank.EnsureLanguageFont()` in `GameManager.Awake`
(saved language, or the web onboarding choice), again whenever the language changes (`FontBank.LanguageScript`), and for
th/zh/ja/ko a loading step holds the menu until it is ready (tiny; a failed download does not hold it). The Home prefetch
puts that pack first and the other font packs after the stages. Font packs are not in `OnlinePacks` or `MatchPacks`, but
are in `AllPacks` (the "all packs ready" log). Each font pack carries its own copy of NotoSans (about 0.35 MB, the font's
Latin fallback reference): the Resources copy cannot be shared across a bundle boundary without making Latn a pack too.

## Game flow (GameManager)

- Menu up: `StartContentPrefetch` queues the UI language font pack, the last fighter (`SaveData.lastFighter`), `sfx`, the other fighters, the stages,
  then `pose`. Locking in a fighter promotes its pack.
- Local match (Vs CPU, training, arcade, 4-player dev match): `PrepareMatch` does `Ensure(both fighters + stage + sfx)`
  behind the wipe, with a progress bar and "Downloading fighters NN%". On failure the wipe is cancelled with a toast.
- Online (netcode protocol untouched): Quick Match card, CREATE ROOM's OK, JOIN and invite ACCEPT stay disabled and show
  "Downloading fighters NN%" until ALL fighter packs, ALL stage packs and `sfx` are present (`OnlineContentReady`), because
  lockstep peers start together and a peer about 5 s late is dropped. Entering the online pages starts that download at once.
- Camera: `MoveNetPoseSource.EnsureLoaded` returns false (not an error) until `pose` arrived and asks for it once.

## Adding content

1. Put the file under `Assets/ChibiClash/Content/<Animations|Stages|Audio/Sfx|Models>/...` (same relative path as the key).
   A new character or stage needs its id added to `ContentPacks.FighterIds` / `StageIds`.
2. Load it with `ContentPacks.Load`, never `Resources.Load` (a test enforces this).
3. Menu-time assets belong in Resources (keep them small); anything only a match needs belongs in a pack.
4. `tools/art` and `tools/audio` generators still print `Resources/...` roots in their docstrings: point their output at
   `Assets/ChibiClash/Content/...` for Animations, Stages (not `Stages/Fx`) and `Audio/Sfx` (UI sounds go to `Resources/Audio/Ui`).

## Builds

- WebGL: `WebBuild` calls `ContentBuild.CrunchContentForWeb()` (CI only, same recipe as Resources) and, after the player,
  `ContentBuild.BuildForWebBuild(output)`, which writes `output/Content/WebGL/<pack>` + `index.txt` and appends per-pack sizes
  and the `Build/` file sizes to `build-info.txt`. A local menu build is not crunched (importer edits are CI-only), so its packs are much larger.
- Windows/standalone: `ContentBuild` is an `IPreprocessBuildWithReport`: it builds the packs into
  `Assets/StreamingAssets/Content/<platform>/` before the player and removes them after (git-ignored).
- Manual: `Chibi Clash/Content/Build Packs (active target)` (-> `build/Content/<platform>`),
  `Chibi Clash/Content/Measure LZ4 vs LZMA (active target)` (logs both totals).
- Compression: LZ4 (chunk based) by default. GitHub Pages sends no Content-Encoding for bundles, the payload is already
  compressed (crunched textures, Vorbis), so LZMA would gain little and costs a whole-bundle decompress on the browser main
  thread. This is reasoning, not a measurement: run the measure menu in a CI-style crunched build and pass
  `-chibiPackLzma` to switch if LZMA is clearly smaller.

## Pack sizes

Measured only when a build runs; they are written to `build-info.txt` of each web build (section "content packs"). Source sizes
for reference: Animations ~47-71 MB per character on disk (raw PNG), Stages 11-16 MB each, Audio/Sfx 15 MB, model 9 MB.

## Unverified (check on the first web build)

- Unity 6.6 WebGL IndexedDB caching of `GetAssetBundle(url, hash, crc)` (the docs folder has no entry for it).
- `AssetBundleBuild.addressableNames` with `LoadAsset<Sprite>`/`<Texture2D>` of a sprite-mode texture, and a Sentis `ModelAsset` inside a bundle.
- Whether a CRC mismatch happens for LZ4 bundles (the loader retries once without the CRC).
- Memory: downloaded bundles stay resident (compressed) for the session.
