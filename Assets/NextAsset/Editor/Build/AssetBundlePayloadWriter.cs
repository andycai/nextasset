using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Utility;
using UnityEditor;

namespace NextAsset.Editor.Build
{
    /// <summary>基于可脚本化构建管线的包体写出：每个包一个 AssetBundle 文件并计算哈希。</summary>
    public sealed class AssetBundlePayloadWriter : IBundlePayloadWriter
    {
        public BundleArtifact Write(string bundleName, IReadOnlyList<string> assetPaths, string outputDirectory)
        {
            if (!Directory.Exists(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            // 包产物文件名必须正好等于包名：不追加扩展名、不做二次改写（设计 v3）。
            string fileName = bundleName;
            var build = new AssetBundleBuild
            {
                assetBundleName = fileName,
                assetNames = new string[assetPaths.Count],
            };

            for (int i = 0; i < assetPaths.Count; i++)
            {
                build.assetNames[i] = assetPaths[i];
            }

            BuildPipeline.BuildAssetBundles(
                outputDirectory,
                new[] { build },
                BuildAssetBundleOptions.ChunkBasedCompression,
                EditorUserBuildSettings.activeBuildTarget);

            string filePath = Path.Combine(outputDirectory, fileName);
            if (!File.Exists(filePath))
            {
                throw new InvalidOperationException("构建管线未产出包体: " + fileName);
            }

            byte[] bytes = File.ReadAllBytes(filePath);
            // 哈希口径与下载切片一致：CRC32 小写八位十六进制文本（manifest 设计 v4 / 设计 v3）。
            string hash = CRC32.Compute(bytes).ToString("x8");
            return new BundleArtifact(bundleName, filePath, hash, bytes.LongLength);
        }
    }
}
