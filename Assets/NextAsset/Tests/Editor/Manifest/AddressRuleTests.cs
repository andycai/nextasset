using System.Collections.Generic;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Manifest.Tests
{
    [TestFixture]
    public class AddressRuleTests
    {
        // AC-5 / REQ-8：寻址键统一小写并去掉扩展名。
        [Test]
        public void AC5_Evaluate_LowercasesAndStripsExtension()
        {
            var rules = new AddressRules();
            Assert.AreEqual("assets/scenes/main", rules.Evaluate("Assets/Scenes/Main.unity"));
            Assert.AreEqual("assets/ui/button", rules.Evaluate("Assets\\UI\\Button.PREFAB"));
            Assert.AreEqual("assets/深层/目录/资源", rules.Evaluate("Assets/深层/目录/资源.png"));
            Assert.AreEqual("assets/scenes/main", rules.Evaluate("./Assets/Scenes/Main.unity"));
        }

        // AC-6 / REQ-9：文件夹前缀重写为对外命名空间；重写前的工程路径不命中。
        [Test]
        public void AC6_FolderPrefixRewrite_RewritesAndOriginalPathMisses()
        {
            var rules = new AddressRules();
            rules.AddFolderRule("Assets/Prefabs", "ui");
            string address = rules.Evaluate("Assets/Prefabs/Button.prefab");
            Assert.AreEqual("ui/button", address);

            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "pkg", "1.0.0",
                new[] { new AssetEntry(address, 0, "button", new int[0]) },
                new[] { new BundleEntry("core", "h", 1L, new[] { address }, new string[0]) });

            Assert.IsTrue(manifest.TryGetAsset("ui/button", out AssetEntry found));
            Assert.AreEqual(address, found.Address);
            Assert.IsFalse(manifest.TryGetAsset("assets/prefabs/button", out _), "重写前的工程路径不应命中");
        }

        // AC-7 / REQ-10：显式映射优先于自动规则，且结果同样小写。
        [Test]
        public void AC7_ExplicitMapping_OverridesAutomaticRules()
        {
            var rules = new AddressRules();
            rules.AddFolderRule("Assets/Prefabs", "ui");
            rules.AddExplicitMapping("Assets/Prefabs/Button.prefab", "Custom/Special");
            Assert.AreEqual("custom/special", rules.Evaluate("Assets/Prefabs/Button.prefab"));
            Assert.AreEqual("ui/other", rules.Evaluate("Assets/Prefabs/Other.prefab"));
            Assert.AreEqual("assets/free/asset", rules.Evaluate("Assets/Free/Asset.prefab"));
        }

        // AC-5 / REQ-11：两条不同资源映射到同一寻址键时判定冲突并定位来源。
        [Test]
        public void AC5_ConflictChecker_DetectsDuplicateKeys()
        {
            var rules = new AddressRules();
            var mappings = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("Assets/UI/Button.prefab", rules.Evaluate("Assets/UI/Button.prefab")),
                new KeyValuePair<string, string>("Assets/ui/button.png", rules.Evaluate("Assets/ui/button.png")),
                new KeyValuePair<string, string>("Assets/UI/Other.prefab", rules.Evaluate("Assets/UI/Other.prefab")),
            };

            List<AddressConflict> conflicts = AddressConflictChecker.FindConflicts(mappings);
            Assert.AreEqual(1, conflicts.Count);
            Assert.AreEqual("assets/ui/button", conflicts[0].Address);
            CollectionAssert.AreEquivalent(
                new[] { "Assets/UI/Button.prefab", "Assets/ui/button.png" },
                conflicts[0].SourcePaths);
        }

        // REQ-11：全部唯一时无冲突。
        [Test]
        public void AC5_ConflictChecker_NoDuplicates_ReturnsEmpty()
        {
            var rules = new AddressRules();
            var mappings = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("Assets/A.prefab", rules.Evaluate("Assets/A.prefab")),
                new KeyValuePair<string, string>("Assets/B.prefab", rules.Evaluate("Assets/B.prefab")),
            };
            Assert.IsEmpty(AddressConflictChecker.FindConflicts(mappings));
        }
    }
}
