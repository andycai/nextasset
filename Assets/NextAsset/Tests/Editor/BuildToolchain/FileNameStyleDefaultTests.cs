using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Download;
using NextAsset.Editor.Build;
using NextAsset.FileAccess;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>
    /// 命名样式的默认值必须让「内容变化」改变物理文件名：
    /// 增量下载计划只比对文件大小，文件名固定时，同尺寸的新内容会被判成「已是最新」而永不更新。
    /// </summary>
    public sealed class FileNameStyleDefaultTests
    {
        [Test]
        public void DefaultStyle_EncodesContentHash()
        {
            EFileNameStyle style = ScriptableObject.CreateInstance<BuildSettings>().FileNameStyle;

            Assert.AreNotEqual(
                EFileNameStyle.BundleName,
                style,
                "默认命名样式不得是纯包名：同尺寸内容更新会被增量下载计划静默跳过");
            Assert.AreEqual(
                style,
                BundleFileNaming.IsDefined(style) ? style : EFileNameStyle.BundleName);
        }

        // 内容变了但大小不变：只有文件名带内容哈希时，计划才会把它判成缺失。
        [Test]
        public void Plan_DetectsSameSizeContentChange_WhenStyleEncodesHash()
        {
            var local = new StubAccess();
            local.Seed("bundle_alpha.bundle", 100L); // 旧内容的文件名

            var bundles = new[] { new BundleEntry("bundle", "beta", 1u, 100L, new[] { "a" }, new[] { "base" }) };
            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0",
                new[] { new AssetEntry("a", 0, "a.png", new int[0]) }, bundles,
                EFileNameStyle.BundleName_HashName);

            System.Collections.Generic.IReadOnlyList<DownloadPlanEntry> plan =
                DownloadPlan.ForTags(manifest, new[] { "base" }, local);

            Assert.AreEqual(1, plan.Count, "新内容的文件名不存在，必须判成需要下载");
            Assert.AreEqual(EDownloadPlanReason.Missing, plan[0].Reason);
        }
    }

    /// <summary>最小文件来源：只记录已存在的文件与大小，够下载计划判定用。</summary>
    internal sealed class StubAccess : IFileAccess
    {
        private readonly Dictionary<string, long> m_Sizes = new Dictionary<string, long>(StringComparer.Ordinal);

        public void Seed(string path, long size)
        {
            m_Sizes[path] = size;
        }

        public bool Exists(string path)
        {
            return m_Sizes.ContainsKey(path);
        }

        public FileAccessResult<byte[]> ReadAllBytes(string path)
        {
            return FileAccessResult<byte[]>.Fail("未实现");
        }

        public FileAccessResult<Stream> OpenRead(string path)
        {
            return FileAccessResult<Stream>.Fail("未实现");
        }

        public FileAccessResult WriteAllBytes(string path, byte[] data)
        {
            return FileAccessResult.Fail("未实现");
        }

        public FileAccessResult Delete(string path)
        {
            return FileAccessResult.Fail("未实现");
        }

        public IReadOnlyList<string> ListFiles(string path)
        {
            return Array.Empty<string>();
        }

        public FileAccessResult<long> GetSize(string path)
        {
            return m_Sizes.TryGetValue(path, out long size)
                ? FileAccessResult<long>.Ok(size)
                : FileAccessResult<long>.Fail("不存在");
        }
    }
}
