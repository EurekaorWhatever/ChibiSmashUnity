# Smoothness Audit: fight animation (2026-11-29)

Static audit (code reading plus Python/Pillow measurement of every fight sheet clip). No Play Mode, no unity-mcp, simulation untouched.
User rule: nothing may lower art resolution, frame counts, effects, feel or gameplay timing. Fixes that would trade something away are listed, not applied.
Earlier audit: docs/performance/2026-11-11-smoothness-audit.md (camera feedback, HUD, load hitches).

## What is already right

- Frame choice uses real time with fractional accumulation. FighterVisual adds `Time.deltaTime` to `clipT` / `oneShotT` each render frame, and `SpriteClip.Frame` / `FramePhased` / `FrameNormalized` take the floor of the accumulated time. Nothing is stepped per sim tick. Hitstop slows the clip through `Time.timeScale` (0.05), just as it slows the sim.
- Positions are interpolated between the last two ticks (ChibiSimView.cs:566-606). The camera uses `SmoothDamp` on unscaled dt (ChibiSimView.cs:1191-1194), and shake is Perlin noise capped at 0.55 u (ChibiFeel.cs:170).
- No per-frame Resources / ContentPacks loads in the fight. Clips are preloaded and sliced once, and later lookups are dictionary hits.
- Loop seams are clean: Idle / Guard / Fall / Run seam difference is at or below a normal in-loop step for all 5 fighters.

## Findings, ranked by how visible they are

### V1. Move clips play at very uneven rates (30 fps art remapped onto sim phases): biggest cause of "not smooth"
Each move clip has 18 drawings: 6 startup, 6 active, 6 recovery (sheet_anims.py STRIKE=6, RECOVER=12). `FramePhased` stretches each group over its sim phase. Across all 108 moves with a sheet:
- recovery plays at a median of 15 fps and a minimum of 8.6 fps. **50 of 108 moves run their recovery below 15 fps** (smashes and specials with 36-42 recovery ticks play 6 drawings in about 0.65 s, so each drawing is held about 110 ms). Worst: lyra_comet, ren_usmash, taro_dsmash, taro_fallingspear, ren_fsmash, taro_usmash (9 fps), ren_dsmash, taro_fsmash, kaia_ccc, bruna_meteor, lyra_dsmash, taro_reaper (10 fps).
- startup runs above 60 drawings/s on 22 moves, and active above 60 on 53, so drawings are skipped at 60 Hz.
- The rate jumps at the phase boundaries (for example kaia_ftilt goes 72 -> 72 -> 20 fps).
Why it is not fixed in code: the only code-side remedies are (a) cross-fading between drawings, which sheet_anims.py rules out on purpose because two blended drawings read as a ghost, or (b) ending the recovery early and showing idle, which hides that the fighter is still punishable and so changes game feel. **The quality-preserving fix is art:** regenerate the move clips with more recovery drawings (and active drawings for long-active moves) sized to each move's phase lengths in movesets.csv, so that every phase plays near 30 fps. That means more frames, not fewer. The cost is download size (see web-load-speed goal), which is the user's call.

### V2. Squeezed startups never showed the smear drawing at 60 Hz: FIXED
For startups of 4-5 ticks (fewer than 6 drawings fit), the floor pick showed wind-up 1,2,3,4 and then the strike. The motion-blur smear drawn just before the strike (frame 5) was never on screen. See "Fixes" below.

### V3. Ren's air and run clips are drawn much smaller than his idle (scale pop on every idle <-> run / jump / fall change)
Figure height relative to Idle_Sheet: Sheet_Run 0.73, Sheet_Jump 0.57, Sheet_Fall 0.57. Silhouette area: 0.56 / 0.79 / 0.59. The other four fighters stay at 0.8-1.0 (pose differences). The contact sheet confirms Ren's run figure is visibly smaller. This is an art fix in Ren's moveset-sheet cut or the generator scale for those panels. It cannot be fixed in code without guessing a per-clip scale.

### V4. Feet height jumps between clips (visible hop on idle <-> run / hit)
Lowest opaque row compared with Idle_Sheet frame 0 (frame height 256 px, + = lower, - = higher):
- Sheet_Run: Lyra -2..-12 and Taro -4..-10 never touch the ground (they float while running). Kaia -6..+8 and Bruna -8..+9 sink below the floor on the down step. Ren -7..0 is fine.
- Sheet_Hit frame 0: +10 Kaia, +10 Bruna, +10 Ren, +5 Lyra, +6 Taro (the recoil frame drops the feet into the floor).
- Sheet_Jump frame 0: -4..-7 for everyone (fine for take-off).
- Move_*_jab frame 0: Kaia +5, Taro +7, Bruna +3. Every other move's first and last frames are within 2 px of idle, and every move's last frame matches idle exactly (good).
These are art fixes (re-anchor the pivot in sheet_anims.py for those clips).

### V5. Hard pose cuts inside clips (biggest single-step changes)
Worst frame-to-frame differences (premultiplied colour diff %, silhouette IoU). Pipeline median step is 1.55 %, p90 5.1 %.
1. Bruna/Sheet_Ultimate 12->13 (20.2 %, IoU 0.57)
2. Bruna/Sheet_Ultimate 11->12 (17.5 %), the strike
3. Bruna/Move_bruna_meteor 4->5 (16.2 %)
4. Bruna/Move_bruna_meteor 14->15 (16.2 %, IoU 0.30): recovery cut to idle
5. Bruna/Sheet_Ultimate 20->21 (16.1 %, IoU 0.30): recovery cut to idle
6. Bruna/Sheet_Ultimate 10->11 (15.5 %, IoU 0.02): ghosted charge to solid
7. Bruna/Sheet_Ultimate 2->3 (13.6 %, IoU 0.02): solid to ghosted charge
8. Bruna/Move_bruna_sspec 14->15 (13.4 %, IoU 0.15)
9. Bruna/Move_bruna_nspec 14->15 (12.9 %, IoU 0.08)
10. Bruna/Move_bruna_seismic 6->7 (11.9 %)
11. Bruna/Move_bruna_sspec 4->5 (11.8 %)
12. Bruna/Move_bruna_nair 6->7 (11.7 %)
13. Bruna/Move_bruna_dair 14->15 (11.1 %, IoU 0.15)
14. Lyra/Move_lyra_jab 11->12 (10.4 %, IoU 0.39)
15. Lyra/Move_lyra_dspec 14->15 (10.1 %, IoU 0.39)
Pattern: **frame 14->15 of almost every move (all five fighters, IoU 0.05-0.4) is a hard cut from the follow-through drawing to the standing idle drawing.** Combined with V1, that cut lands after about 0.3-0.4 s of near-static drawings, so the pop reads strongly. Also all five Sheet_Ultimate clips cut from solid to a semi-transparent ghost at 2->3 and back at 10->11 (silhouette IoU about 0). This is a design choice, flagged only because it reads as a flicker. Sheet_KO frames 9-13 are empty on purpose (fly-off).
Art fix: add 2-3 in-between drawings (follow-through to standing) in recovery_frames(). This goes together with V1.

### V6. Run cycles are two key drawings warped, not a leg cycle
Sheet_Run's aligned silhouette is identical at frames 0 and 6 (IoU 1.0). The 10 frames between are transforms of two drawings (lean/bob), so legs do not step and the run reads as gliding. Run playback is a fixed 30 fps regardless of ground speed (FighterVisual.LocoFrame). Art: a real run cycle per fighter from the moveset sheets. Code (FighterVisual owner): scale run playback by |vx| / run speed.

### V7. Turnaround pops to idle for one frame and restarts the run cycle
FightClips.StateOf has no hysteresis on the 0.6 u/s run threshold. Ground accel is about 1.17 u/s per tick, so a direction reversal spends about 1 tick inside |vx| < 0.6. That shows Idle_Sheet frame 0 for 1-2 render frames, and Run restarts at frame 0 (clipT reset). Fix (FighterVisual owner): a short dwell (about 3 ticks) before Run drops to Idle, or keep clipT across Run -> Idle -> Run within that dwell. Visual only.

### V8. Move clips start one render frame in
PlayMoveClip resets oneShotT, then Tick adds dt before sampling, so the first frame shown is at t = dt and frame 0 (ease out of idle) is skipped on squeezed startups. Low visibility. FighterVisual owner.

### Camera and other stutter checks
- Camera: SmoothDamp 0.22 s position / 0.30 s zoom / 0.12 s cinematic focus, all on unscaled time. Shake is smooth Perlin noise (trauma squared, max 0.42 u). Punch zoom is at most 12 %. There are no zoom steps. Minor issue: `Center(i)` reads the fighter transform, which carries the hit-shake x offset (ChibiSimView.cs:603), so the vibration leaks very slightly into framing (filtered by the 0.22 s spring; not worth a change).
- GC: incremental GC is on (note: WebGL cannot run it incrementally). HUD strings are cached. Fx.Text / Fx.Comic allocate one Popup per hit only. No per-frame loads in LateUpdate.
- Texture filtering: sheets have no mipmaps. The new ChibiClash/SpriteSmooth shader (coordinator, 2026-11-29) handles minification, so this is not changed here.

## Fixes

| File | Change |
|---|---|
| Assets/ChibiClash/Scripts/Fighter/SpriteAnim.cs (`SpriteClip.FramePhased` -> new pure `SpriteClip.PhasedIndex`, const `CompressedStartupRate = 60`) | Only when the startup is squeezed above 60 drawings/s (startup < 6 ticks for a 6-drawing wind-up), the nearest pre-strike drawing is picked instead of the floor pick, capped below the strike frame. At 60 Hz: 5-tick startup 1,2,3,4 -> 1,2,4,**5(smear)**; 4-tick 1,3,4 -> 2,3,**5**. The number of frames on screen and the strike timing are unchanged. Non-squeezed startups and the active / recovery phases are unchanged. About 20 moves benefit (all 4-5 tick startups). |

Tests: Assets/Tests/EditMode/Editor/SpriteClipTimingTests.cs (see the report section below).

## Tests and verification

- New: Assets/Tests/EditMode/Editor/SpriteClipTimingTests.cs (6 tests): SqueezedStartup_FiveTicks_ShowsSmearBeforeStrike, SqueezedStartup_FourTicks_ShowsSmearBeforeStrike, UnsqueezedStartup_FifteenTicks_KeepsFloorTiming, AnyStartup_AtFirstActiveFrame_ShowsStrikeFrame, AfterTheMove_HoldsLastFrame, ActiveAndRecovery_SqueezedStartup_UnchangedFloorMapping.
- `python -P tools/ci/compile_check.py`: Assembly-CSharp OK (0 errors), Assembly-CSharp-Editor OK (0 errors).
- Not run in Unity yet (the editor was busy with another agent). The fail-before / pass-after check was done by emulating the old and new C# in float32 Python: the old code fails both squeezed-startup tests (5 ticks: 1,2,3,4; 4 ticks: 1,3,4), the new code passes all six, and the other four tests pass on both, which shows timing is unchanged where it should be. Run the EditMode suite once the editor is free.
- Existing FighterVisualSheetTests.MoveClip_WithPhases_StrikeFrameLandsOnFirstActiveFrame uses a 0.3 s startup (20 drawings/s, not squeezed), so it is unaffected.
