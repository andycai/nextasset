using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 原生文件的运行期读取：按地址从包的可写来源优先取字节，缺失时回落只读来源。
    /// <para>
    /// 封装层用它读热更产物（dll、配置表），所以失败必须是「返回空 + 明确错误」，不能抛异常穿透到业务。
    /// 原生文件不走 AssetBundle：没有包体、没有引擎请求，读到字节就算完成。
    /// </para>
    /// </summary>
    public sealed class RawFileReadTests
    {
        private static PackageManifest Manifest(params RawFileEntry[] rawFiles)
        {
            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0",
                new[] { new AssetEntry("ui/a", 0, "a.prefab", "assets/ui/a.prefab", new int[0]) },
                new[] { new BundleEntry("core.bundle", "h", 0u, 4L, new[] { "ui/a" }, new[] { "base" }) },
                EFileNameStyle.HashName,
                rawFiles);
            manifest.BuildIndices();
            return manifest;
        }

        private static ResourcePackage CreatePackage(
            FakeFileAccess readOnly, FakeFileAccess writable, params RawFileEntry[] rawFiles)
        {
            return new ResourcePackage(
                "core", EPackageMode.Online, Manifest(rawFiles), readOnly, writable,
                new FakeEngine(), new LoadingSettings(30.0, NextAssetSettings.Default), () => 100.0);
        }

        // 可写来源优先：已下载的新版要盖住随包内置的旧文件。
        [Test]
        public void RawFile_PrefersWritableSource()
        {
            var builtin = new FakeFileAccess();
            builtin.Add("hotfix.dll", new byte[] { 1, 1, 1 });
            var sandbox = new FakeFileAccess();
            sandbox.Add("hotfix.dll", new byte[] { 2, 2, 2, 2 });

            ResourcePackage package = CreatePackage(
                builtin, sandbox, new RawFileEntry("hotfixdll", "hotfix.dll", 4L, 0u));

            Assert.IsTrue(package.TryReadRawFile("hotfixdll", out byte[] bytes, out string error), error);
            CollectionAssert.AreEqual(new byte[] { 2, 2, 2, 2 }, bytes);
        }

        // 可写来源没有时回落只读来源。
        [Test]
        public void RawFile_FallsBackToReadOnlySource()
        {
            var builtin = new FakeFileAccess();
            builtin.Add("config.bytes", new byte[] { 9, 9 });
            var sandbox = new FakeFileAccess();

            ResourcePackage package = CreatePackage(
                builtin, sandbox, new RawFileEntry("configtable", "config.bytes", 2L, 0u));

            Assert.IsTrue(package.TryReadRawFile("configtable", out byte[] bytes, out string error), error);
            CollectionAssert.AreEqual(new byte[] { 9, 9 }, bytes);
        }

        // 未登记的地址必须明确失败：静默返回空字节会让调用方以为读到了空文件。
        [Test]
        public void UnknownAddress_FailsWithReason()
        {
            ResourcePackage package = CreatePackage(new FakeFileAccess(), new FakeFileAccess());

            Assert.IsFalse(package.TryReadRawFile("nope", out byte[] bytes, out string error));
            Assert.IsNull(bytes);
            Assert.IsNotEmpty(error);
        }

        // 登记了但文件不存在：同样明确失败，不抛异常。
        [Test]
        public void RegisteredButMissingFile_FailsWithReason()
        {
            ResourcePackage package = CreatePackage(
                new FakeFileAccess(), new FakeFileAccess(),
                new RawFileEntry("hotfixdll", "hotfix.dll", 4L, 0u));

            Assert.IsFalse(package.TryReadRawFile("hotfixdll", out byte[] bytes, out string error));
            Assert.IsNull(bytes);
            Assert.IsNotEmpty(error);
        }

        // CRC 不符必须失败：内容被截断或替换时不能把坏字节交给热更加载器。
        [Test]
        public void CrcMismatch_FailsWithReason()
        {
            var builtin = new FakeFileAccess();
            byte[] payload = { 7, 7, 7, 7 };
            builtin.Add("hotfix.dll", payload);
            uint wrongCrc = CRC32.Compute(payload) ^ 0xffffffffu;

            ResourcePackage package = CreatePackage(
                builtin, new FakeFileAccess(),
                new RawFileEntry("hotfixdll", "hotfix.dll", 4L, wrongCrc));

            Assert.IsFalse(package.TryReadRawFile("hotfixdll", out byte[] bytes, out string error));
            Assert.IsNull(bytes);
            StringAssert.Contains("CRC", error);
        }

        // CRC 正确时必须成功：不能因为加了校验就把正常路径挡住。
        [Test]
        public void CrcMatch_Succeeds()
        {
            var builtin = new FakeFileAccess();
            byte[] payload = { 5, 6, 7 };
            builtin.Add("hotfix.dll", payload);

            ResourcePackage package = CreatePackage(
                builtin, new FakeFileAccess(),
                new RawFileEntry("hotfixdll", "hotfix.dll", 3L, CRC32.Compute(payload)));

            Assert.IsTrue(package.TryReadRawFile("hotfixdll", out byte[] bytes, out string error), error);
            CollectionAssert.AreEqual(payload, bytes);
        }
    }
}
