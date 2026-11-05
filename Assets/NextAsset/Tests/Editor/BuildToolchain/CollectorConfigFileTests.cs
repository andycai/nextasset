using System.Collections.Generic;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>
    /// 收集配置的导出/导入/自检修复。配置只存在 ScriptableObject 里时，
    /// 跨工程复用与评审 diff 都做不了；这三条路径都要能在没有 Unity 序列化 UI 的情况下自证。
    /// <para>
    /// 注意 <see cref="CollectorConfig.EnsurePackages"/> 会自动建出一个名为 core 的空默认包，
    /// 所以测试里不能靠 AddPackage("core") 造包——那个调用会返回 null。造坏状态一律走
    /// JsonUtility.FromJsonOverwrite，那正是"旧资产/手改过的资产"到达 Repair 的真实形状。
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class CollectorConfigFileTests
    {
        private static CollectGroup Group(string name, string path, params string[] tags)
        {
            return new CollectGroup
            {
                Name = name,
                CollectPath = path,
                PackStrategy = EBundlePackStrategy.PerAsset,
                AddressRule = EAddressRule.PrefixRewrite,
                AddressPrefix = "pre/" + name,
                Tags = tags ?? new string[0],
                IgnorePatterns = new[] { "*.tmp" },
            };
        }

        /// <summary>取或建同名收集包：绕开「core 已被自动建出来」这件事。</summary>
        private static CollectorPackage Package(CollectorConfig config, string name)
        {
            CollectorPackage existing = config.FindPackage(name);
            return existing ?? config.AddPackage(name);
        }

        private static CollectorConfig NewConfig()
        {
            CollectorConfig config = ScriptableObject.CreateInstance<CollectorConfig>();
            config.CriticalTag = "essential";
            config.CriticalBudgetThreshold = 0.42;

            CollectorPackage core = Package(config, "core");
            core.Description = "主包";
            config.AddGroup(core, Group("art", "Assets/Art", "base", "critical"));

            CollectorPackage extra = Package(config, "extra");
            config.AddGroup(extra, Group("audio", "Assets/Audio", "sfx"));
            return config;
        }

        /// <summary>把一段 JSON 直接盖到配置的序列化字段上，模拟「旧资产/手改过的资产」。</summary>
        private static CollectorConfig Deserialized(string json)
        {
            CollectorConfig config = ScriptableObject.CreateInstance<CollectorConfig>();
            JsonUtility.FromJsonOverwrite(json, config);
            return config;
        }

        // 导出再导入必须保住每个字段：丢字段等于换了配置，构建结果会悄悄变。
        [Test]
        public void ExportThenImport_PreservesEveryField()
        {
            CollectorConfig original = NewConfig();
            string json = CollectorConfigFile.Export(original);

            CollectorConfig restored = CollectorConfigFile.Import(json, out string error);
            Assert.IsNotNull(restored, error);

            Assert.AreEqual("essential", restored.CriticalTag);
            Assert.AreEqual(0.42, restored.CriticalBudgetThreshold, 1e-9);
            Assert.AreEqual(2, restored.Packages.Count, "导入不应多出或丢掉收集包");

            CollectorPackage core = restored.FindPackage("core");
            Assert.IsNotNull(core, "core 包丢了");
            Assert.AreEqual("主包", core.Description);
            Assert.AreEqual(1, core.Groups.Count);

            CollectGroup art = core.Groups[0];
            Assert.AreEqual("art", art.Name);
            Assert.AreEqual("Assets/Art", art.CollectPath);
            Assert.AreEqual(EBundlePackStrategy.PerAsset, art.PackStrategy);
            Assert.AreEqual(EAddressRule.PrefixRewrite, art.AddressRule);
            Assert.AreEqual("pre/art", art.AddressPrefix);
            CollectionAssert.AreEqual(new[] { "*.tmp" }, art.IgnorePatterns);
            CollectionAssert.AreEqual(new[] { "base", "critical" }, art.Tags);

            Assert.IsNotNull(restored.FindPackage("extra"), "extra 包丢了");

            Object.DestroyImmediate(original);
            Object.DestroyImmediate(restored);
        }

        // 空文本、坏 JSON、版本不符都必须返回 null 并给出原因，不能造出半份配置。
        [Test]
        public void Import_RejectsInvalidInput()
        {
            Assert.IsNull(CollectorConfigFile.Import(string.Empty, out string emptyError));
            Assert.IsNotEmpty(emptyError);

            Assert.IsNull(CollectorConfigFile.Import("{ not json", out string brokenError));
            Assert.IsNotEmpty(brokenError);

            Assert.IsNull(CollectorConfigFile.Import("{\"FormatVersion\":99}", out string versionError));
            Assert.IsNotEmpty(versionError);
            StringAssert.Contains("99", versionError);
        }

        // 没有收集包的配置是无效的：导入时直接拒绝，而不是给出一个跑不了构建的资产。
        [Test]
        public void Import_RejectsConfigWithoutPackages()
        {
            Assert.IsNull(
                CollectorConfigFile.Import("{\"FormatVersion\":1,\"Packages\":[]}", out string error));
            Assert.IsNotEmpty(error);
        }

        // 导入同名包时不能丢包也不能重名：第二个 core 必须改成唯一名后仍然存在。
        [Test]
        public void Import_RenamesDuplicatePackageNamesInsteadOfDroppingThem()
        {
            const string json = "{\"FormatVersion\":1,\"Packages\":[" +
                "{\"Name\":\"core\",\"Groups\":[]}," +
                "{\"Name\":\"core\",\"Groups\":[]}]}";

            CollectorConfig imported = CollectorConfigFile.Import(json, out string error);
            Assert.IsNotNull(imported, error);

            Assert.AreEqual(2, imported.Packages.Count, "重名包被静默丢掉了");
            var names = new List<string>();
            for (int i = 0; i < imported.Packages.Count; i++)
            {
                names.Add(imported.Packages[i].Name);
            }

            CollectionAssert.AllItemsAreUnique(names, "导入后包名仍有重复");
            Object.DestroyImmediate(imported);
        }

        // 自检要发现重名包名与「同一包内」的重名组名并改成唯一名，且把「已修」标出来。
        // 注意组名只需包内唯一：两个包各自有一个 art 组是合法的，不该被当成冲突。
        [Test]
        public void Repair_RenamesDuplicatePackageAndGroupNames()
        {
            CollectorConfig config = Deserialized(
                "{\"m_Packages\":[" +
                "{\"Name\":\"core\",\"Groups\":[" +
                "{\"Name\":\"art\",\"CollectPath\":\"Assets/Art\"}," +
                "{\"Name\":\"art\",\"CollectPath\":\"Assets/Other\"}]}," +
                "{\"Name\":\"core\",\"Groups\":[{\"Name\":\"art\",\"CollectPath\":\"Assets/Legal\"}]}]}");

            List<CollectorConfigFile.Issue> issues = CollectorConfigFile.Repair(config);

            Assert.GreaterOrEqual(issues.Count, 2, "重名包与包内重名组都应被发现");
            var packageNames = new List<string>();
            for (int i = 0; i < config.Packages.Count; i++)
            {
                packageNames.Add(config.Packages[i].Name);
            }

            CollectionAssert.AllItemsAreUnique(packageNames, "包名仍有重复");

            // 包内组名必须唯一；跨包同名不构成冲突。
            for (int p = 0; p < config.Packages.Count; p++)
            {
                var groupNames = new List<string>();
                for (int g = 0; g < config.Packages[p].Groups.Count; g++)
                {
                    groupNames.Add(config.Packages[p].Groups[g].Name);
                }

                CollectionAssert.AllItemsAreUnique(
                    groupNames, "包 " + config.Packages[p].Name + " 内组名仍有重复");
            }

            bool anyFixed = false;
            for (int i = 0; i < issues.Count; i++)
            {
                anyFixed |= issues[i].Fixed;
            }

            Assert.IsTrue(anyFixed, "修复项没有标记为已修");
            Object.DestroyImmediate(config);
        }

        // 越界枚举值（旧资产里的 RawFile=3）必须被改成可用值，否则收集直接失败。
        [Test]
        public void Repair_ClampsOutOfRangeEnums()
        {
            CollectorConfig config = Deserialized(
                "{\"m_Packages\":[{\"Name\":\"core\",\"Groups\":[" +
                "{\"Name\":\"legacy\",\"CollectPath\":\"Assets/Legacy\",\"PackStrategy\":3,\"AddressRule\":99}]}]}");

            CollectorConfigFile.Repair(config);

            CollectGroup group = config.Packages[0].Groups[0];
            Assert.AreEqual(EBundlePackStrategy.WholeFolder, group.PackStrategy, "越界打包策略未修正");
            Assert.AreEqual(EAddressRule.PathWithoutExtension, group.AddressRule, "越界寻址规则未修正");
            Object.DestroyImmediate(config);
        }

        // 空收集路径是确定错误但不该被猜着改：报告出来让用户填。
        [Test]
        public void Repair_ReportsEmptyCollectPathWithoutGuessing()
        {
            CollectorConfig config = ScriptableObject.CreateInstance<CollectorConfig>();
            CollectGroup group = Group("empty", string.Empty);
            config.AddGroup(Package(config, "core"), group);

            List<CollectorConfigFile.Issue> issues = CollectorConfigFile.Repair(config);

            bool reported = false;
            for (int i = 0; i < issues.Count; i++)
            {
                if (!issues[i].Fixed && issues[i].Message.Contains("收集路径"))
                {
                    reported = true;
                }
            }

            Assert.IsTrue(reported, "空收集路径没有被报告");
            Assert.AreEqual(string.Empty, group.CollectPath, "不应擅自改写收集路径");
            Object.DestroyImmediate(config);
        }

        // null 输入不能抛异常：窗口在资产被删后仍可能触发自检。
        [Test]
        public void Repair_NullConfig_ReportsInsteadOfThrowing()
        {
            List<CollectorConfigFile.Issue> issues = CollectorConfigFile.Repair(null);
            Assert.AreEqual(1, issues.Count);
            Assert.IsFalse(issues[0].Fixed);
        }
    }
}
