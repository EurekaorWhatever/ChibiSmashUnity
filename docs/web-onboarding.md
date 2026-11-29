# Web first launch: age and language on the loading page

On the web, a first visit downloads several MB before Unity can draw anything. So a **first-time visitor** answers
the first two first-launch questions (age, then language) on HTML screens. These screens show on the loading page
while Unity downloads behind them. The name step stays in the game, because it needs the Cloud Code name server.

## Files

| File | Job |
|---|---|
| `Assets/WebGLTemplates/ChibiClash/TemplateData/onboarding.js`, `onboarding.css` | The screens. `index.html` (perf agent) loads them and calls the hooks. |
| `Assets/ChibiClash/Editor/WebOnboardingBuild.cs` | WebGL post-build step. Writes `TemplateData/onboarding-strings.js` (13 keys × 16 languages + the language list, from `Resources/Loc`) and shrinks the copied js/css. |
| `Assets/Plugins/WebGL/ChibiOnboarding.jslib` | `ChibiWeb_TakeOnboarding()`, `ChibiWeb_MarkOnboarded()`. |
| `Assets/ChibiClash/Scripts/Game/GameManager.WebFirstLaunch.cs` | `TryParse`, applying the answer, `WebOnboardingDone` (SendMessage), marking the browser. One line in `GameManager.Awake` calls it. |
| `Assets/Tests/EditMode/Editor/WebOnboardingTests.cs` | Tests for the parser, the strings file and the shrinker. |

## Flow

1. `index.html` calls `ChibiOnboarding.start({root, lang})` after its browser check.
2. Is this a returning player? If yes, nothing shows:
   - localStorage `chibi.onboarded` is `'1'`; or
   - IndexedDB `/idbfs` (store `FILE_DATA`) has a key ending in `/PlayerPrefs`. The check never creates the database. If it hangs for 3 s, we treat the player as returning, and the game asks the questions itself.
3. **Age screen.** Same text, same rule (1 to 120, digits only) and same error as `AgeDialog`. Before any language is chosen, it uses the browser language if it is one of the 16, else English. This matches `Loc.DeviceLanguage()`.
4. **Language screen.** Same as `LanguageDialog`:
   - search by English name, native name or code;
   - rows show the native name only;
   - the browser language starts selected;
   - the button reads "CONFIRM · <native name>".
5. When both are answered:
   - localStorage `chibi.pendingOnboarding` = `{"v":1,"age":N,"lang":"th"}`;
   - if Unity is ready, `SendMessage('GameManager','WebOnboardingDone',json)`;
   - the screen shows "Getting the game ready… NN%".
6. The game applies the answer, but only if its save has no age yet. It saves age, age group and language, switches the UI language and closes its age and language windows. Then `ChibiWeb_MarkOnboarded` sets `chibi.onboarded`=`'1'` and calls `window.ChibiOnboardingApplied()`. The overlay fades out, and the game's own name window is next.

## Storage keys (localStorage)

| Key | Value | Who writes / removes |
|---|---|---|
| `chibi.pendingOnboarding` | `{"v":1,"age":25,"lang":"th"}` | Page writes. The game takes it at startup (and removes it). The page removes it when the game confirms. |
| `chibi.onboarded` | `'1'` | The game (jslib), once age and language are both saved. This includes players who answered in the game itself. |

## Edge cases

- **Returning players** never see the screens.
  - Players from before this feature are covered by the PlayerPrefs check. The game also marks them at the next launch.
- **Site data cleared:** everything is gone, so the visit counts as a first visit again.
- **Unity ready before the answers:** the overlay stays until the player finishes. Keys and clicks stop at the overlay, so the game behind never gets them.
- **Unity ready after the answers:**
  - the game takes the stored answer at startup;
  - SendMessage is also sent (it is retried 4 times, and repeats do nothing);
  - if the game never confirms, the overlay hides after 15 s, and the game's own windows take over.
- **Answers given but the page closed before the game ran:** the next visit skips straight to "Getting the game ready".
- **Download failed** (`failed(message)`): the message shows in the overlay with a RETRY button (reloads). Stored answers are kept.
- **Esc** never skips a step. On the language screen it clears the search.
- **Gamepad:** D-pad or stick plus A, like the game:
  - age: up/down ±1, left/right ±10;
  - language: up/down moves, left/right jumps 7.
- **Reduced motion:** no speed lines, bar animation or fade.

## How to test

- EditMode: `WebOnboardingTests`.
- WebGL build, then a fresh browser profile (or clear the site data):
  1. Age and language show during the download.
  2. Answer both, then wait. The game should open on the **name** window, in the chosen language.
  3. Reload: no HTML screens.
  4. DevTools > Application > Local Storage should show `chibi.onboarded = 1`.
- Answer slowly, after the game has loaded behind the overlay. The game should still get the answer (via SendMessage).
- Phone portrait: the screens fill the window; the list scrolls; the search box does not pop the keyboard by itself.
- Screenshots: `production/qa/evidence/web-onboarding-{age,lang,th,ready}-{1280x720,390x844}.png`.
  - They come from a preview page with fake progress.
  - IndexedDB was disabled there, because `file://` has none in headless Chrome.
