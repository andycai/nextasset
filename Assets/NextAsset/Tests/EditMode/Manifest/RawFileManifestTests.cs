using System;
using System.Collections.Generic;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Manifest.Tests
{
    /// <summary>
    /// 清单 v4 的原生文件表：非 AssetBundle 的原始文件（热更 dll、配置表、视频等）按地址交付，
    /// 与包体并列记录地址、落盘文件名、大小与 CRC32，供加载与下载共用。
    /// </summary>
    public sealed class RawFileManifestTests
    {
        private static PackageManifest BuildWithRawFiles()
        {
            var assets = new[] { new AssetEntry("ui/a", 0, "a.prefab", "assets/ui/a.prefab", Array.Empty<int>()) };
            var bundles = new[] { new BundleEntry("bundle-a", "h", 1u, 100L, new[] { "ui/a" }, new[] { "base" }) };
            var rawFiles = new[]
            {
                new RawFileEntry("hotfixdll", "hotfix.dll", 4096L, 0x1234abcd),
                new RawFileEntry("configtable", "config.bytes", 512L, 0x0000ffff),
            };

            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets, bundles,
                EFileNameStyle.HashName, rawFiles);
            manifest.BuildIndices();
            return manifest;
        }

        // v4 必须能往返原生文件表：地址、文件名、大小与 CRC 一个都不能丢。
        [Test]
        public void RawFiles_RoundTripThroughBinary()
        {
            PackageManifest source = BuildWithRawFiles();
            byte[] bytes = ManifestSerializer.ToBytes(source);

            Assert.IsTrue(
                ManifestDeserializer.TryRead(bytes, ManifestReadOptions.Default, out PackageManifest loaded, out string error),
                error);

            Assert.AreEqual(4, loaded.FormatVersion);
            Assert.AreEqual(2, loaded.RawFiles.Length);
            Assert.AreEqual("hotfixdll", loaded.RawFiles[0].Address);
            Assert.AreEqual("hotfix.dll", loaded.RawFiles[0].FileName);
            Assert.AreEqual(4096L, loaded.RawFiles[0].FileSize);
            Assert.AreEqual(0x1234abcdu, loaded.RawFiles[0].FileCrc);
            Assert.AreEqual("configtable", loaded.RawFiles[1].Address);
        }

        // 按地址查原生文件：命中返回条目，未命中返回假且不抛异常。
        [Test]
        public void TryGetRawFile_ResolvesByAddress()
        {
            PackageManifest manifest = BuildWithRawFiles();

            Assert.IsTrue(manifest.TryGetRawFile("hotfixdll", out RawFileEntry entry));
            Assert.AreEqual("hotfix.dll", entry.FileName);

            Assert.IsFalse(manifest.TryGetRawFile("nope", out RawFileEntry missing));
            Assert.IsNull(missing);
        }

        // 旧清单（v1-v3）没有原生文件表：读取时补空数组，不得报错。
        [Test]
        public void LegacyManifest_HasNoRawFiles()
        {
            var legacy = new PackageManifest(
                PackageManifest.MinSupportedFormatVersion, "core", "1.0.0",
                new[] { new AssetEntry("ui/a", 0, "a.prefab", Array.Empty<int>()) },
                new[] { new BundleEntry("bundle-a", "h", 12L, new[] { "ui/a" }, Array.Empty<string>()) });

            Assert.AreEqual(0, legacy.RawFiles.Length);
            Assert.IsFalse(legacy.TryGetRawFile("hotfixdll", out _));
        }

        // 同地址重复登记是构建期错误：运行期按地址只会命中一个，另一份静默不可达。
        [Test]
        public void DuplicateRawFileAddress_IsRejectedAtBuild()
        {
            var rawFiles = new[]
            {
                new RawFileEntry("dup", "a.dll", 1L, 0u),
                new RawFileEntry("dup", "b.dll", 1L, 0u),
            };

            Assert.Throws<ArgumentException>(() => new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0",
                Array.Empty<AssetEntry>(), Array.Empty<BundleEntry>(),
                EFileNameStyle.HashName, rawFiles).BuildIndices());
        }
    }
}
