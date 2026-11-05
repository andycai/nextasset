using System.Collections.Generic;
using NextAsset.Editor.Collector;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>
    /// 规则扩展点：自定义打包/寻址规则能被发现、按名解析，并在改名/未知名时明确失败。
    /// 这类"按名解析外部实现"的机制最容易静默失效（名字打错就回落到内建规则），
    /// 所以每条回归都断言"失败要可见"。
    /// </summary>
    [TestFixture]
    public sealed class CollectorRuleCatalogTests
    {
        /// <summary>测试用的自定义打包规则：每个资源一包，包名前缀区分于内建策略。</summary>
        private sealed class PrefixPackRule : IBundlePackRule
        {
            public string Name => "test/prefix";

            public List<CollectedBundle> Pack(
                CollectGroup group,
                string collectRoot,
                IReadOnlyList<string> assetPaths,
                string[] tags)
            {
                var result = new List<CollectedBundle>();
                for (int i = 0; i < assetPaths.Count; i++)
                {
                    result.Add(new CollectedBundle(
                        "custom_" + i,
                        new[] { assetPaths[i] },
                        tags));
                }

                return result;
            }
        }

        /// <summary>测试用的自定义寻址规则：统一加前缀。</summary>
        private sealed class PrefixedAddressRule : IAddressRuleProvider
        {
            public string Name => "test/prefixed";

            public string GetAddress(CollectGroup group, string assetPath, CollectorContext context, out string error)
            {
                error = null;
                return "custom/" + System.IO.Path.GetFileNameWithoutExtension(assetPath);
            }
        }

        [SetUp]
        public void SetUp()
        {
            CollectorRuleCatalog.Reset();
        }

        // 测试程序集里的规则必须被发现：否则用户实现接口也不会出现在下拉里。
        [Test]
        public void Catalog_DiscoversRulesFromLoadedAssemblies()
        {
            CollectionAssert.Contains(CollectorRuleCatalog.PackRuleNames, "test/prefix");
            CollectionAssert.Contains(CollectorRuleCatalog.AddressRuleNames, "test/prefixed");
        }

        // 按名解析要拿到正确实现；未知名返回 null（调用方据此回落到内建或报错）。
        [Test]
        public void Catalog_ResolvesByNameAndReturnsNullForUnknown()
        {
            IBundlePackRule pack = CollectorRuleCatalog.CreatePackRule("test/prefix");
            Assert.IsNotNull(pack);
            Assert.AreEqual("test/prefix", pack.Name);

            IAddressRuleProvider address = CollectorRuleCatalog.CreateAddressRule("test/prefixed");
            Assert.IsNotNull(address);
            Assert.AreEqual("test/prefixed", address.Name);

            Assert.IsNull(CollectorRuleCatalog.CreatePackRule("does/not/exist"));
            Assert.IsNull(CollectorRuleCatalog.CreateAddressRule("does/not/exist"));
            Assert.IsNull(CollectorRuleCatalog.CreatePackRule(string.Empty), "空名必须返回 null 以回落到内建");
            Assert.IsNull(CollectorRuleCatalog.CreatePackRule(null));
        }

        // 组里填了自定义打包规则：收集必须走它，而不是静默用回内建枚举。
        [Test]
        public void Collection_UsesCustomPackRule()
        {
            var source = new TestAssetSource()
                .Add("Assets/Art/a.png")
                .Add("Assets/Art/b.png");
            CollectGroup group = new CollectGroup
            {
                Name = "art",
                CollectPath = "Assets/Art",
                BundlePackRule = "test/prefix",
                Tags = new[] { "base" },
            };

            CollectResult result = CollectorRunner.Run(
                NewConfig(group),
                new CollectorContext { Source = source });

            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.AreEqual(2, result.Bundles.Count);
            for (int i = 0; i < result.Bundles.Count; i++)
            {
                StringAssert.StartsWith("custom_", result.Bundles[i].BundleName, "没有走自定义打包规则");
            }
        }

        // 未知规则名必须失败并列出可用规则，不能悄悄回落到内建策略。
        [Test]
        public void Collection_UnknownPackRule_FailsWithAvailableNames()
        {
            var source = new TestAssetSource().Add("Assets/Art/a.png");
            CollectGroup group = new CollectGroup
            {
                Name = "art",
                CollectPath = "Assets/Art",
                BundlePackRule = "typo/rule",
            };

            CollectResult result = CollectorRunner.Run(
                NewConfig(group),
                new CollectorContext { Source = source });

            Assert.IsFalse(result.Success, "未知打包规则必须让收集失败");
            Assert.AreEqual(ECollectFailure.InvalidGroup, result.Failure);
            StringAssert.Contains("typo/rule", result.ErrorMessage);
            StringAssert.Contains("test/prefix", result.ErrorMessage);
        }

        // 自定义寻址规则只作用于收集根资源，并产出预期键。
        [Test]
        public void Collection_UsesCustomAddressRule()
        {
            var source = new TestAssetSource().Add("Assets/Art/a.png");
            CollectGroup group = new CollectGroup
            {
                Name = "art",
                CollectPath = "Assets/Art",
                AddressRuleName = "test/prefixed",
            };

            CollectResult result = CollectorRunner.Run(
                NewConfig(group),
                new CollectorContext { Source = source });

            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.AreEqual("custom/a", result.AddressByPath["Assets/Art/a.png"]);
        }

        // 未知寻址规则名同样必须失败。
        [Test]
        public void Collection_UnknownAddressRule_Fails()
        {
            var source = new TestAssetSource().Add("Assets/Art/a.png");
            CollectGroup group = new CollectGroup
            {
                Name = "art",
                CollectPath = "Assets/Art",
                AddressRuleName = "typo/address",
            };

            CollectResult result = CollectorRunner.Run(
                NewConfig(group),
                new CollectorContext { Source = source });

            Assert.IsFalse(result.Success);
            Assert.AreEqual(ECollectFailure.InvalidGroup, result.Failure);
            StringAssert.Contains("typo/address", result.ErrorMessage);
        }

        // 反向检查：不填规则名时行为必须与改动前完全一致（旧资产不受影响）。
        [Test]
        public void Collection_WithoutCustomRuleNames_KeepsBuiltInBehavior()
        {
            var source = new TestAssetSource()
                .Add("Assets/Art/a.png")
                .Add("Assets/Art/b.png");
            CollectGroup group = new CollectGroup
            {
                Name = "art",
                CollectPath = "Assets/Art",
                PackStrategy = EBundlePackStrategy.WholeFolder,
                AddressRule = EAddressRule.PathWithoutExtension,
            };

            CollectResult result = CollectorRunner.Run(
                NewConfig(group),
                new CollectorContext { Source = source });

            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.AreEqual(1, result.Bundles.Count, "WholeFolder 仍应只出一个包");
            Assert.AreEqual("art", result.Bundles[0].BundleName);
            Assert.AreEqual("assets/art/a", result.AddressByPath["Assets/Art/a.png"]);
        }

        private static CollectorConfig NewConfig(CollectGroup group)
        {
            CollectorConfig config = ScriptableObject.CreateInstance<CollectorConfig>();
            CollectorPackage package = config.FirstPackage;
            config.AddGroup(package, group);
            return config;
        }
    }
}
