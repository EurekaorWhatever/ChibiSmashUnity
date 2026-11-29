# Web loading: progress checklist

Task: download heavy art on demand (content packs) so the web menu starts fast. Not committed, not pushed. See docs/web-loading.md.

- [x] git mv content out of Resources into Assets/ChibiClash/Content (Animations, Stages/<5 ids>, Models, Audio/Sfx), GUIDs kept
- [x] UI sounds (core_ui_*) kept in base build: Resources/Audio/Ui
- [x] Stage thumbnails 480x270 in Resources/StageThumbs/<Id>.png (+ .meta)
- [x] Folder .meta files
- [x] ContentIndex.cs, ContentPacks.cs (Load, LoadAll, Ensure, Prefetch, editor / standalone / WebGL backends, CI log lines)
- [x] Call sites: SpriteAnim, StageDesign, Stage (thumbs), StageAtmosphereFx, CameraPose, ChibiAudio
- [x] GameManager: prefetch, PrepareMatch Ensure + progress bar, online gating (Quick Match, room OK, join, invite accept)
- [x] Loc keys (en.json): content.downloading_fighters, content.download_failed
- [x] ContentBuild.cs + WebBuild hook (2 lines) + Windows preprocessor + build-info sizes
- [x] Crunch step over Content (ContentBuild.CrunchContentForWeb)
- [x] Tests: Assets/Tests/EditMode/Editor/ContentPacksTests.cs; FightClipsTests updated
- [x] docs/web-loading.md
- [x] compile_check.py: OK 0 / OK 0
- [x] .gitignore for Assets/StreamingAssets/Content
- [x] Fonts: Hans/Jpan/Kore/Thai moved to Content/Fonts (fonts_* packs), FontBank + GameManager wiring, tests, docs
- [ ] NOT DONE (needs Unity): run the tests, Play Mode check, Windows build, WebGL build (steps in the final report)

## Web onboarding

HTML age + language screens on the loading page (ui-programmer agent). Not committed. See docs/web-onboarding.md.

- [x] GameManager.WebFirstLaunch.cs (TryParse, apply, WebOnboardingDone, MarkOnboarded) + Assets/Plugins/WebGL/ChibiOnboarding.jslib + 1-line hook in GameManager.Awake (TakeWebOnboarding after Loc.Use)
- [x] Assets/Tests/EditMode/Editor/WebOnboardingTests.cs (TryParse valid / out of range / bad lang / garbage / empty / too long + language list equals languages.json)

## Code size, caching, loading page, startup

performance-analyst agent, 2026-11-28. Not committed. See docs/web-loading-perf.md.

- [x] Assets/ChibiClash/Editor/WebBuildPerf.cs: Brotli + fallback, hashed names, data caching, Wasm 2023, Medium stripping (WebGL), IL2CPP OptimizeSpeed, code optimization DiskSizeLTO, template PROJECT:ChibiClash; all restored after the build; old -> new in build-info.txt
- [x] build-info.txt report: Build/ file sizes, kept engine modules + reasons, 25 largest assets (public-safe paths)
- [x] WebBuild.cs: Apply / Report / Restore hooks (replace the old gzip lines)
- [x] Assets/link.xml: Assembly-CSharp + UGS (Core, Auth, Multiplayer, QoS, Cloud Code, Cloud Save if present, Friends, Wire) kept whole; Inference Engine model asset types only
- [x] com.unity.visualscripting removed (manifest + lock): 0 GUID references, no dependents
- [x] Assets/WebGLTemplates/ChibiClash: instant splash, % bar, 16-language status, error panel, wasm SIMD/exceptions check, immutable cache for hashed build files, [Web] timings, onboarding hook points (non-blocking)
- [x] GameManager.Startup.cs + 1-line hook in DrawMenus: "[Startup] menu ready in N ms"
- [x] Assets/Tests/EditMode/Editor/WebLoadingPerfTests.cs
- [x] docs/web-loading-perf.md
- [x] compile_check.py: OK 0 / OK 0
- [ ] NEEDS UNITY: import (template .meta files), run the EditMode tests, web build, fill the "After" table, A/B Brotli vs Disabled
- [x] TemplateData/onboarding.js + onboarding.css (age, language, getting-ready, error; keyboard, pointer, gamepad; phone layout) + new Loc key web.getting_ready in all 16 tables
- [x] Assets/ChibiClash/Editor/WebOnboardingBuild.cs (onboarding-strings.js + shrinks onboarding js/css in the build) + 5 more tests in WebOnboardingTests.cs
- [x] compile check OK 0 / OK 0 (note: csproj still lists the removed visualscripting DLLs; checked with those missing refs skipped)
- [x] Screenshots production/qa/evidence/web-onboarding-{age,lang,th,ready}-{1280x720,390x844}.png (viewed; phone shots via a true 390px iframe)
- [x] docs/web-onboarding.md
- [ ] NOT DONE (needs Unity / a WebGL build): run WebOnboardingTests, WebGL build, check onboarding-strings.js + the hand-over in a fresh browser
