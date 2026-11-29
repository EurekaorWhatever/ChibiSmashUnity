using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ChibiClash.EditorTools;
using NUnit.Framework;
using UnityEngine;

namespace ChibiClash.Tests
{
    /// <summary>Content packs: key to pack mapping, the editor loader, the not-loaded fallbacks and the web flow rules.</summary>
    public class ContentPacksTests
    {
        [SetUp]
        public void SetUp() { ContentPacks.SimulateRemote = false; ContentPacks.ResetForTests(); SpriteAnimLibrary.Release("Kaia"); }

        [TearDown]
        public void TearDown() { ContentPacks.SimulateRemote = false; ContentPacks.ResetForTests(); SpriteAnimLibrary.Release("Kaia"); }

        [TestCase("Animations/Kaia/Cast", "anim_kaia")]
        [TestCase("Animations/Taro/clips", "anim_taro")]
        [TestCase("Stages/Mountain/Full", "stage_mountain")]
        [TestCase("Stages/BirdLair/Haz_BirdSwipe", "stage_birdlair")]
        [TestCase("Models/movenet_lightning", "pose")]
        [TestCase("Audio/Sfx/kaia_swish_01", "sfx")]
        [TestCase("Audio/Sfx", "sfx")]
        [TestCase("Fonts/Hans/NotoSansSC-Regular", "fonts_hans")]
        [TestCase("Fonts/Jpan/NotoSansJP-Regular", "fonts_jpan")]
        [TestCase("Fonts/Kore/NotoSansKR-Regular", "fonts_kore")]
        [TestCase("Fonts/Thai/NotoSansThai-Regular", "fonts_thai")]
        public void PackOf_MapsKeysToPacks(string key, string pack) => Assert.AreEqual(pack, ContentPacks.PackOf(key));

        [TestCase("Stages/Fx/AtmosAtlas")]
        [TestCase("Audio/Ui/core_ui_back_01")]
        [TestCase("Audio/sfx_meta")]
        [TestCase("Characters/Kaia")]
        [TestCase("Weapons/Hero_Kaia")]
        [TestCase("Loc/en")]
        [TestCase("Fonts/Latn/NotoSans-Regular")]
        [TestCase("Fonts/HansNames/NotoSansSCNames-Regular")]
        [TestCase("Fonts/JpanNames/NotoSansJPNames-Regular")]
        [TestCase("Fonts/KoreNames/NotoSansKRNames-Regular")]
        [TestCase("StageThumbs/Mountain")]
        public void PackOf_BaseBuildAssetsStayInResources(string key) => Assert.IsNull(ContentPacks.PackOf(key));

        [Test]
        public void EveryContentFile_MapsToExactlyOnePack_AndKeysAreUnique()
        {
            Assert.IsEmpty(ContentPacks.EditorDuplicateKeys(), "two files share one key");
            var all = new HashSet<string>(ContentPacks.AllPacks());
            var used = new HashSet<string>();
            foreach (var key in ContentPacks.EditorKeys())
            {
                string pack = ContentPacks.PackOf(key);
                Assert.IsNotNull(pack, "content file has no pack: " + key);
                Assert.IsTrue(all.Contains(pack), key + " maps to unknown pack " + pack);
                used.Add(pack);
            }
            foreach (var p in all) Assert.IsTrue(used.Contains(p), "pack " + p + " has no assets");
        }

        [Test]
        public void ContentBuild_CollectsEveryFile_IntoItsPack()
        {
            var unmapped = new List<string>();
            var builds = ContentBuild.Collect(unmapped);
            Assert.IsEmpty(unmapped);
            Assert.AreEqual(ContentPacks.AllPacks().Length, builds.Count);
            Assert.AreEqual(ContentPacks.EditorKeys().Count(), builds.Sum(b => b.assetNames.Length));
            foreach (var b in builds)
                for (int i = 0; i < b.assetNames.Length; i++)
                    Assert.AreEqual(b.assetBundleName, ContentPacks.PackOf(b.addressableNames[i]), b.addressableNames[i]);
        }

        [Test]
        public void PlatformFolders_AgreeBetweenBuildAndRuntime()
        {
            Assert.AreEqual(ContentBuild.FolderFor(UnityEditor.BuildTarget.WebGL), ContentPacks.PlatformFolder(RuntimePlatform.WebGLPlayer));
            Assert.AreEqual(ContentBuild.FolderFor(UnityEditor.BuildTarget.StandaloneWindows64), ContentPacks.PlatformFolder(RuntimePlatform.WindowsPlayer));
        }

        [Test]
        public void EditorLoader_FindsTheAssetsTheCodeUses()
        {
            foreach (var id in ContentPacks.FighterIds)
            {
                Assert.IsNotNull(ContentPacks.Load<TextAsset>("Animations/" + id + "/clips"), id + " clips.txt");
                var tex = ContentPacks.Load<Texture2D>("Animations/" + id + "/Idle_Sheet");
                Assert.IsNotNull(tex, id + " Idle_Sheet");
                Resources.UnloadAsset(tex);
            }
            foreach (var id in ContentPacks.StageIds)
            {
                var plat = ContentPacks.Load<Sprite>("Stages/" + id + "/Plat_MAIN");
                var full = ContentPacks.Load<Texture2D>("Stages/" + id + "/Full");
                Assert.IsTrue(plat != null || ContentPacks.Load<Sprite>("Stages/" + id + "/Backdrop") != null, id + " layers");
                Assert.IsNotNull(full, id + " Full");
                if (full != null) Resources.UnloadAsset(full);
            }
            Assert.IsNotNull(ContentPacks.Load<Object>("Models/movenet_lightning"));
            Assert.Greater(ContentPacks.LoadAll<AudioClip>("Audio/Sfx").Length, 250);
            Assert.Greater(ContentPacks.LoadAll<TextAsset>("Animations/Kaia").Length, 0);
            Assert.IsNotNull(ContentPacks.Load<Texture2D>("Stages/Fx/AtmosAtlas"), "Resources fall-through");
        }

        [Test]
        public void Ensure_InEditorWithoutSimulation_CompletesAtOnce()
        {
            var op = ContentPacks.Ensure(ContentPacks.OnlinePacks());
            Assert.IsTrue(op.IsDone);
            Assert.IsFalse(op.Failed);
            Assert.AreEqual(1f, op.Progress);
        }

        [Test]
        public void NotLoadedPack_ReturnsNull_NeverBlocks_AndTheClipLoadsAfterItArrives()
        {
            ContentPacks.SimulateRemote = true;
            ContentPacks.ResetForTests();
            Assert.AreEqual(PackState.NotLoaded, ContentPacks.StateOf("anim_kaia"));
            Assert.IsNull(ContentPacks.Load<Texture2D>("Animations/Kaia/Idle_Sheet"), "must not load from an absent pack");
            Assert.IsEmpty(ContentPacks.LoadAll<Texture2D>("Animations/Kaia"));
            // callers: no crash, nothing remembered as missing
            Assert.IsNull(SpriteAnimLibrary.Get("Kaia", "Idle_Sheet"));
            Assert.IsFalse(SpriteAnimLibrary.IsLoaded("Kaia"), "a missing pack must not leave an empty cache entry");
            Assert.AreEqual(0, SpriteAnimLibrary.Preload("Kaia"));
            Assert.IsTrue(SpriteAnimLibrary.PreloadStep("Kaia", 0.01f), "a loader must never wait on an absent pack");

            var op = ContentPacks.Ensure("anim_kaia");
            Assert.IsFalse(op.IsDone);
            ContentPacks.Tick(0.1f);
            Assert.Greater(op.Progress, 0f);
            Assert.Less(op.Progress, 1f);
            ContentPacks.Tick(ContentPacks.SimulatedSecondsPerPack + 1f);
            Assert.IsTrue(op.IsDone);
            Assert.IsFalse(op.Failed);
            Assert.IsNotNull(SpriteAnimLibrary.Get("Kaia", "Idle_Sheet"), "the clip must load once its pack arrived");
        }

        [Test]
        public void StageThumbnails_ComeFromResources_EvenWithoutThePack()
        {
            ContentPacks.SimulateRemote = true;
            ContentPacks.ResetForTests();
            for (int stage = 3; stage <= 7; stage++)
            {
                var t = StageBuilder.Thumbnail(stage);
                Assert.IsNotNull(t, "thumbnail of stage " + stage);
                Assert.LessOrEqual(t.width, 512);
            }
        }

        [Test]
        public void OnlinePacks_AreEveryFighterEveryStageAndTheSounds()
        {
            var p = ContentPacks.OnlinePacks();
            Assert.AreEqual(ContentPacks.FighterIds.Length + ContentPacks.StageIds.Length + 1, p.Length);
            CollectionAssert.IsSubsetOf(ContentPacks.AllFighterPacks(), p);
            CollectionAssert.IsSubsetOf(ContentPacks.AllStagePacks(), p);
            CollectionAssert.Contains(p, ContentPacks.SfxPack);
            CollectionAssert.DoesNotContain(p, ContentPacks.PosePack);
        }

        [Test]
        public void NamesFontsAndLatin_StayInResources_FullScriptFontsAreInPacks()
        {
            foreach (var key in new[] { "Latn", "HansNames", "JpanNames", "KoreNames" })
                Assert.IsNotNull(Resources.Load<Font>(FontBank.Paths[key]), key + " must load instantly from Resources");
            foreach (var key in new[] { "Hans", "Jpan", "Kore", "Thai" })
            {
                Assert.IsNull(Resources.Load<Font>(FontBank.Paths[key]), key + " must not be in Resources any more");
                Assert.IsNotNull(ContentPacks.Load<Font>(FontBank.Paths[key]), key + " must be in its content pack");
                Assert.IsNotNull(ContentPacks.PackOf(FontBank.Paths[key]), key);
            }
        }

        [Test]
        public void FontPacks_AreInAllPacks_ButNotInOnlineOrMatchPacks()
        {
            var fonts = ContentPacks.AllFontPacks();
            CollectionAssert.AreEquivalent(new[] { "fonts_hans", "fonts_jpan", "fonts_kore", "fonts_thai" }, fonts);
            CollectionAssert.IsSubsetOf(fonts, ContentPacks.AllPacks());
            CollectionAssert.IsNotSubsetOf(fonts, ContentPacks.OnlinePacks());
            foreach (var f in fonts) CollectionAssert.DoesNotContain(ContentPacks.MatchPacks("Kaia", "Ren", 3), f);
        }

        [Test]
        public void MatchPacks_AreDeduplicated_AndSkipProceduralStages()
        {
            var p = ContentPacks.MatchPacks("Kaia", "Kaia", 0);
            CollectionAssert.AreEqual(new[] { "anim_kaia", "sfx" }, p);
            p = ContentPacks.MatchPacks("Kaia", "Ren", 4, new[] { "Taro" });
            CollectionAssert.AreEquivalent(new[] { "anim_kaia", "anim_ren", "anim_taro", "stage_plain", "sfx" }, p);
        }

        [Test]
        public void ContentIndex_RoundTrips_AndSkipsBadLines()
        {
            var ix = new ContentIndex();
            ix.Set(new ContentPackEntry { name = "anim_kaia", hash = "0123456789abcdef0123456789abcdef", crc = 4000000000u, bytes = 123456 });
            var back = ContentIndex.Parse(ix.Format() + "\nnonsense\npack broken x y z\n");
            Assert.AreEqual(1, back.Count);
            Assert.IsTrue(back.TryGet("ANIM_KAIA", out var e));
            Assert.AreEqual(4000000000u, e.crc);
            Assert.AreEqual(123456L, e.bytes);
            Assert.AreEqual(0, ContentIndex.Parse(null).Count);
        }

        [Test]
        public void SourceRules_NoMenuTimeSyncPackLoad_AndNoResourcesLoadOfPackedPaths()
        {
            string scripts = Path.Combine(Application.dataPath, "ChibiClash/Scripts");
            var packed = new Regex(@"Resources\.Load(All|Async)?<[^>]+>\(\s*(""|Root)?\s*(Animations|Stages/[A-Za-z]|Models|Audio/Sfx)");
            foreach (var f in Directory.GetFiles(scripts, "*.cs", SearchOption.AllDirectories))
            {
                string src = File.ReadAllText(f);
                string name = Path.GetFileName(f);
                Assert.IsFalse(packed.IsMatch(src), name + " loads a packed path with Resources.Load: use ContentPacks.Load");
                if (name != "ContentPacks.cs")
                    Assert.IsFalse(src.Contains("AssetBundle.LoadFromFile("), name + " loads a bundle synchronously");
            }
            string packs = File.ReadAllText(Path.Combine(scripts, "Core/ContentPacks.cs"));
            Assert.IsFalse(Regex.IsMatch(packs, @"AssetBundle\.LoadFromFile\("), "ContentPacks must use LoadFromFileAsync only");
            Assert.IsFalse(packs.Contains("LoadFromMemory("), "no synchronous bundle load on the web");
        }
    }
}
