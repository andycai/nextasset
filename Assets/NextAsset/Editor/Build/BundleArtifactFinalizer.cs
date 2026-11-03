using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using UnityEditor;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 包体收尾：对引擎已经落盘的每个包依次加密、取内容哈希与 CRC32、按命名样式派生交付文件名。
    /// 内置构建与可脚本化构建共用这一份实现：两条管线的清单字段必须逐字节同口径，
    /// 任何一边单独改哈希或加密顺序都会让下载校验在运行期才失败。
    /// </summary>
    public static class BundleArtifactFinalizer
    {
        /// <summary>
        /// 校验每个包都已落盘，就地加密（若有），再产出产物描述。
        /// 加密先于取哈希：清单记录的必须是磁盘上那份字节（可能是密文）的哈希与 CRC。
        /// </summary>
        public static List<BundleArtifact> Finalize(
            IReadOnlyList<CollectedBundle> bundles,
            string outputDirectory,
            EFileNameStyle fileNameStyle,
            IBundleEncryptor encryptor)
        {
            if (bundles == null)
            {
                throw new ArgumentNullException(nameof(bundles));
            }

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
                if (encryptor != null)
                {
                    bytes = encryptor.Encrypt(bytes);
                    File.WriteAllBytes(filePath, bytes);
                }

                string hash = FileHashUtility.ComputeContentHash(bytes);
                string fileName = BundleFileNaming.GetFileName(fileNameStyle, bundleName, hash);
                artifacts.Add(new BundleArtifact(
                    bundleName, fileName, filePath, hash, FileHashUtility.ComputeCrc32(bytes), bytes.LongLength));
            }

            return artifacts;
        }

        /// <summary>把收集结果翻译成引擎的包划分；两条构建管线的包划分口径必须一致。</summary>
        public static AssetBundleBuild[] ToAssetBundleBuilds(IReadOnlyList<CollectedBundle> bundles)
        {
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

            return builds;
        }
    }
}
