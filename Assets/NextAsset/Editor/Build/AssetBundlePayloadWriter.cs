using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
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

            string fileName = ManifestWriter.SanitizeFileName(bundleName) + ".bundle";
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
            string hash = ComputeHash(bytes);
            return new BundleArtifact(bundleName, filePath, hash, bytes.LongLength);
        }

        private static string ComputeHash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(bytes);
                var builder = new System.Text.StringBuilder(digest.Length * 2);
                for (int i = 0; i < digest.Length; i++)
                {
                    builder.Append(digest[i].ToString("x2"));
                }

                return builder.ToString();
            }
        }
    }
}
