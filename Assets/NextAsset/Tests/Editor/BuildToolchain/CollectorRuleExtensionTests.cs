using System.Collections.Generic;
using NextAsset.Editor.Collector;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>
    /// 组启用规则与资源过滤规则：名字打错必须明确失败，空名必须保持旧行为。
    /// 这两条扩展点最容易「静默回落到全收集」，所以每条断言都盯着失败可见性。
    /// </summary>
    [TestFixture]
    public sealed class CollectorRuleExtensionTests
    {
        /// <summary>只在名字里带 "on" 时启用。</summary>
        private sealed class NamedActiveRule : IGroupActiveRule
        {
            public string Name => "test/named-active";

            public bool IsActive(CollectGroup group, CollectorContext context)
            {
                return group.Name.Contains("on");
            }
        }

        private sealed class PrefabOnlyFilter : IAssetFilterRule
        {
            public string Name => "test/prefab-only";

            public bool Keep(CollectGroup group, string assetPath, CollectorContext context)
            {
                return assetPath.EndsWith(".prefab", System.StringComparison.Ordinal);
            }
        }

        [SetUp]
        public void SetUp()
        {
            CollectorRuleCatalog.Reset();
        }

        [Test]
        public void 目录发现两条新规则()
        {
            CollectionAssert.Contains(CollectorRuleCatalog.ActiveRuleNames, "test/named-active");
            CollectionAssert.Contains(CollectorRuleCatalog.AssetFilterRuleNames, "test/prefab-only");
            Assert.IsNotNull(CollectorRuleCatalog.CreateActiveRule("test/named-active"));
            Assert.IsNotNull(CollectorRuleCatalog.CreateAssetFilterRule("test/prefab-only"));
        }

        [Test]
        public void 组启用规则返回假时跳过该组且不报错()
        {
            var source = new TestAssetSource()
                .Add("Assets/A/a.png")
                .Add("Assets/B/b.png");
            CollectGroup off = Group("off", "Assets/A");
            off.ActiveRuleName = "test/named-active";
            CollectGroup on = Group("on", "Assets/B");
            on.ActiveRuleName = "test/named-active";

            CollectResult result = CollectorRunner.Run(
                NewConfig(off, on), new CollectorContext { Source = source });

            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.AreEqual(1, result.Bundles.Count);
            Assert.AreEqual("on", result.Bundles[0].BundleName);
        }

        [Test]
        public void 未知的组启用规则直接失败()
        {
            CollectGroup group = Group("core", "Assets/A");
            group.ActiveRuleName = "test/no-such-rule";

            CollectResult result = CollectorRunner.Run(
                NewConfig(group),
                new CollectorContext { Source = new TestAssetSource().Add("Assets/A/a.png") });

            Assert.IsFalse(result.Success);
            StringAssert.Contains("未知的组启用规则", result.ErrorMessage);
            StringAssert.Contains("test/no-such-rule", result.ErrorMessage);
        }

        [Test]
        public void 资源过滤规则只保留通过的类型()
        {
            CollectGroup group = Group("core", "Assets/A");
            group.AssetFilterRuleName = "test/prefab-only";
            var source = new TestAssetSource()
                .Add("Assets/A/a.prefab")
                .Add("Assets/A/b.png");

            CollectResult result = CollectorRunner.Run(
                NewConfig(group), new CollectorContext { Source = source });

            Assert.IsTrue(result.Success, result.ErrorMessage);
            CollectionAssert.AreEqual(new[] { "Assets/A/a.prefab" }, result.Bundles[0].AssetPaths);
        }

        [Test]
        public void 未知的资源过滤规则直接失败()
        {
            CollectGroup group = Group("core", "Assets/A");
            group.AssetFilterRuleName = "test/no-such-filter";

            CollectResult result = CollectorRunner.Run(
                NewConfig(group),
                new CollectorContext { Source = new TestAssetSource().Add("Assets/A/a.png") });

            Assert.IsFalse(result.Success);
            StringAssert.Contains("未知的资源过滤规则", result.ErrorMessage);
        }

        [Test]
        public void 过滤后为空组仍然按空组失败()
        {
            CollectGroup group = Group("core", "Assets/A");
            group.AssetFilterRuleName = "test/prefab-only";

            CollectResult result = CollectorRunner.Run(
                NewConfig(group),
                new CollectorContext { Source = new TestAssetSource().Add("Assets/A/a.png") });

            Assert.IsFalse(result.Success);
            Assert.AreEqual(ECollectFailure.EmptyGroup, result.Failure);
        }

        private static CollectorConfig NewConfig(params CollectGroup[] groups)
        {
            CollectorConfig config = ScriptableObject.CreateInstance<CollectorConfig>();
            for (int i = 0; i < groups.Length; i++)
            {
                config.AddGroup(groups[i]);
            }

            return config;
        }

        private static CollectGroup Group(string name, string collectPath)
        {
            return new CollectGroup
            {
                Name = name,
                CollectPath = collectPath,
                Tags = new[] { "base" },
            };
        }
    }
}
