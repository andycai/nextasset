using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 基于 Unity 内置 <c>BuildPipeline.BuildAssetBundles</c> 的包体写出：一次构建调用写出整批包。
    /// 引擎只能按包里声明的名字落盘，所以先写进中间目录，再由构建管线按命名样式改名搬进交付目录。
    /// 逐包调用会为每个包重建一次构建管线，既慢又会丢掉跨包依赖信息，因此按整批写出。
    /// 可脚本化构建管线的同类实现见 <see cref="ScriptableBundlePayloadWriter"/>。
    /// </summary>
    public sealed class AssetBundlePayloadWriter : IBundlePayloadWriter
    {
        private readonly BuildTarget m_Target;
        private readonly EBundleCompression m_Compression;
        private readonly EFileNameStyle m_FileNameStyle;
        private readonly bool m_ForceRebuild;
        private readonly IBundleEncryptor m_Encryptor;

        public AssetBundlePayloadWriter(
            BuildTarget target,
            EBundleCompression compression,
            EFileNameStyle fileNameStyle = EFileNameStyle.HashName,
            bool forceRebuild = false,
            IBundleEncryptor encryptor = null)
        {
            m_Encryptor = encryptor;
            m_Target = target;
            m_Compression = compression;
            m_FileNameStyle = BundleFileNaming.IsDefined(fileNameStyle) ? fileNameStyle : EFileNameStyle.HashName;
            m_ForceRebuild = forceRebuild;
        }

        public BundleWriteResult WriteAll(IReadOnlyList<CollectedBundle> bundles, string outputDirectory)
        {
            if (bundles == null)
            {
                throw new ArgumentNullException(nameof(bundles));
            }

            if (string.IsNullOrEmpty(outputDirectory))
            {
                throw new ArgumentException("输出目录不得为空", nameof(outputDirectory));
            }

            BuildPaths.RequireManagedPath(outputDirectory);
            foreach (var bundle in bundles) BuildPaths.ValidateSegment(bundle.BundleName);
            if (!Directory.Exists(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            if (bundles.Count == 0)
            {
                return new BundleWriteResult(Array.Empty<BundleArtifact>(), Array.Empty<string>());
            }

            var builds = BundleArtifactFinalizer.ToAssetBundleBuilds(bundles);
            if (builds.Length == 0)
            {
                return new BundleWriteResult(Array.Empty<BundleArtifact>(), Array.Empty<string>());
            }

            // 关掉强制重建时引擎复用中间目录里的缓存，未变资源不再重新打包（增量构建）。
            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                outputDirectory, builds, ToOptions(m_Compression, m_ForceRebuild), m_Target);
            if (manifest == null)
            {
                throw new InvalidOperationException("构建管线未返回包清单，检查构建设置与资源导入错误");
            }

            RemoveEditorOnlyManifests(outputDirectory, bundles);

            List<BundleArtifact> artifacts = BundleArtifactFinalizer.Finalize(
                bundles, outputDirectory, m_FileNameStyle, m_Encryptor);
            return new BundleWriteResult(artifacts, manifest.GetAllAssetBundles());
        }

        /// <summary>
        /// 构建选项。交付文件名由内容哈希派生（见 <see cref="BundleArtifactFinalizer"/>），所以包体字节必须与
        /// 机器和缓存状态无关。这里不写确定性选项：本版本没有 <c>DeterministicBundle</c> 这个枚举值，
        /// 而 <c>DeterministicAssetBundle</c> 已标废弃（注释写明「Unity 5.0 引入的构建系统里始终开启」），
        /// 写上去只多一条 CS0618 警告。实测同输入两次强制重建字节已相等，回归由 BundleDeterminismTests 盯，
        /// 跨机器与清缓存重建本机无法验证，属于已知限制。
        /// </summary>
        private static BuildAssetBundleOptions ToOptions(EBundleCompression compression, bool forceRebuild)
        {
            BuildAssetBundleOptions options;
            switch (compression)
            {
                case EBundleCompression.LZMA:
                    options = BuildAssetBundleOptions.None;
                    break;
                case EBundleCompression.Uncompressed:
                    options = BuildAssetBundleOptions.UncompressedAssetBundle;
                    break;
                default:
                    options = BuildAssetBundleOptions.ChunkBasedCompression;
                    break;
            }

            if (forceRebuild)
            {
                options |= BuildAssetBundleOptions.ForceRebuildAssetBundle;
            }

            return options;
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
