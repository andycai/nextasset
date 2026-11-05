using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Editor.Simulate;
using NextAsset.EditorBridge;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.BuildToolchain.Tests
{
    [TestFixture]
    public sealed class SimulateManifestTests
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

        private static CollectResult CollectSharedSample(ICollectorAssetSource source)
        {
            var group = new CollectGroup
            {
                Name = "sim",
                CollectPath = "Assets/A",
                PackStrategy = EBundlePackStrategy.WholeFolder,
                Tags = new[] { "base" },
            };
            CollectResult result = CollectorRunner.Run(NewConfig(group), new CollectorContext { Source = source });
            Assert.IsTrue(result.Success, result.ErrorMessage);
            return result;
        }

        private static string NewTempDir()
        {
            string directory = Path.Combine(BuildPaths.ProjectRoot, "Bundles", "NextAssetTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }

        // AC-10 / REQ-10 / REQ-11：真机清单与模拟清单寻址键集合与包依赖关系一致，模拟清单含工程路径。
        [Test]
        public void AC10_SimulateAndRuntimeManifests_AreConsistent()
        {
            var source = new TestAssetSource()
                .Add("Assets/A/a.png", 1L, "Assets/Shared/s.mat")
                .Add("Assets/A/b.png", 1L)
                .Add("Assets/Shared/s.mat", 1L);

            CollectResult result = CollectSharedSample(source);
            string outputDirectory = NewTempDir();
            BuildOutput build = new BuildPipelineRunner().Run(result, outputDirectory, new StubBundleWriter());
            PackageManifest manifest = ManifestWriter.BuildManifest(result, build, "com.nextasset.test", "1.0.0");
            SimulateManifest simulate = ManifestWriter.BuildSimulateManifest(result, manifest);

            byte[] simulateBytes = SimulateManifestSerializer.ToBytes(simulate);
            Assert.IsTrue(
                SimulateManifestSerializer.TryFromBytes(simulateBytes, out SimulateManifest loaded, out string error),
                error);

            Assert.AreEqual(manifest.Assets.Count, loaded.BaseManifest.Assets.Count);
            for (int i = 0; i < manifest.Assets.Count; i++)
            {
                Assert.AreEqual(manifest.Assets[i].Address, loaded.BaseManifest.Assets[i].Address);
                Assert.AreEqual(manifest.Assets[i].BundleIndex, loaded.BaseManifest.Assets[i].BundleIndex);
                CollectionAssert.AreEqual(
                    manifest.Assets[i].DependencyBundleIndices,
                    loaded.BaseManifest.Assets[i].DependencyBundleIndices);
            }

            Assert.AreEqual(manifest.Assets.Count, loaded.ProjectPathsByAddress.Count);
            string assetAddress = result.AddressByPath["Assets/A/a.png"];
            Assert.AreEqual("Assets/A/a.png", loaded.ProjectPathsByAddress[assetAddress]);
            Assert.IsTrue(loaded.IdentifiersByAddress.ContainsKey(assetAddress));

            string simulateText = Encoding.UTF8.GetString(simulateBytes);
            StringAssert.Contains("Assets/A/a.png", simulateText);

            byte[] runtimeBytes = ManifestSerializer.ToBytes(manifest);
            string runtimeText = Encoding.UTF8.GetString(runtimeBytes);
            // 契约（v3+，实测）：真机清单的包内加载键就是小写工程路径——清单确实携带工程路径，
            // 只是小写化，而不是文件名。这里正向断言事实，不用「不含某串」的反向断言：
            // 原来按大写比对 "Assets/" 永远成立，等于没有守卫。
            Assert.IsTrue(manifest.TryGetAsset(assetAddress, out AssetEntry runtimeEntry));
            Assert.AreEqual("assets/a/a.png", runtimeEntry.AssetPath, "真机清单的包内加载键必须是小写工程路径");
            Assert.AreEqual("a.png", runtimeEntry.AssetName, "资源名才是文件名");
            StringAssert.Contains("assets/a/a.png", runtimeText);
        }

        // AC-11 / REQ-12：未修改资源时复用缓存，修改后重建且内容反映修改。
        [Test]
        public void AC11_Cache_ReusesWhenUnchangedAndRebuildsWhenChanged()
        {
            string cacheDirectory = Path.Combine(NewTempDir(), "cache");
            var timestamps = new Dictionary<string, long> { { "Assets/A/a.png", 100L } };
            Func<string, long> timestampProvider = path => timestamps.TryGetValue(path, out long ticks) ? ticks : 0L;

            string value = "v1";
            Func<byte[]> builder = () => Encoding.UTF8.GetBytes(value);
            var assetPaths = new[] { "Assets/A/a.png" };

            byte[] first = SimulateManifestCache.GetOrBuild(
                cacheDirectory, "core", assetPaths, timestampProvider, builder, out bool rebuiltFirst, out double elapsedSeconds);
            Assert.IsTrue(rebuiltFirst);
            Assert.GreaterOrEqual(elapsedSeconds, 0.0);

            byte[] second = SimulateManifestCache.GetOrBuild(
                cacheDirectory, "core", assetPaths, timestampProvider, builder, out bool rebuiltSecond, out _);
            Assert.IsFalse(rebuiltSecond, "资源未变时必须命中缓存");
            CollectionAssert.AreEqual(first, second);

            Assert.IsTrue(File.Exists(Path.Combine(cacheDirectory, SimulateManifestCacheFormat.GetFileName("core"))));

            value = "v2";
            timestamps["Assets/A/a.png"] = 101L;
            byte[] third = SimulateManifestCache.GetOrBuild(
                cacheDirectory, "core", assetPaths, timestampProvider, builder, out bool rebuiltThird, out _);
            Assert.IsTrue(rebuiltThird, "资源时间戳变化时必须重建");
            StringAssert.Contains("v2", Encoding.UTF8.GetString(third));
        }

        // T-11：非编辑器模拟模式或缓存缺失时提供者返回失败；命中缓存时返回模拟清单字节。
        [Test]
        public void AC11_Provider_FailsOutsideSimulateModeOrWithoutCache()
        {
            string cacheDirectory = NewTempDir();
            var timestamps = new Dictionary<string, long> { { "Assets/A/a.png", 100L } };
            Func<string, long> timestampProvider = path => timestamps.TryGetValue(path, out long ticks) ? ticks : 0L;
            var assetPaths = new[] { "Assets/A/a.png" };

            var disabled = new SimulateManifestProvider(false, cacheDirectory, timestampProvider);
            Assert.IsFalse(disabled.TryGetManifest("core", out byte[] none));
            Assert.IsNull(none);

            var enabled = new SimulateManifestProvider(true, cacheDirectory, timestampProvider);
            Assert.IsFalse(enabled.TryGetManifest("core", out byte[] missing));
            Assert.IsNull(missing);

            SimulateManifestCache.GetOrBuild(
                cacheDirectory, "core", assetPaths, timestampProvider,
                () => Encoding.UTF8.GetBytes("manifest"), out _, out _);

            Assert.IsTrue(enabled.TryGetManifest("core", out byte[] cached));
            Assert.AreEqual("manifest", Encoding.UTF8.GetString(cached));

            timestamps["Assets/A/a.png"] = 999L;
            Assert.IsFalse(enabled.TryGetManifest("core", out byte[] stale), "时间戳失效时不得返回缓存");
            Assert.IsNull(stale);
        }
    }
}
