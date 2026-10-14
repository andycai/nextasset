using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.BuildToolchain.Tests
{
    [TestFixture]
    public sealed class CollectorTests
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

        private static CollectGroup Group(
            string name,
            string collectPath,
            EBundlePackStrategy strategy = EBundlePackStrategy.WholeFolder,
            string[] tags = null)
        {
            return new CollectGroup
            {
                Name = name,
                CollectPath = collectPath,
                PackStrategy = strategy,
                Tags = tags ?? new[] { "base" },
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

        private static List<string> BundleNames(CollectResult result)
        {
            var names = new List<string>();
            for (int i = 0; i < result.Bundles.Count; i++)
            {
                names.Add(result.Bundles[i].BundleName);
            }

            return names;
        }

        private static CollectedBundle FindBundle(CollectResult result, string bundleName)
        {
            for (int i = 0; i < result.Bundles.Count; i++)
            {
                if (string.Equals(result.Bundles[i].BundleName, bundleName, StringComparison.Ordinal))
                {
                    return result.Bundles[i];
                }
            }

            return null;
        }

        // AC-1 / REQ-2 / REQ-3：整目录一包时该目录恰对应一个包且含全部资源。
        [Test]
        public void AC1_WholeFolder_ProducesSingleBundleWithAllAssets()
        {
            var source = new TestAssetSource()
                .Add("Assets/Textures/a.png")
                .Add("Assets/Textures/b.png")
                .Add("Assets/Textures/sub/c.png");

            CollectResult result = CollectorRunner.Run(
                NewConfig(Group("textures", "Assets/Textures")), Context(source));

            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.AreEqual(1, result.Bundles.Count);
            Assert.AreEqual("textures", result.Bundles[0].BundleName);
            CollectionAssert.AreEquivalent(
                new[] { "Assets/Textures/a.png", "Assets/Textures/b.png", "Assets/Textures/sub/c.png" },
                result.Bundles[0].AssetPaths);
        }

        // AC-2 / REQ-2：每资源一包时每个非忽略资源各自对应一个包。
        [Test]
        public void AC2_PerAsset_ProducesOneBundlePerAsset()
        {
            var source = new TestAssetSource()
                .Add("Assets/Textures/a.png")
                .Add("Assets/Textures/b.png");

            CollectResult result = CollectorRunner.Run(
                NewConfig(Group("textures", "Assets/Textures", EBundlePackStrategy.PerAsset)), Context(source));

            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.AreEqual(2, result.Bundles.Count);
            CollectionAssert.AreEquivalent(
                new[] { "Assets/Textures/a.png", "Assets/Textures/b.png" },
                BundleNames(result));
        }

        // AC-3 / REQ-2：按目录层级合并时包划分与收集根下的第一级目录一致。
        [Test]
        public void AC3_MergeByTopLevelFolder_MatchesDirectoryStructure()
        {
            var source = new TestAssetSource()
                .Add("Assets/Textures/A/x.png")
                .Add("Assets/Textures/A/y.png")
                .Add("Assets/Textures/B/z.png");

            CollectResult result = CollectorRunner.Run(
                NewConfig(Group("textures", "Assets/Textures", EBundlePackStrategy.MergeByTopLevelFolder)),
                Context(source));

            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.AreEqual(2, result.Bundles.Count);
            CollectionAssert.AreEquivalent(new[] { "A", "B" }, BundleNames(result));
            CollectionAssert.AreEquivalent(
                new[] { "Assets/Textures/A/x.png", "Assets/Textures/A/y.png" },
                FindBundle(result, "A").AssetPaths);
            CollectionAssert.AreEquivalent(
                new[] { "Assets/Textures/B/z.png" },
                FindBundle(result, "B").AssetPaths);
        }

        // AC-4 / REQ-4：收集范围外被依赖资源进入包结构，且可按寻址键解析到。
        [Test]
        public void AC4_OutOfScopeDependency_IsIncludedAndResolvable()
        {
            var source = new TestAssetSource()
                .Add("Assets/Textures/a.png", 10L, "Assets/Shared/common.mat")
                .Add("Assets/Textures/b.png")
                .Add("Assets/Shared/common.mat", 20L);

            CollectResult result = CollectorRunner.Run(
                NewConfig(Group("textures", "Assets/Textures")), Context(source));

            Assert.IsTrue(result.Success, result.ErrorMessage);
            CollectionAssert.Contains(result.Assets, "Assets/Shared/common.mat");
            CollectionAssert.Contains(result.OutOfScopeAssets, "Assets/Shared/common.mat");
            CollectionAssert.Contains(result.DependenciesByPath["Assets/Textures/a.png"], "Assets/Shared/common.mat");

            string outputDirectory = NewTempDir();
            BuildOutput build = new BuildPipelineRunner().Run(result, outputDirectory, new StubBundleWriter());
            Assert.IsTrue(build.Success, build.ErrorMessage);

            PackageManifest manifest = ManifestWriter.BuildManifest(result, build, "com.nextasset.test", "1.0.0");
            Assert.IsTrue(manifest.TryGetAsset(result.AddressByPath["Assets/Textures/a.png"], out AssetEntry assetEntry));
            Assert.IsTrue(manifest.TryGetAsset(result.AddressByPath["Assets/Shared/common.mat"], out AssetEntry dependencyEntry));
            Assert.AreEqual(assetEntry.BundleIndex, dependencyEntry.BundleIndex);
            CollectionAssert.Contains(
                manifest.Bundles[assetEntry.BundleIndex].AssetAddresses,
                result.AddressByPath["Assets/Shared/common.mat"]);
        }

        // AC-5 / REQ-5：互相依赖成环时构建判定失败并指出参与循环的资源。
        [Test]
        public void AC5_CyclicDependency_FailsWithParticipatingAssets()
        {
            var source = new TestAssetSource()
                .Add("Assets/Cycle/a.png", 1L, "Assets/Cycle/b.png")
                .Add("Assets/Cycle/b.png", 1L, "Assets/Cycle/a.png");

            CollectResult result = CollectorRunner.Run(
                NewConfig(Group("cycle", "Assets/Cycle")), Context(source));

            Assert.IsFalse(result.Success);
            Assert.AreEqual(ECollectFailure.CyclicDependency, result.Failure);
            CollectionAssert.Contains(result.CyclicAssets, "Assets/Cycle/a.png");
            CollectionAssert.Contains(result.CyclicAssets, "Assets/Cycle/b.png");
        }

        // AC-6 / REQ-6：两条资源映射到同一寻址键时判定失败并指出冲突键。
        [Test]
        public void AC6_AddressConflict_FailsWithConflictingAddress()
        {
            var source = new TestAssetSource()
                .Add("Assets/Textures/tex.png")
                .Add("Assets/Textures/tex.jpg");

            CollectResult result = CollectorRunner.Run(
                NewConfig(Group("textures", "Assets/Textures")), Context(source));

            Assert.IsFalse(result.Success);
            Assert.AreEqual(ECollectFailure.AddressConflict, result.Failure);
            CollectionAssert.Contains(result.ConflictingAddresses, "assets/textures/tex");
            StringAssert.Contains("assets/textures/tex", result.ErrorMessage);
        }

        // AC-7 / REQ-7：一次成功构建后包体、清单与版本记录文件同时存在且可被运行时读取。
        [Test]
        public void AC7_SuccessfulBuild_WritesBundleManifestAndVersionFiles()
        {
            var source = new TestAssetSource()
                .Add("Assets/Bundles/a.png")
                .Add("Assets/Bundles/b.png");

            CollectResult result = CollectorRunner.Run(
                NewConfig(Group("bundles", "Assets/Bundles", EBundlePackStrategy.PerAsset)), Context(source));
            Assert.IsTrue(result.Success, result.ErrorMessage);

            string outputDirectory = NewTempDir();
            BuildOutput build = new BuildPipelineRunner().Run(result, outputDirectory, new StubBundleWriter());
            Assert.IsTrue(build.Success, build.ErrorMessage);
            Assert.AreEqual(2, build.Bundles.Count);

            ManifestWriter.WriteRuntimeArtifacts(result, build, outputDirectory, "com.nextasset.test", "2.3.4");

            for (int i = 0; i < build.Bundles.Count; i++)
            {
                Assert.IsTrue(File.Exists(build.Bundles[i].FilePath), build.Bundles[i].FilePath);
                string hashPath = Path.Combine(
                    outputDirectory, ManifestWriter.SanitizeFileName(build.Bundles[i].BundleName) + ManifestWriter.HashExtension);
                Assert.IsTrue(File.Exists(hashPath), hashPath);
            }

            string manifestPath = Path.Combine(outputDirectory, ManifestWriter.ManifestFileName);
            Assert.IsTrue(File.Exists(manifestPath));
            byte[] manifestBytes = File.ReadAllBytes(manifestPath);
            Assert.IsTrue(
                ManifestDeserializer.TryRead(manifestBytes, ManifestReadOptions.Default, out PackageManifest manifest, out string error),
                error);
            Assert.AreEqual("com.nextasset.test", manifest.PackageName);
            Assert.AreEqual(2, manifest.Bundles.Length);

            Assert.AreEqual(
                EFileReadStatus.Found,
                PackageVersionFile.TryReadVersion(Path.Combine(outputDirectory, ManifestWriter.VersionFileName), out string version));
            Assert.AreEqual("2.3.4", version);
        }

        // 构建产物契约：一次成功构建同时写出包体、清单、版本记录、包哈希与两份报告。
        [Test]
        public void AC7_FullBuild_WritesAllSixArtifacts()
        {
            var source = new TestAssetSource()
                .Add("Assets/Full/a.png", 800L, "Assets/Full/shared.mat")
                .Add("Assets/Full/b.png", 100L, "Assets/Full/shared.mat")
                .Add("Assets/Full/shared.mat", 100L);

            var group = new CollectGroup
            {
                Name = "full",
                CollectPath = "Assets/Full",
                PackStrategy = EBundlePackStrategy.PerAsset,
                Tags = new[] { "critical" },
            };
            CollectorConfig config = NewConfig(group);
            config.CriticalTag = "critical";
            config.CriticalBudgetThreshold = 0.5;

            string outputDirectory = NewTempDir();
            BuildPipelineRunner.BuildRunResult run = new BuildPipelineRunner().RunFull(
                config, Context(source), outputDirectory, new StubBundleWriter());

            Assert.IsTrue(run.Success, run.ErrorMessage);
            Assert.AreEqual(3, run.Build.Bundles.Count);
            Assert.IsTrue(File.Exists(Path.Combine(outputDirectory, ManifestWriter.ManifestFileName)));
            Assert.IsTrue(File.Exists(Path.Combine(outputDirectory, ManifestWriter.VersionFileName)));
            Assert.IsTrue(File.Exists(run.RedundancyReportPath), run.RedundancyReportPath);
            Assert.IsTrue(File.Exists(run.CriticalBudgetReportPath), run.CriticalBudgetReportPath);

            for (int i = 0; i < run.Build.Bundles.Count; i++)
            {
                Assert.IsTrue(File.Exists(run.Build.Bundles[i].FilePath), run.Build.Bundles[i].FilePath);
                Assert.IsTrue(File.Exists(Path.Combine(
                    outputDirectory,
                    ManifestWriter.SanitizeFileName(run.Build.Bundles[i].BundleName) + ManifestWriter.HashExtension)));
            }

            StringAssert.Contains("Assets/Full/shared.mat", File.ReadAllText(run.RedundancyReportPath));
            Assert.IsTrue(
                ManifestDeserializer.TryRead(
                    File.ReadAllBytes(Path.Combine(outputDirectory, ManifestWriter.ManifestFileName)),
                    ManifestReadOptions.Default,
                    out PackageManifest manifest,
                    out string error),
                error);
            Assert.AreEqual(3, manifest.Assets.Length);
        }

        // T-05 DoD：构建失败时不写出任何运行期产物。
        [Test]
        public void BuildFailure_WritesNoRuntimeArtifacts()
        {
            var source = new TestAssetSource().Add("Assets/Bundles/a.png");
            CollectResult result = CollectorRunner.Run(
                NewConfig(Group("bundles", "Assets/Bundles")), Context(source));
            Assert.IsTrue(result.Success, result.ErrorMessage);

            string outputDirectory = NewTempDir();
            BuildOutput build = new BuildPipelineRunner().Run(
                result, outputDirectory, new StubBundleWriter { ThrowOnWrite = true });

            Assert.IsFalse(build.Success);
            Assert.IsNotEmpty(build.ErrorMessage);
            Assert.AreEqual(0, Directory.GetFiles(outputDirectory).Length);
            Assert.Throws<InvalidOperationException>(
                () => ManifestWriter.WriteRuntimeArtifacts(result, build, outputDirectory, "com.nextasset.test", "1.0.0"));
            Assert.IsFalse(File.Exists(Path.Combine(outputDirectory, ManifestWriter.ManifestFileName)));
        }

        // AC-14 / REQ-1：忽略规则命中的资源不出现在任何包与清单中。
        [Test]
        public void AC14_IgnoredAsset_ExcludedFromBundlesAndManifest()
        {
            var source = new TestAssetSource()
                .Add("Assets/Textures/keep.png")
                .Add("Assets/Textures/skip.tmp");

            CollectGroup group = Group("textures", "Assets/Textures");
            group.IgnorePatterns = new[] { "*.tmp" };

            CollectResult result = CollectorRunner.Run(NewConfig(group), Context(source));
            Assert.IsTrue(result.Success, result.ErrorMessage);
            CollectionAssert.DoesNotContain(result.Assets, "Assets/Textures/skip.tmp");
            Assert.IsFalse(result.AddressByPath.ContainsKey("Assets/Textures/skip.tmp"));
            CollectionAssert.DoesNotContain(result.Bundles[0].AssetPaths, "Assets/Textures/skip.tmp");

            string outputDirectory = NewTempDir();
            BuildOutput build = new BuildPipelineRunner().Run(result, outputDirectory, new StubBundleWriter());
            PackageManifest manifest = ManifestWriter.BuildManifest(result, build, "com.nextasset.test", "1.0.0");
            for (int i = 0; i < manifest.Assets.Length; i++)
            {
                StringAssert.DoesNotContain("skip", manifest.Assets[i].Address);
            }
        }

        // T-04 DoD：启用但未收集到任何资源的组判定失败。
        [Test]
        public void EmptyGroup_Fails()
        {
            var source = new TestAssetSource().Add("Assets/Other/a.png");
            CollectResult result = CollectorRunner.Run(
                NewConfig(Group("empty", "Assets/Textures")), Context(source));

            Assert.IsFalse(result.Success);
            Assert.AreEqual(ECollectFailure.EmptyGroup, result.Failure);
        }

        // REQ-1：前缀重写规则把收集根目录替换为组配置的映射前缀。
        [Test]
        public void PrefixRewrite_ReplacesCollectRoot()
        {
            var source = new TestAssetSource().Add("Assets/Textures/UI/button.png");
            CollectGroup group = Group("textures", "Assets/Textures");
            group.AddressRule = EAddressRule.PrefixRewrite;
            group.AddressPrefix = "ui";

            CollectResult result = CollectorRunner.Run(NewConfig(group), Context(source));
            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.AreEqual("ui/ui/button", result.AddressByPath["Assets/Textures/UI/button.png"]);
        }

        // REQ-1：显式映射文件命中时覆盖自动规则，缺失时判定失败。
        [Test]
        public void ExplicitMapping_UsesMappingFileAndFailsWhenMissing()
        {
            var source = new TestAssetSource().Add("Assets/Textures/UI/button.png");
            CollectGroup group = Group("textures", "Assets/Textures");
            group.AddressRule = EAddressRule.ExplicitMapping;
            group.MappingFilePath = "Assets/Textures/address-map.txt";

            var context = new CollectorContext
            {
                Source = source,
                MappingFileLoader = path => path == "Assets/Textures/address-map.txt"
                    ? new Dictionary<string, string> { { "Assets/Textures/UI/button.png", "ui/button" } }
                    : null,
            };

            CollectResult mapped = CollectorRunner.Run(NewConfig(group), context);
            Assert.IsTrue(mapped.Success, mapped.ErrorMessage);
            Assert.AreEqual("ui/button", mapped.AddressByPath["Assets/Textures/UI/button.png"]);

            CollectResult missing = CollectorRunner.Run(
                NewConfig(group), new CollectorContext { Source = source, MappingFileLoader = path => null });
            Assert.IsFalse(missing.Success);
            Assert.AreEqual(ECollectFailure.MissingMappingFile, missing.Failure);
        }
    }
}
