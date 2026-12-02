using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace ChibiClash
{
    /// <summary>
    /// Same UI colours in the browser as in the Unity editor and on Windows (user report 2026-12-02: the web background
    /// was too bright). WEB ONLY: everywhere else every call does nothing.
    /// <para>
    /// Why: IMGUI writes colours as sRGB values and switches the screen's automatic sRGB encoding off while it draws.
    /// WebGL 2 has no such switch, so flat fills and text were encoded twice (navy 14,23,41 showed as 66,85,112) and
    /// see-through layers blended differently. Pictures and the fight itself were right.
    /// </para>
    /// Fix: <see cref="Begin"/> sends the frame's UI to its own layer that holds plain sRGB values, on top of a copy of
    /// the finished fight picture (<see cref="CopyScene"/>, a URP pass); <see cref="End"/> puts the layer on the screen,
    /// decoded once so the screen's encoding gives the right value back. Textures are decoded by the GPU when sampled,
    /// so pictures inside the UI go through <see cref="Picture"/>; text colours are decoded too, so they are encoded first
    /// (<see cref="TextColor"/>, <see cref="RichText"/>). Checked with a WebGL test build (exact RGB).
    /// Main thread only (OnGUI and rendering).
    /// <example><code>
    /// Gui.Begin();                                       // calls WebUiLayer.Begin
    /// if (!WebUiLayer.Picture(r, tex, uv, tint)) GUI.DrawTextureWithTexCoords(r, tex, uv);
    /// Gui.End();                                         // calls WebUiLayer.End
    /// </code></example>
    /// </summary>
    public static class WebUiLayer
    {
        /// <summary>Resources path of the layer shader (3 passes: scene in, layer out, picture).</summary>
        public const string ShaderPath = "Fx/ChibiUiLayer";
        const int ScenePass = 0, OutPass = 1, PicturePass = 2;

        static readonly int MainTexId = Shader.PropertyToID("_MainTex"), TintId = Shader.PropertyToID("_Tint");
        static Material mat;
        static RenderTexture layer, before;
        static RTHandle handle;
        static CopyScene pass;
        static int sceneFrame = -1;
        static bool drawing;
        static readonly Dictionary<Texture, Texture2D> rawCopies = new Dictionary<Texture, Texture2D>();

        /// <summary>The layer is in use (browser build, linear colour space, shader available).</summary>
        public static bool Active => mat != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init()
        {
            if (Application.platform != RuntimePlatform.WebGLPlayer || QualitySettings.activeColorSpace != ColorSpace.Linear) return;
            var sh = Resources.Load<Shader>(ShaderPath);
            if (sh == null || !sh.isSupported)
            {
                Debug.LogWarning("ChibiClash: web UI colour layer unavailable, the UI looks brighter than on Windows.");
                return;
            }
            mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            pass = new CopyScene();
            RenderPipelineManager.beginCameraRendering += OnCamera;
            Debug.Log("[WebUi] colour layer on");
        }

        static void Ensure()
        {
            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (layer != null && layer.width == w && layer.height == h && layer.IsCreated()) return;
            if (layer != null)
            {
                handle?.Release();
                layer.Release();
                Object.Destroy(layer);
            }
            layer = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = "ChibiUiLayer",
                filterMode = FilterMode.Point,
                hideFlags = HideFlags.HideAndDontSave
            };
            layer.Create();
            handle = RTHandles.Alloc(layer);
            sceneFrame = -1;
        }

        static void OnCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam.cameraType != CameraType.Game || cam.targetTexture != null) return;
            Ensure();
            cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
        }

        /// <summary>Start of OnGUI (repaint only): draw the UI into the layer.</summary>
        public static void Begin()
        {
            drawing = false;
            if (mat == null || Event.current.type != EventType.Repaint) return;
            Ensure();
            before = RenderTexture.active;
            RenderTexture.active = layer;
            if (sceneFrame != Time.frameCount) GL.Clear(false, true, Color.black);   // no camera this frame
            drawing = true;
        }

        /// <summary>End of OnGUI: the layer (fight picture + UI) goes on the screen.</summary>
        public static void End()
        {
            if (!drawing) return;
            drawing = false;
            RenderTexture.active = before;
            mat.SetTexture(MainTexId, layer);
            GL.PushMatrix();
            GL.LoadOrtho();
            mat.SetPass(OutPass);
            GL.Begin(GL.QUADS);
            GL.TexCoord2(0f, 0f); GL.Vertex3(0f, 0f, 0f);
            GL.TexCoord2(0f, 1f); GL.Vertex3(0f, 1f, 0f);
            GL.TexCoord2(1f, 1f); GL.Vertex3(1f, 1f, 0f);
            GL.TexCoord2(1f, 0f); GL.Vertex3(1f, 0f, 0f);
            GL.End();
            GL.PopMatrix();
        }

        /// <summary>
        /// Draw a coloured picture in the UI. False when the layer is not in use (draw it with GUI then). GUI groups do
        /// not clip it.
        /// </summary>
        public static bool Picture(Rect r, Texture t, Rect uv, Color tint)
        {
            if (!drawing) return false;
            mat.SetVector(TintId, tint);
            Graphics.DrawTexture(r, t, uv, 0, 0, 0, 0, Color.white, mat, PicturePass);
            return true;
        }

        /// <summary>
        /// Text colour for the layer. Unlike fills, IMGUI text has its colour decoded by the GPU (2026-12-02: text came out
        /// darker, 245,242,236 showed as 232,226,213), so it is encoded first. The same colour when the layer is not in use.
        /// </summary>
        public static Color TextColor(Color c) => mat == null ? c : EncodeText(c);

        /// <summary>sRGB encoding of the colour channels (alpha unchanged); the GPU's decoding undoes it.</summary>
        public static Color EncodeText(Color c) => new Color(Mathf.LinearToGammaSpace(c.r), Mathf.LinearToGammaSpace(c.g), Mathf.LinearToGammaSpace(c.b), c.a);

        static readonly Dictionary<string, string> richTexts = new Dictionary<string, string>();

        /// <summary>The same for the colours inside rich text (&lt;color=#RRGGBB&gt;). Cached; plain text is returned as it is.</summary>
        public static string RichText(string s)
        {
            if (mat == null || s.IndexOf("<color=#", System.StringComparison.Ordinal) < 0) return s;
            if (richTexts.TryGetValue(s, out var v)) return v;
            if (richTexts.Count > 512) richTexts.Clear();
            return richTexts[s] = EncodeRichText(s);
        }

        /// <summary>Encodes every &lt;color=#RRGGBB&gt; / &lt;color=#RRGGBBAA&gt; tag; anything else stays.</summary>
        public static string EncodeRichText(string s) =>
            System.Text.RegularExpressions.Regex.Replace(s, "<color=#([0-9A-Fa-f]{6})([0-9A-Fa-f]{2})?>", m =>
            {
                ColorUtility.TryParseHtmlString("#" + m.Groups[1].Value, out var c);
                return "<color=#" + ColorUtility.ToHtmlStringRGB(EncodeText(c)) + m.Groups[2].Value + ">";
            });

        /// <summary>
        /// Text-field skin for the layer: the same backgrounds as textures the GPU does not decode (a GUIStyle draws
        /// them itself, so <see cref="Picture"/> cannot). Does nothing when the layer is not in use.
        /// </summary>
        public static void FixSkin(GUIStyle st)
        {
            if (mat == null) return;
            Raw(st.normal); Raw(st.hover); Raw(st.active); Raw(st.focused);
            Raw(st.onNormal); Raw(st.onHover); Raw(st.onActive); Raw(st.onFocused);
        }

        static void Raw(GUIStyleState s)
        {
            s.textColor = EncodeText(s.textColor);
            var src = s.background;
            if (src == null) return;
            if (!rawCopies.TryGetValue(src, out var copy))
            {
                var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var old = RenderTexture.active;
                Graphics.Blit(src, rt);   // decoded, then encoded again: the same values
                RenderTexture.active = rt;
                copy = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, true)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = src.wrapMode,
                    filterMode = src.filterMode
                };
                copy.ReadPixels(new Rect(0f, 0f, src.width, src.height), 0, 0);
                copy.Apply();
                RenderTexture.active = old;
                RenderTexture.ReleaseTemporary(rt);
                rawCopies[src] = copy;
            }
            s.background = copy;
        }

        /// <summary>URP pass after post-processing: the finished fight picture, as sRGB values, into the layer.</summary>
        sealed class CopyScene : ScriptableRenderPass
        {
            public CopyScene()
            {
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var res = frame.Get<UniversalResourceData>();
                if (handle == null || res.isActiveTargetBackBuffer) return;
                var dst = graph.ImportTexture(handle);
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(res.activeColorTexture, dst, mat, ScenePass), "Chibi UI layer: scene");
                sceneFrame = Time.frameCount;
            }
        }
    }
}
