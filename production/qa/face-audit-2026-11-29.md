# Face audit (2026-11-29) - working notes

User report: "some of the characters, I cannot see the face and the eyes while fighting."
Later requirement: every fighter's face shows eyes, eyebrows, nose and mouth during fights.
Fixed before or outside this audit (not redone here):
- guard / parry shield now uses Art.Bubble (clear centre);
- minification: coordinator added the "ChibiClash/SpriteSmooth" shader (Art.FighterMat). Mipmap / crunch settings left alone on purpose.

## Tooling
- unity-mcp driven from a python stdio client (scratchpad/facefix/mcp.py, rc.py); camera renders read back as base64.
- Play Mode: GameManager.DevLaunchVsCpu(p1, p2, 0). Offline frame analysis with Pillow / numpy (scratchpad/facefix/*.py).

## Results

### 1. Stun ring over the eyes - NOT A CAUSE
- FighterVisual.cs:153 builds the ring (0.6 x 0.2, sortBase+15); :83 moves it to local y 1.3 for drawn bodies.
- Sheet frames: 256 px = 2.372 world units, feet pivot 0.04, feet at y -0.72. So the ring covers y 1.2..1.4, which is
  cell rows ~17..39. The highest head top in Sheet_Hit is row 43-45 (head top about y 1.15), so the ring stays above the hair.
- Drawn over every Sheet_Hit and Sheet_Launch frame of all 5 fighters (the clips shown while stunned): it never touches
  a face. It only crosses Bruna's hammer and Taro's spear in a few Launch frames.
- Evidence: production/qa/evidence/face-audit-stun-ring.png

### 2. Bloom blowing out face highlights - MINOR, NOT FIXED (trade-off)
- ChibiPostFx.cs:51 threshold 0.82 (scatter 0.68, intensity 0.8-1.35 by stage, +1.6 punch on KO / ult).
  Skin is about (0.98, 0.88, 0.78), above the threshold, so faces get a faint glow.
- Measured on stage 0, camera 5.5: threshold 0.82 vs 1.0 on the head crops differs by 6-7/255 on average (max 40).
  The face is a little hazier and the eye stroke a little lighter. It does NOT clip to white.
- Raising the threshold to 1.0 would stop the faint glow, but it would also stop bloom on everything drawn at
  LDR white (ChibiBladeTrails.cs:10 says the trail cores rely on 0.82, plus stage lights). That dims effects, so it
  is not applied. It is listed for the user.
- Evidence: production/qa/evidence/face-audit-bloom-0.82-vs-1.0.png (Kaia / Ren, threshold 0.82 then 1.0).

### 3. Facing / back of the head - NOT A CAUSE
- All 164 non-KO/Launch clips (5 fighters) are drawn facing right in the source (mid frame of each checked).
- Runtime, 3 matchups (Lyra-Bruna, Taro-Ren, Ren-Kaia): root.localScale.x sign always points at the opponent. The
  only "faces away" sample was a cross-up with the fighters 0.11 apart, which is correct.
- Turn animation (FighterVisual.cs:333-343) squashes for 4 frames with a minimum width of 0.15. It never shows a
  back view.
- Evidence: production/qa/evidence/face-audit-facing.png

### 4. Heads cropped at the strip cell edge - NOT A CAUSE
- Scanned every frame of every clip (5 fighters): 65 frames touch the cell's top edge, none touch the left or right
  edge. They are in Sheet_KO (all), Sheet_Launch (Bruna, Taro), Bruna meteor / rocketstrike / Sheet_Ultimate 11-17.
- In every one, the part cut by the top edge is a leg, a weapon or VFX in a tumble or KO pose. No head is cut.
- Evidence: production/qa/evidence/face-audit-strip-top-edge.png

### 5. Other overlays - NOT A CAUSE
- At rest only Body and Shadow are enabled per fighter (runtime dump).
- Aura sorts at sortBase-1 (behind). The hit flash is 1-2 frames (ChibiFeel.cs:41-45; FighterVisual.Flash is a
  no-op in fight mode). The hero weapon is hidden in fight mode (FighterVisual.cs:690). Blade trails are brief swing arcs.

### 6. ROOT CAUSE of missing eyebrows / nose / mouth - SOURCE ART, NOT ENGINE
- The fight strips (Move_*, Sheet_*, Idle_Sheet) are cut from the moveset sheets
  (design/art/character-sheets/<name>-moveset.png, 1247-1536 px wide). There, each pose is about 60-70 px tall and
  the face about 8 px. tools/art/sheet_anims.py upscales them x4 (Lanczos + edge sharpen, line 516) into 256 px cells.
- So the faces never had eyebrows, nose or mouth at a resolvable size. At 1:1 source the eye is a 2-3 px dark blob.
- Many move frames have no face features at all, even in the source PNG. Examples: Ren nspec_lv1-3 / rebound /
  sspec, and most Taro moves (the head is a dark hair mass and a plain skin patch).
- No engine, shader or import setting can add features that are not in the pixels.
- Evidence: production/qa/evidence/face-audit-heads-ren.png, face-audit-heads-taro.png (head crops at 2x, mid frame per clip).
- Fighters by face readability in the strips (best to worst): Lyra, Kaia, Bruna, then Ren, then Taro (worst: small
  dark-haired head, plain face in most moves).

## Fixes applied
None in this audit. Every real cause left was either source art or a trade-off (see below).

## Not fixed / options for the user
1. Face detail (eyebrows / nose / mouth) needs new art. Options, all need art-director sign-off:
   a. Regenerate the moveset strips from larger pose art (head at least ~40 px in the 256 cell), keeping 256 px cells.
   b. A face-overlay pipeline: a hi-res face per fighter (from the costume sheet's portrait) composited on the head
      per frame. This needs a head-anchor track (position / rotation / visible flag) per frame in tools/art.
   c. Camera closer (CamMinSize 5.5) makes faces bigger but changes gameplay framing, so not recommended.
2. Bloom threshold 0.82 to 1.0: faces slightly crisper, but trail cores and stage-light glow are lost. Not applied.
   A per-object option (keep fighter bodies out of the bloom prepass) would need a custom URP renderer feature.
   That is an engine-programmer / technical-director decision.

## Decision (2026-11-29, user: "just do what you recommend")
Keep the current art (option 3). Faces show every feature the moveset drawings contain, made as stable as possible by
the fighter shader ChibiClash/SpriteSmooth. Full eyebrows / nose / mouth in every move need new art (paid AI or an
artist redraw of the move poses at a larger size): the user declined paid tools.
- Tried and rejected: Real-ESRGAN (painted eye dots over as skin, decision 2026-11-13); automatic face decals on the
  shipped frames (eyes landed on hair highlights, many faces missed; evidence/face-decal-trial-rejected.png).
- Do not regenerate the clips with tools/art/sheet_anims.py on this PC as is: with OpenCV 5.0 the output no longer
  matches the shipped clips (halos, different scale).
