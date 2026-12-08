using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace NextAsset.Loading.PlayMode.Tests
{
    /// <summary>
    /// 真实包体的加载基线：用 CLI 构建出来的 Space Shooter 产物（默认管线 ScriptableBundle，8 个包体、约 14MB）
    /// 量三件 P1/P3 要改的事——首个资源的加载延迟、峰值托管内存增量、加载完成后的空闲帧成本。
    /// 夹具不在这里构建：构建要两分钟，交给 scripts/run-bench.sh 用 BuildCommand 产一次；
    /// 夹具缺失时本用例直接判失败并说明怎么生成，不做「静默用替身顶上」这种会把基线变假的事。
    /// </summary>
    [TestFixture]
    [Category("Benchmark")]
    public sealed class RealBundleBenchTests
    {
        private const string FixtureRelativePath = "Bundles/Bench/SpaceShooter";
        private const string PackageName = "DefaultPackage";
        private const int LoadCount = 50;

        // 引擎只接受 ThreadPriority 的合法取值：拿调度器里的任意优先级（如 100）直写
        // UnityEngine.AsyncOperation.priority 会触发原生断言「Undefined thread priority」，
        // 那是框架自己的映射缺陷，不该混进基线数字里。
        private const int BenchPriority = 0;
        private const int IdleFrames = 300;

        [SetUp]
        public void AllowEngineNoise()
        {
            // 基准测的是耗时与内存，不是日志契约；包体加载会带出引擎自己的噪声日志（如线程优先级断言）。
            LogAssert.ignoreFailingMessages = true;
        }

        [TearDown]
        public void RestoreLogAssert()
        {
            LogAssert.ignoreFailingMessages = false;
        }

        private static string FixtureRoot => Path.Combine(
            Path.GetDirectoryName(Application.dataPath), FixtureRelativePath);

        [UnityTest]
        public IEnumerator Bench_RealBundleLoad_LatencyMemoryAndIdleTick()
        {
            Assert.IsTrue(Directory.Exists(FixtureRoot),
                "缺少真实包体夹具：" + FixtureRoot + "；先跑 scripts/run-bench.sh（它会用 BuildCommand 产夹具）");

            PackageManifest manifest = LoadManifest(out string directory);
            Assert.IsNotEmpty(manifest.Assets, "夹具清单里没有资源");

            // 场景资源走另一套加载入口，混进来只会让基线口径变脏。
            var candidates = new List<string>();
            for (int i = 0; i < manifest.Assets.Count; i++)
            {
                AssetEntry entry = manifest.Assets[i];
                if (!entry.Address.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add(entry.Address);
                }
            }

            Assert.IsNotEmpty(candidates, "清单里没有可加载的非场景资源");

            var files = new BuiltinFileAccess(directory);
            var package = new ResourcePackage(
                PackageName, EPackageMode.Offline, manifest, files, null, null, LoadingSettings.Default);

            long heapBefore = Profiler.GetMonoUsedSizeLong();
            long heapPeak = heapBefore;
            var stopwatch = new Stopwatch();

            // 1) 首个资源：包含包体创建、解密判定与资源反序列化，是「本地包首帧延迟」的口径。
            string firstAddress = candidates[0];
            stopwatch.Restart();
            AssetHandle first = package.LoadAssetAsync(firstAddress, typeof(UnityEngine.Object), BenchPriority);
            yield return PumpWhile(package, () => first.IsDone, () => heapPeak = Math.Max(heapPeak, Profiler.GetMonoUsedSizeLong()));
            stopwatch.Stop();
            Assert.IsTrue(first.IsSucceeded,
                "首个资源加载失败: '" + first.Error + "' status=" + first.Status + " address=" + firstAddress);

            double firstLoadMs = stopwatch.Elapsed.TotalMilliseconds;
            Report("real_first_asset_load", firstLoadMs, firstLoadMs, 0);

            // 2) 逐个加载：取的是稳定的中位延迟，避免首次 JIT 与包创建混进来。
            var latencies = new List<double>(LoadCount);
            var handles = new List<AssetHandle>(LoadCount) { first };
            int budget = Math.Min(LoadCount, candidates.Count - 1);
            for (int i = 0; i < budget; i++)
            {
                string address = candidates[i + 1];
                stopwatch.Restart();
                AssetHandle handle = package.LoadAssetAsync(address, typeof(UnityEngine.Object), BenchPriority);
                yield return PumpWhile(package, () => handle.IsDone, () => heapPeak = Math.Max(heapPeak, Profiler.GetMonoUsedSizeLong()));
                stopwatch.Stop();

                if (handle.IsSucceeded)
                {
                    latencies.Add(stopwatch.Elapsed.TotalMilliseconds);
                }

                handles.Add(handle);
            }

            latencies.Sort();
            double median = latencies.Count > 0 ? latencies[latencies.Count / 2] : 0.0;
            double p99 = latencies.Count > 0 ? latencies[Math.Min(latencies.Count - 1, (int)(latencies.Count * 0.99))] : 0.0;
            Report("real_asset_load_median", median, p99, 0);

            long heapDelta = Profiler.GetMonoUsedSizeLong() - heapBefore;
            Debug.Log("[bench] 峰值托管内存增量 " + (heapPeak - heapBefore) + " B，结束时增量 " + heapDelta + " B");
            Report("real_peak_mono_heap_delta_mb", (heapPeak - heapBefore) / (1024.0 * 1024.0), (heapPeak - heapBefore) / (1024.0 * 1024.0), 0);

            // 3) 加载完成后的空闲帧：提供者与加载器都还在，量的是每帧的全量遍历成本。
            var samples = new double[IdleFrames];
            for (int frame = 0; frame < 20; frame++)
            {
                package.Tick();
            }

            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int frame = 0; frame < IdleFrames; frame++)
            {
                stopwatch.Restart();
                package.Tick();
                stopwatch.Stop();
                samples[frame] = stopwatch.Elapsed.TotalMilliseconds;
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            Array.Sort(samples);
            Report("real_idle_tick_after_load", samples[IdleFrames / 2], samples[(int)(IdleFrames * 0.99)],
                (double)allocated / IdleFrames);

            for (int i = 0; i < handles.Count; i++)
            {
                handles[i].Release();
            }

            package.Destroy();
        }

        private static IEnumerator PumpWhile(ResourcePackage package, Func<bool> condition, Action sampleHeap)
        {
            float deadline = Time.realtimeSinceStartup + 300f;
            while (!condition() && Time.realtimeSinceStartup < deadline)
            {
                package.Tick();
                sampleHeap();
                yield return null;
            }

            if (!condition())
            {
                throw new AssertionException("加载在 300 秒内没有完成");
            }

            yield break;
        }

        private static PackageManifest LoadManifest(out string directory)
        {
            // 产物的布局是 <根>/<版本>/…，版本记录落在版本目录里，不是根目录。
            string versionFileName = PackageFileNaming.GetPackageVersionFileName(PackageName);
            string versionDir = null;
            foreach (string candidate in Directory.EnumerateDirectories(FixtureRoot))
            {
                if (File.Exists(Path.Combine(candidate, versionFileName)))
                {
                    versionDir = candidate;
                    break;
                }
            }

            Assert.IsNotNull(versionDir, "夹具里找不到版本目录（缺 " + versionFileName + "）：" + FixtureRoot);
            directory = versionDir;
            string version = File.ReadAllText(Path.Combine(versionDir, versionFileName)).Trim();

            var files = new BuiltinFileAccess(directory);
            var manifestBytes = files.ReadAllBytes(PackageFileNaming.GetManifestBinaryFileName(PackageName, version));
            Assert.IsTrue(manifestBytes.Success, "读不到清单：" + manifestBytes.Error);
            Assert.IsTrue(
                ManifestDeserializer.TryRead(manifestBytes.Value, ManifestReadOptions.Default, out PackageManifest manifest, out string error),
                error);
            return manifest;
        }

        private static void Report(string name, double medianMs, double p99Ms, double bytesPerFrame)
        {
            string line = "{\"case\": \"" + name
                + "\", \"medianMs\": " + medianMs.ToString("F4", CultureInfo.InvariantCulture)
                + ", \"p99Ms\": " + p99Ms.ToString("F4", CultureInfo.InvariantCulture)
                + ", \"bytesPerFrame\": " + bytesPerFrame.ToString("F1", CultureInfo.InvariantCulture) + "}";

            TestContext.Progress.WriteLine("[bench] " + name + " median=" + medianMs.ToString("F4", CultureInfo.InvariantCulture)
                + " p99=" + p99Ms.ToString("F4", CultureInfo.InvariantCulture)
                + " alloc=" + bytesPerFrame.ToString("F1", CultureInfo.InvariantCulture));

            string path = Environment.GetEnvironmentVariable("NEXTASSET_BENCH_OUT");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            if (!File.Exists(path))
            {
                File.WriteAllText(path, "{\n  \"cases\": [\n    " + line);
            }
            else
            {
                File.AppendAllText(path, ",\n    " + line);
            }
        }

        [OneTimeTearDown]
        public void CloseReport()
        {
            string path = Environment.GetEnvironmentVariable("NEXTASSET_BENCH_OUT");
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                File.AppendAllText(path, "\n  ]\n}\n");
            }
        }
    }
}
