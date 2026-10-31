using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NextAsset.EditorBridge;

namespace NextAsset.Editor.Simulate
{
    /// <summary>编辑器模拟清单缓存：按包名分文件，以资源时间戳失效，未变则复用。</summary>
    public static class SimulateManifestCache
    {
        public const string CacheFolderName = "NextAsset/SimulateManifest";

        /// <summary>工程本地缓存目录下的框架子目录。</summary>
        public static string GetCacheDirectory(string projectRoot)
        {
            return Path.Combine(projectRoot ?? string.Empty, "Library", "NextAsset", "SimulateManifest");
        }

        /// <summary>读取命中则复用，否则调用 builder 重建并落盘；rebuilt 标明本次是否重建，elapsedSeconds 为首次生成耗时。</summary>
        public static byte[] GetOrBuild(
            string cacheDirectory,
            string bundleName,
            IReadOnlyList<string> assetPaths,
            Func<string, long> timestampProvider,
            Func<byte[]> builder,
            out bool rebuilt,
            out double elapsedSeconds)
        {
            rebuilt = false;
            elapsedSeconds = 0.0;
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (string.IsNullOrEmpty(cacheDirectory))
            {
                throw new ArgumentException("缓存目录不得为空", nameof(cacheDirectory));
            }

            NextAsset.Editor.Build.BuildPaths.ValidateSegment(bundleName);
            string managedFile = Path.Combine(cacheDirectory, SimulateManifestCacheFormat.GetFileName(bundleName));
            NextAsset.Editor.Build.BuildPaths.RequireManagedPath(managedFile);
            if (!Directory.Exists(cacheDirectory))
            {
                Directory.CreateDirectory(cacheDirectory);
            }

            string filePath = Path.Combine(cacheDirectory, SimulateManifestCacheFormat.GetFileName(bundleName));
            if (File.Exists(filePath))
            {
                byte[] cached = File.ReadAllBytes(filePath);
                if (SimulateManifestCacheFormat.TryRead(cached, out string cachedName, out byte[] cachedManifest, out List<KeyValuePair<string, long>> cachedStamps, out _)
                    && string.Equals(cachedName, bundleName ?? string.Empty, StringComparison.Ordinal)
                    && SimulateManifestCacheFormat.IsFresh(cachedStamps, timestampProvider))
                {
                    return cachedManifest;
                }
            }

            var stopwatch = Stopwatch.StartNew();
            byte[] generated = builder();
            stopwatch.Stop();
            elapsedSeconds = stopwatch.Elapsed.TotalSeconds;

            var stamps = new List<KeyValuePair<string, long>>();
            if (assetPaths != null)
            {
                for (int i = 0; i < assetPaths.Count; i++)
                {
                    string path = assetPaths[i];
                    if (string.IsNullOrEmpty(path))
                    {
                        continue;
                    }

                    stamps.Add(new KeyValuePair<string, long>(path, timestampProvider != null ? timestampProvider(path) : 0L));
                }
            }

            File.WriteAllBytes(filePath, SimulateManifestCacheFormat.Write(bundleName, generated ?? Array.Empty<byte>(), stamps));
            rebuilt = true;
            return generated;
        }
    }
}
