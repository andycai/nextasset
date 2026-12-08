using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace NextAsset.PlayerBench
{
    /// <summary>
    /// 在**构建出来的播放器**里量同一条包体的两条加载路径，这是编辑器测不出来的部分：
    /// 编辑器里 <c>LoadFromFileAsync</c> 走编辑器自己的文件层，且热态差异被 JIT 与缓存吃掉。
    /// 只依赖引擎 API，不引用 NextAsset 程序集——量的是「引擎拿文件」和「引擎拿字节」的差价本身。
    /// </summary>
    public sealed class BenchRunner : MonoBehaviour
    {
        private void Start()
        {
            _ = RunAsync();
        }

        private async Task RunAsync()
        {
            string bundleFile = Argument("-benchFile");
            int iterations = int.TryParse(Argument("-benchIters") ?? "5", out int parsed) ? parsed : 5;
            string outPath = Argument("-benchOut");

            if (string.IsNullOrEmpty(bundleFile) || !File.Exists(bundleFile))
            {
                Debug.LogError("[player-bench] 缺少 -benchFile 或文件不存在: " + bundleFile);
                Application.Quit(2);
                return;
            }

            var bundleBytes = File.ReadAllBytes(bundleFile);
            var lines = new StringBuilder();
            lines.Append("{\"bundleBytes\": ").Append(bundleBytes.Length)
                .Append(", \"iterations\": ").Append(iterations)
                .Append(", \"runs\": [");

            bool first = true;
            // 先各跑一次热身，把文件缓存、JIT、bundle 解压代码路径都走一遍，测量段才是干净的。
            await LoadFromPath(bundleFile);
            await LoadFromMemory(bundleBytes);

            for (int i = 0; i < iterations; i++)
            {
                LoadSample pathSample = await LoadFromPath(bundleFile);
                LoadSample memorySample = await LoadFromMemory(bundleBytes);
                foreach (LoadSample sample in new[] { pathSample, memorySample })
                {
                    if (!first)
                    {
                        lines.Append(", ");
                    }

                    first = false;
                    lines.Append("{\"route\": \"").Append(sample.Route)
                        .Append("\", \"iteration\": ").Append(i)
                        .Append(", \"ms\": ").Append(sample.Milliseconds.ToString("F3", CultureInfo.InvariantCulture))
                        .Append(", \"managedDeltaBytes\": ").Append(sample.ManagedDeltaBytes)
                        .Append('}');
                }
            }

            lines.Append("]}");

            if (!string.IsNullOrEmpty(outPath))
            {
                File.WriteAllText(outPath, lines.ToString());
            }

            Debug.Log("[player-bench] " + lines);
            Application.Quit(0);
        }

        private static async Task<LoadSample> LoadFromPath(string bundleFile)
        {
            Collect();
            long before = ManagedBytes();
            var watch = Stopwatch.StartNew();
            AssetBundleCreateRequest request = AssetBundle.LoadFromFileAsync(bundleFile);
            await request;
            watch.Stop();
            request.assetBundle?.Unload(true);
            long delta = ManagedBytes() - before;
            return new LoadSample("path", watch.Elapsed.TotalMilliseconds, delta);
        }

        private static async Task<LoadSample> LoadFromMemory(byte[] bytes)
        {
            Collect();
            long before = ManagedBytes();
            var watch = Stopwatch.StartNew();
            AssetBundleCreateRequest request = AssetBundle.LoadFromMemoryAsync(bytes);
            await request;
            watch.Stop();
            request.assetBundle?.Unload(true);
            long delta = ManagedBytes() - before;
            return new LoadSample("memory", watch.Elapsed.TotalMilliseconds, delta);
        }

        private static void Collect()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        private static long ManagedBytes()
        {
            return GC.GetTotalMemory(false);
        }

        private static string Argument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.Ordinal))
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        private readonly struct LoadSample
        {
            public LoadSample(string route, double milliseconds, long managedDeltaBytes)
            {
                Route = route;
                Milliseconds = milliseconds;
                ManagedDeltaBytes = managedDeltaBytes;
            }

            public string Route { get; }

            public double Milliseconds { get; }

            public long ManagedDeltaBytes { get; }
        }
    }

    internal static class AwaitableRequest
    {
        public static TaskAwaiter<AssetBundle> GetAwaiter(this AssetBundleCreateRequest request)
        {
            var source = new TaskCompletionSource<AssetBundle>();
            request.completed += _ => source.TrySetResult(request.assetBundle);
            return source.Task.GetAwaiter();
        }
    }
}
