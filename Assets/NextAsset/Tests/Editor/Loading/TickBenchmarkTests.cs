using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 性能基线：只测量、不做优化，用来把「快了多少」从推断变成可对比的数字。
    /// 四组数据都跑测试替身引擎（不碰真实 IO 与解压），因为要量的是框架自身的每帧托管开销。
    /// 数字写到 NEXTASSET_BENCH_OUT 指向的文件里（JSON），由 scripts/run-bench.sh 归档；
    /// 前后对比必须同一台机器、同一份替身，否则数字不可比。
    /// </summary>
    [TestFixture]
    [Category("Benchmark")]
    public sealed class TickBenchmarkTests
    {
        private const int Frames = 1000;
        private const int WarmupFrames = 100;

        private static readonly List<string> s_Reports = new List<string>();

        [OneTimeTearDown]
        public void WriteReports()
        {
            string path = Environment.GetEnvironmentVariable("NEXTASSET_BENCH_OUT");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, "{\n  \"framesPerCase\": " + Frames + ",\n  \"cases\": [\n    "
                + string.Join(",\n    ", s_Reports) + "\n  ]\n}\n");
            Debug.Log("[bench] 报告已写入 " + path);
        }

        // 空包的空闲帧：框架的最小每帧成本。
        [Test]
        public void Bench_IdleTick_NoProviders()
        {
            ResourcePackage package = BuildPackage(0, 0, out _);
            Measure("idle_no_providers", package);
            package.Destroy();
        }

        // 已解析但未释放的提供者：ResolvePending 每帧仍会遍历它们，这是 P2 要消除的全量遍历。
        [Test]
        public void Bench_IdleTick_ResolvedProviders()
        {
            ResourcePackage package = BuildPackage(200, 5000, out List<AssetHandle> handles);
            Assert.AreEqual(5000, handles.Count, "夹具应保持全部句柄存活");
            Measure("idle_resolved_providers_5000", package);

            Release(handles);
            package.Destroy();
        }

        // 在途加载器：每帧真有事可做（指针推进、完成判定），量的是繁忙帧成本。
        [Test]
        public void Bench_BusyTick_PendingLoaders()
        {
            ResourcePackage package = BuildPackage(200, 2000, out List<AssetHandle> handles, holdRequests: true);
            Assert.AreEqual(2000, handles.Count);
            Measure("busy_pending_loaders_2000", package);

            Release(handles);
            package.Destroy();
        }

        private static void Measure(string name, ResourcePackage package)
        {
            for (int i = 0; i < WarmupFrames; i++)
            {
                package.Tick();
            }

            var samples = new double[Frames];
            var stopwatch = new Stopwatch();
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < Frames; i++)
            {
                stopwatch.Restart();
                package.Tick();
                stopwatch.Stop();
                samples[i] = stopwatch.Elapsed.TotalMilliseconds;
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            Array.Sort(samples);

            double median = samples[Frames / 2];
            double p99 = samples[(int)(Frames * 0.99)];
            double bytesPerFrame = (double)allocated / Frames;

            string report = "{\"case\": \"" + name
                + "\", \"medianMs\": " + median.ToString("F4", CultureInfo.InvariantCulture)
                + ", \"p99Ms\": " + p99.ToString("F4", CultureInfo.InvariantCulture)
                + ", \"bytesPerFrame\": " + bytesPerFrame.ToString("F1", CultureInfo.InvariantCulture) + "}";
            s_Reports.Add(report);

            TestContext.Progress.WriteLine(
                "[bench] " + name + " median=" + median.ToString("F4", CultureInfo.InvariantCulture)
                + "ms p99=" + p99.ToString("F4", CultureInfo.InvariantCulture)
                + "ms alloc=" + bytesPerFrame.ToString("F1", CultureInfo.InvariantCulture) + "B/frame");

            // 只挡病态回归：基线是「测量」而不是「门槛」，真正的收益判定看归档数字的前后对比。
            Assert.Less(median, 50.0, "空闲/繁忙帧中位耗时超过 50ms，先确认夹具没有退化而不是去优化");
        }

        /// <summary>构造夹具：bundleCount 个包、assetCount 个资源，默认全部加载完成并保持句柄存活。</summary>
        private static ResourcePackage BuildPackage(
            int bundleCount, int assetCount, out List<AssetHandle> handles, bool holdRequests = false)
        {
            handles = new List<AssetHandle>(assetCount);
            int perBundle = bundleCount == 0 ? 1 : Math.Max(1, (assetCount + bundleCount - 1) / bundleCount);

            var assets = new List<AssetEntry>(assetCount);
            var bundles = new List<BundleEntry>(bundleCount);
            var addressesByBundle = new List<string>[bundleCount];
            for (int b = 0; b < bundleCount; b++)
            {
                addressesByBundle[b] = new List<string>();
            }

            for (int i = 0; i < assetCount; i++)
            {
                int bundleIndex = Math.Min(bundleCount - 1, i / perBundle);
                string address = "addr/" + i;
                assets.Add(new AssetEntry(address, bundleIndex, "asset" + i, Array.Empty<int>()));
                addressesByBundle[bundleIndex].Add(address);
            }

            for (int b = 0; b < bundleCount; b++)
            {
                string bundleName = "bundle-" + b;
                bundles.Add(new BundleEntry(
                    bundleName, "hash" + b, 1u, 4L, addressesByBundle[b].ToArray(), new[] { "base" }));
            }

            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets.ToArray(), bundles.ToArray());
            manifest.BuildIndices();

            var files = new FakeFileAccess();
            for (int b = 0; b < bundleCount; b++)
            {
                files.Add("bundle-" + b, new byte[] { 1, 2, 3, 4 });
            }

            var engine = new FakeEngine
            {
                HoldAssetRequests = holdRequests,
                MainResult = s_Result,
            };

            var package = new ResourcePackage(
                "core", EPackageMode.Offline, manifest, files, null, engine,
                new LoadingSettings(30.0, NextAsset.Utility.NextAssetSettings.Default));

            for (int i = 0; i < assetCount; i++)
            {
                handles.Add(package.LoadAssetAsync("addr/" + i, typeof(Texture2D), 100));
            }

            // 完成一轮：繁忙帧夹具刻意扣住请求，让加载器停在在途状态。
            for (int frame = 0; frame < 200; frame++)
            {
                package.Tick();
            }

            return package;
        }

        private static readonly Texture2D s_Result = new Texture2D(1, 1);

        private static void Release(List<AssetHandle> handles)
        {
            for (int i = 0; i < handles.Count; i++)
            {
                handles[i].Release();
            }

            handles.Clear();
        }
    }
}
