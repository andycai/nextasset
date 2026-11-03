using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.BuildToolchain.Tests
{
    [TestFixture]
    public sealed class ReportTests
    {
        private static CollectorConfig NewConfig(params CollectGroup[] groups)
        {
            CollectorConfig config = ScriptableObject.CreateInstance<CollectorConfig>();
            for (int i = 0; i < groups.Length; i++)
            {
                config.AddGroup(groups[i]);
            }

            return config;
        }

        private static CollectGroup Group(string name, string collectPath, params string[] tags)
        {
            return new CollectGroup
            {
                Name = name,
                CollectPath = collectPath,
                PackStrategy = EBundlePackStrategy.PerAsset,
                Tags = tags,
            };
        }

        private static CollectorContext Context(ICollectorAssetSource source)
        {
            return new CollectorContext { Source = source };
        }

        private static string NewTempDir()
        {
            string directory = Path.Combine(Path.GetTempPath(), "NextAssetTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }

        // AC-8 / REQ-8：共享资源出现在冗余报告中并列出两个所属包。
        [Test]
        public void AC8_SharedDependency_IsListedWithBothBundles()
        {
            var source = new TestAssetSource()
                .Add("Assets/A/a.png", 1L, "Assets/Shared/common.mat")
                .Add("Assets/B/b.png", 1L, "Assets/Shared/common.mat")
                .Add("Assets/Shared/common.mat", 1L);

            CollectResult result = CollectorRunner.Run(
                NewConfig(Group("a", "Assets/A"), Group("b", "Assets/B")), Context(source));
            Assert.IsTrue(result.Success, result.ErrorMessage);

            RedundancyReport report = RedundancyReporter.Generate(result);
            Assert.IsFalse(report.IsEmpty);

            RedundancyEntry entry = null;
            for (int i = 0; i < report.Entries.Count; i++)
            {
                if (report.Entries[i].AssetPath == "Assets/Shared/common.mat")
                {
                    entry = report.Entries[i];
                }
            }

            Assert.IsNotNull(entry, "冗余报告应列出共享资源");
            Assert.AreEqual(2, entry.DependentBundleCount);
            CollectionAssert.AreEquivalent(new[] { "Assets_A_a.png", "Assets_B_b.png" }, entry.BundleNames);
        }

        // AC-8：无共享资源时报告为空但仍写出文件。
        [Test]
        public void AC8_NoSharedDependency_ReportIsEmptyButWritten()
        {
            var source = new TestAssetSource()
                .Add("Assets/A/a.png")
                .Add("Assets/A/b.png");

            CollectResult result = CollectorRunner.Run(NewConfig(Group("a", "Assets/A")), Context(source));
            Assert.IsTrue(result.Success, result.ErrorMessage);

            RedundancyReport report = RedundancyReporter.Generate(result);
            Assert.IsTrue(report.IsEmpty);

            string filePath = Path.Combine(NewTempDir(), "redundancy.txt");
            report.Write(filePath);
            Assert.IsTrue(File.Exists(filePath));
            StringAssert.Contains("Redundancy Report", File.ReadAllText(filePath));
        }

        // AC-9 / REQ-9：关键档资源占比超阈值时输出告警并标记报告。
        [Test]
        public void AC9_RatioAboveThreshold_WarnsAndMarksReport()
        {
            var source = new TestAssetSource()
                .Add("Assets/Critical/big.bin", 900L)
                .Add("Assets/Normal/small.bin", 100L);

            CollectorConfig config = NewConfig(
                Group("critical", "Assets/Critical", "critical"),
                Group("normal", "Assets/Normal", "normal"));
            config.CriticalTag = "critical";
            config.CriticalBudgetThreshold = 0.5;

            CollectResult result = CollectorRunner.Run(config, Context(source));
            Assert.IsTrue(result.Success, result.ErrorMessage);

            var warnings = new List<string>();
            var logger = new NextLogger("CriticalBudget", ELogLevel.Warning, (level, message) => warnings.Add(message));
            CriticalBudgetReport report = CriticalBudgetReporter.Analyze(result, config, source, logger);

            Assert.IsTrue(report.Exceeded);
            Assert.AreEqual(900L, report.CriticalBytes);
            Assert.AreEqual(1000L, report.TotalBytes);
            Assert.IsNotEmpty(warnings, "超过阈值必须输出告警级日志");

            string filePath = Path.Combine(NewTempDir(), "critical-budget.txt");
            report.Write(filePath);
            StringAssert.Contains("exceeded: true", File.ReadAllText(filePath));
        }

        // AC-9：占比未超阈值时不输出告警。
        [Test]
        public void AC9_RatioBelowThreshold_NoWarning()
        {
            var source = new TestAssetSource()
                .Add("Assets/Critical/small.bin", 100L)
                .Add("Assets/Normal/big.bin", 900L);

            CollectorConfig config = NewConfig(
                Group("critical", "Assets/Critical", "critical"),
                Group("normal", "Assets/Normal", "normal"));
            config.CriticalTag = "critical";
            config.CriticalBudgetThreshold = 0.5;

            CollectResult result = CollectorRunner.Run(config, Context(source));
            Assert.IsTrue(result.Success, result.ErrorMessage);

            var warnings = new List<string>();
            var logger = new NextLogger("CriticalBudget", ELogLevel.Warning, (level, message) => warnings.Add(message));
            CriticalBudgetReport report = CriticalBudgetReporter.Analyze(result, config, source, logger);

            Assert.IsFalse(report.Exceeded);
            Assert.AreEqual(100L, report.CriticalBytes);
            Assert.AreEqual(1000L, report.TotalBytes);
            Assert.IsEmpty(warnings);
        }
    }
}
