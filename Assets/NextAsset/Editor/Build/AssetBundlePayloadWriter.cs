using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Collector;
using NextAsset.Utility;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 基于可脚本化构建管线的包体写出：一次构建调用写出整批包，产物文件名等于包名。
    /// 逐包调用会为每个包重建一次构建管线，既慢又会丢掉跨包依赖信息，因此按整批写出。
    /// </summary>
    public sealed class AssetBundlePayloadWriter : IBundlePayloadWriter
    {
        private readonly BuildTarget m_Target;
        private readonly EBundleCompression m_Compression;

        public AssetBundlePayloadWriter(BuildTarget target, EBundleCompression compression)
        {
            m_Target = target;
            m_Compression = compression;
        }

        public IReadOnlyList<BundleArtifact> WriteAll(IReadOnlyList<CollectedBundle> bundles, string outputDirectory)
        {
            if (bundles == null)
            {
                throw new ArgumentNullException(nameof(bundles));
            }

            if (string.IsNullOrEmpty(outputDirectory))
            {
                throw new ArgumentException("输出目录不得为空", nameof(outputDirectory));
            }

            if (!Directory.Exists(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            if (bundles.Count == 0)
            {
                return Array.Empty<BundleArtifact>();
            }

            var builds = new AssetBundleBuild[bundles.Count];
            for (int i = 0; i < bundles.Count; i++)
            {
                CollectedBundle bundle = bundles[i];
                builds[i] = new AssetBundleBuild
                {
                    assetBundleName = bundle.BundleName,
                    assetNames = bundle.AssetPaths.ToArray(),
                };
            }

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                outputDirectory, builds, ToOptions(m_Compression), m_Target);
            if (manifest == null)
            {
                throw new InvalidOperationException("构建管线未返回包清单，检查构建设置与资源导入错误");
            }

            RemoveEditorOnlyManifests(outputDirectory, bundles);

            var artifacts = new List<BundleArtifact>(bundles.Count);
            for (int i = 0; i < bundles.Count; i++)
            {
                string bundleName = bundles[i].BundleName;
                string filePath = Path.Combine(outputDirectory, bundleName);
                if (!File.Exists(filePath))
                {
                    throw new InvalidOperationException("构建管线未产出包体: " + bundleName);
                }

                byte[] bytes = File.ReadAllBytes(filePath);
                // 哈希口径与下载切片一致：CRC32 小写八位十六进制文本（manifest 设计 v4 / 设计 v3）。
                string hash = CRC32.Compute(bytes).ToString("x8");
                artifacts.Add(new BundleArtifact(bundleName, filePath, hash, bytes.LongLength));
            }

            return artifacts;
        }

        private static BuildAssetBundleOptions ToOptions(EBundleCompression compression)
        {
            switch (compression)
            {
                case EBundleCompression.LZMA:
                    return BuildAssetBundleOptions.None;
                case EBundleCompression.Uncompressed:
                    return BuildAssetBundleOptions.UncompressedAssetBundle;
                default:
                    return BuildAssetBundleOptions.ChunkBasedCompression;
            }
        }

        /// <summary>
        /// 删除 Unity 在输出目录生成的构建清单与逐包 .manifest 文本：它们只在编辑器内有用，
        /// 留在部署目录会被当成未知产物上传。包名与目录名同名时以真实包体为准，不误删。
        /// </summary>
        private static void RemoveEditorOnlyManifests(string outputDirectory, IReadOnlyList<CollectedBundle> bundles)
        {
            var bundleNames = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < bundles.Count; i++)
            {
                bundleNames.Add(bundles[i].BundleName);
            }

            string folderName = new DirectoryInfo(outputDirectory).Name;
            DeleteUnlessBundle(Path.Combine(outputDirectory, folderName), bundleNames);
            DeleteUnlessBundle(Path.Combine(outputDirectory, folderName + ".manifest"), bundleNames);
            for (int i = 0; i < bundles.Count; i++)
            {
                DeleteUnlessBundle(Path.Combine(outputDirectory, bundles[i].BundleName + ".manifest"), bundleNames);
            }
        }

        private static void DeleteUnlessBundle(string path, HashSet<string> bundleNames)
        {
            if (bundleNames.Contains(Path.GetFileName(path)) || !File.Exists(path))
            {
                return;
            }

            File.Delete(path);
        }
    }
}
