using UnityEngine;

namespace ChibiClash
{
    /// <summary>
    /// Web first launch (docs/web-onboarding.md). On WebGL a first-time visitor answers the age and language questions on
    /// HTML screens (Assets/WebGLTemplates/ChibiClash/TemplateData/onboarding.js) while the game downloads. The answer is
    /// the JSON {"v":1,"age":N,"lang":"th"}. It reaches the game in one of two ways:
    ///   - at startup, from localStorage "chibi.pendingOnboarding" (ChibiWeb_TakeOnboarding, Plugins/WebGL/ChibiOnboarding.jslib);
    ///   - later, through SendMessage("GameManager", "WebOnboardingDone", json) when the player finishes after the game started.
    /// It is applied only to a profile without an age: a save on this device always wins. Once age and language are both
    /// known (from the page or from the game's own windows), ChibiWeb_MarkOnboarded sets localStorage "chibi.onboarded" to
    /// "1" and calls window.ChibiOnboardingApplied(), so the page hides its screens and never shows them again.
    /// Everything that touches the browser is under UNITY_WEBGL &amp;&amp; !UNITY_EDITOR; elsewhere this file does nothing.
    /// </summary>
    public partial class GameManager
    {
        /// <summary>Version of the answer JSON this build reads (onboarding.js writes "v":1).</summary>
        public const int WebOnboardingVersion = 1;

        /// <summary>Longest answer accepted; the real one is about 35 characters.</summary>
        const int WebOnboardingMaxJson = 256;

        /// <summary>
        /// The UI languages the HTML screens may send: the 16 codes of Resources/Loc/languages.json (2026-11-25).
        /// WebOnboardingTests keeps this list equal to that file.
        /// </summary>
        public static readonly string[] WebOnboardingLanguages =
            { "en", "th", "zh", "ja", "ko", "es", "pt", "fr", "de", "ru", "it", "tr", "id", "vi", "ms", "tl" };

        [System.Serializable]
        class WebOnboardingAnswer
        {
            public int v;
            public int age;
            public string lang;
        }

        /// <summary>ChibiWeb_MarkOnboarded already ran in this session.</summary>
        bool webOnboardedMarked;

        /// <summary>
        /// Read the answer JSON of the HTML screens. True only for version 1, an age PlayerIdentity accepts (1 to
        /// PlayerIdentity.MaxAge) and one of the 16 language codes. Anything else (empty, not JSON, out of range, unknown
        /// language, another version) returns false with age 0 and lang "". Pure: reads no save and no Unity state.
        /// </summary>
        /// <example><code>
        /// if (GameManager.TryParse("{\"v\":1,\"age\":25,\"lang\":\"th\"}", out int age, out string lang))
        ///     Debug.Log(age + " " + lang);   // 25 th
        /// </code></example>
        public static bool TryParse(string json, out int age, out string lang)
        {
            age = 0;
            lang = "";
            if (string.IsNullOrEmpty(json) || json.Length > WebOnboardingMaxJson) return false;
            string s = json.Trim();
            if (s.Length < 2 || s[0] != '{' || s[s.Length - 1] != '}') return false;
            WebOnboardingAnswer a;
            try { a = JsonUtility.FromJson<WebOnboardingAnswer>(s); }
            catch (System.Exception) { return false; }   // not JSON, or not a JSON object
            if (a == null || a.v != WebOnboardingVersion) return false;
            if (PlayerIdentity.BandForAge(a.age) == AgeBand.Unknown) return false;
            if (string.IsNullOrEmpty(a.lang) || System.Array.IndexOf(WebOnboardingLanguages, a.lang) < 0) return false;
            age = a.age;
            lang = a.lang;
            return true;
        }

        /// <summary>
        /// SendMessage target of the web page: the player finished the HTML screens after the game had started.
        /// Applies the answer (profiles without an age only), then tells the page when age and language are both known.
        /// </summary>
        /// <example><code>
        /// // onboarding.js:
        /// unityInstance.SendMessage('GameManager', 'WebOnboardingDone', '{"v":1,"age":25,"lang":"th"}');
        /// </code></example>
        public void WebOnboardingDone(string json)
        {
            ApplyWebOnboarding(json);
            MarkWebOnboardedIfDone();
        }

        /// <summary>
        /// Startup hook (Awake, after the save loads and the UI language is set): take an answer the page stored before the
        /// game ran, then tell the page as soon as age and language are both known. WebGL player only.
        /// </summary>
        void TakeWebOnboarding()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            string json = null;
            try { json = ChibiWeb_TakeOnboarding(); }
            catch (System.Exception e) { Debug.LogWarning("ChibiClash: web onboarding bridge failed: " + e.Message); }
            if (!string.IsNullOrEmpty(json)) ApplyWebOnboarding(json);
            if (!MarkWebOnboardedIfDone()) StartCoroutine(MarkWebOnboardedWhenDone());
#endif
        }

        /// <summary>
        /// Save the page's answer into a profile that has no age yet: age, age group and language, then switch the UI
        /// language and close the age and language windows the way their own NEXT / CONFIRM would (the name window comes
        /// next). A profile that already has an age keeps everything. True when applied.
        /// </summary>
        bool ApplyWebOnboarding(string json)
        {
            if (Save == null || Save.age > 0) return false;
            if (!TryParse(json, out int age, out string lang))
            {
                Debug.LogWarning("ChibiClash: the web page's first-launch answer was not valid; asking in the game instead");
                return false;
            }
            Save.age = age;
            Save.ageBand = (int)PlayerIdentity.BandForAge(age);
            Save.language = lang;
            Save.Save();
            Loc.Use(lang);
            ageInput = "";
            nameError = "";
            padSubmit = false;
            langDialog = false;
            langQuery = "";
            langShownQuery = null;
            langPick = null;
            return true;
        }

        /// <summary>Age (with a known age group) and language are both saved: the page has nothing left to ask.</summary>
        bool WebOnboardingComplete =>
            Save != null && Save.age > 0 && !PlayerIdentity.NeedsAge(Save.ageBand) && !string.IsNullOrEmpty(Save.language);

        /// <summary>Tell the page once that age and language are known (WebGL player only). True once told.</summary>
        bool MarkWebOnboardedIfDone()
        {
            if (webOnboardedMarked || !WebOnboardingComplete) return webOnboardedMarked;
            webOnboardedMarked = true;
#if UNITY_WEBGL && !UNITY_EDITOR
            try { ChibiWeb_MarkOnboarded(); }
            catch (System.Exception e) { Debug.LogWarning("ChibiClash: web onboarding bridge failed: " + e.Message); }
#endif
            return true;
        }

        /// <summary>Players who answer in the game's own windows: mark them as soon as both answers are saved.</summary>
        System.Collections.IEnumerator MarkWebOnboardedWhenDone()
        {
            while (!MarkWebOnboardedIfDone()) yield return null;
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern string ChibiWeb_TakeOnboarding();
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern void ChibiWeb_MarkOnboarded();
#endif
    }
}
