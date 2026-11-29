using System.IO;
using System.Linq;
using NUnit.Framework;

namespace ChibiClash.Tests
{
    /// <summary>
    /// Web first launch (docs/web-onboarding.md): the answer JSON the HTML age + language screens hand to the game.
    /// GameManager.TryParse must accept only version 1, an age PlayerIdentity accepts and one of the 16 languages.
    /// </summary>
    public class WebOnboardingTests
    {
        static string Answer(int age, string lang) => "{\"v\":1,\"age\":" + age + ",\"lang\":\"" + lang + "\"}";

        [TestCase(25, "th")]
        [TestCase(1, "en")]
        [TestCase(PlayerIdentity.MaxAge, "tl")]
        [TestCase(PlayerIdentity.OnlineMinAge, "zh")]
        public void TryParse_ValidAnswer_ReturnsAgeAndLanguage(int age, string lang)
        {
            Assert.IsTrue(GameManager.TryParse(Answer(age, lang), out int a, out string l));
            Assert.AreEqual(age, a);
            Assert.AreEqual(lang, l);
        }

        [Test]
        public void TryParse_ValidAnswer_WithSpacesAndKeyOrder_IsAccepted()
        {
            Assert.IsTrue(GameManager.TryParse("  { \"lang\" : \"ja\", \"age\" : 30, \"v\" : 1 }  ", out int a, out string l));
            Assert.AreEqual(30, a);
            Assert.AreEqual("ja", l);
        }

        [Test]
        public void TryParse_EverySupportedLanguage_IsAccepted()
        {
            foreach (var code in GameManager.WebOnboardingLanguages)
                Assert.IsTrue(GameManager.TryParse(Answer(20, code), out _, out string l) && l == code, code);
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(PlayerIdentity.MaxAge + 1)]
        [TestCase(999)]
        public void TryParse_AgeOutOfRange_IsRejected(int age)
        {
            Assert.IsFalse(GameManager.TryParse(Answer(age, "en"), out int a, out string l));
            Assert.AreEqual(0, a);
            Assert.AreEqual("", l);
        }

        [TestCase("xx")]
        [TestCase("TH")]
        [TestCase("ar")]
        [TestCase("th-TH")]
        [TestCase("")]
        public void TryParse_UnsupportedLanguage_IsRejected(string lang)
        {
            Assert.IsFalse(GameManager.TryParse(Answer(25, lang), out int a, out string l));
            Assert.AreEqual(0, a);
            Assert.AreEqual("", l);
        }

        [TestCase("not json")]
        [TestCase("{garbage}")]
        [TestCase("[1,2,3]")]
        [TestCase("{\"v\":1}")]
        [TestCase("{\"v\":1,\"age\":25}")]
        [TestCase("{\"age\":25,\"lang\":\"th\"}")]
        [TestCase("{\"v\":2,\"age\":25,\"lang\":\"th\"}")]
        [TestCase("{\"v\":1,\"age\":25,\"lang\":\"th\"")]
        public void TryParse_Garbage_IsRejected(string json)
        {
            Assert.IsFalse(GameManager.TryParse(json, out int a, out string l));
            Assert.AreEqual(0, a);
            Assert.AreEqual("", l);
        }

        [Test]
        public void TryParse_TooLong_IsRejected()
        {
            string padded = "{\"v\":1,\"age\":25,\"lang\":\"th\"" + new string(' ', 400) + "}";
            Assert.IsFalse(GameManager.TryParse(padded, out _, out _));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void TryParse_Empty_IsRejected(string json)
        {
            Assert.IsFalse(GameManager.TryParse(json, out int a, out string l));
            Assert.AreEqual(0, a);
            Assert.AreEqual("", l);
        }

        [Test]
        public void SupportedLanguages_MatchLanguagesJson()
        {
            string path = Path.Combine("Assets", "ChibiClash", "Resources", "Loc", "languages.json");
            var codes = Loc.ParseLanguages(File.ReadAllText(path)).Select(l => l.code).OrderBy(c => c).ToArray();
            CollectionAssert.AreEqual(codes, GameManager.WebOnboardingLanguages.OrderBy(c => c).ToArray(),
                                      "GameManager.WebOnboardingLanguages must list exactly the codes of languages.json");
        }

        [Test]
        public void StringsKeys_AllExistInEnglish()
        {
            var en = Loc.Parse(File.ReadAllText(Path.Combine(EditorTools.WebOnboardingBuild.LocDir, "en.json")));
            foreach (var k in EditorTools.WebOnboardingBuild.Keys) Assert.IsTrue(en.ContainsKey(k), k + " is missing from en.json");
        }

        [Test]
        public void StringsFile_HasEveryLanguageAndTable()
        {
            string js = EditorTools.WebOnboardingBuild.BuildStringsJs(EditorTools.WebOnboardingBuild.LocDir);
            StringAssert.StartsWith("window.ChibiOnboardingStrings={\"languages\":[", js);
            foreach (var code in GameManager.WebOnboardingLanguages)
            {
                StringAssert.Contains("{\"code\":\"" + code + "\"", js, code + " missing from the language list");
                StringAssert.Contains("\"" + code + "\":{\"", js, code + " table missing");
            }
            StringAssert.DoesNotContain("</", js);
        }

        [Test]
        public void Json_EscapesQuotesAndScriptEnd()
        {
            Assert.AreEqual("\"a\\\"b\\u003c/c\\n\"", EditorTools.WebOnboardingBuild.Json("a\"b</c\n"));
        }

        [Test]
        public void MinifyJs_DropsCommentsAndSpaces_KeepsStrings()
        {
            string src = "/* head\n   more */\n// line\nvar a = 1;   // tail\nif (a) { s = 'x  y // z'; }\n";
            Assert.AreEqual("var a=1;\nif(a){s='x  y // z';}\n", EditorTools.WebOnboardingBuild.MinifyJs(src));
        }

        [Test]
        public void MinifyCss_DropsCommentsAndSpaces_KeepsValues()
        {
            string src = "/* c */\n.a > b { margin: 0 4px; width: calc(5% - 2px) }\n";
            Assert.AreEqual(".a>b{margin:0 4px;width:calc(5% - 2px)}\n", EditorTools.WebOnboardingBuild.MinifyCss(src));
        }
    }
}
