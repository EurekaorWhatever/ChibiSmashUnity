# Web UI colours: same as in Unity

User report (2026-12-02): the game on the web link looked brighter than in Unity (menu background).

## Cause

The project is Linear. IMGUI writes its colours as sRGB values and needs the screen's automatic sRGB encoding switched
off while it draws. WebGL 2 has no such switch, so on the web every flat fill and every text colour was encoded a second
time. Pictures inside the UI and the fight itself were right. See-through layers also blended differently.

| Drawn | Unity / Windows | Web before | Web with the layer |
|---|---|---|---|
| Flat fill 14,23,41 | 14,23,41 | 66,85,112 | 14,23,41 |
| 50 % white over 120,60,30 | 188,158,143 | 203,192,189 | 188,158,143 |
| Text 245,242,236 | 245,242,236 | 245,242,236 | 245,242,236 (encoded first; the first version showed 232,226,213) |
| Picture 14,23,41 | 14,23,41 | 14,23,41 | 14,23,41 |

## Fix (web only)

`Scripts/UI/WebUiLayer.cs` and `Resources/Fx/ChibiUiLayer.shader`. `Gui.Begin` / `Gui.End` send the frame's UI to its own
layer of plain sRGB values, over a copy of the finished fight picture; the layer is then put on the screen once. Outside
the browser nothing runs.

- Coloured pictures in the UI must be drawn with `Gui.Tex` or `WebUiLayer.Picture` (a plain `GUI.DrawTexture` of a
  coloured picture would be too dark on the web). White shapes need nothing. Text must be drawn with `Gui.Text` / `Gui.Display`, or its colour passed through
  `WebUiLayer.TextColor` (the GPU decodes text colours).
- Every `Gui.Begin` needs its `Gui.End` (or `WebUiLayer.End`).
- The log line `[WebUi] colour layer on` shows that it is in use.

How it was checked: a small WebGL project with the same URP settings, headless Chrome, RGB read from the screenshot.
