using System;
using NextAsset.Download;
using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 包级下载器工厂：把「远端地址、可写来源、后端、并发与重试」收敛到包实例上。
    /// <para>
    /// 锁三件事：非联机模式显式拒绝并说清理由、缺远端地址时错误指名该给哪个参数、
    /// 按标签筛选的条目数与清单一致。第一条尤其重要——返回一个空下载器会让「本模式不下包」
    /// 变成调用方的隐式知识，而现象是补丁阶段静默什么都不做。
    /// </para>
    /// </summary>
    public sealed class DownloaderFactoryTests
    {
        private static PackageManifest Manifest()
        {
            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0",
                new[] { new AssetEntry("ui/a", 0, "a.prefab", "assets/ui/a.prefab", new int[0]) },
                new[]
                {
                    new BundleEntry("core.bundle", "h1", 0u, 4L, new[] { "ui/a" }, new[] { "base" }),
                    new BundleEntry("dlc.bundle", "h2", 0u, 8L, new[] { "ui/b" }, new[] { "dlc" }),
                },
                EFileNameStyle.HashName);
            manifest.BuildIndices();
            return manifest;
        }

        private static ResourcePackage Package(string remoteBaseUrl, EPackageMode mode = EPackageMode.Online)
        {
            return new ResourcePackage(
                "core", mode, Manifest(), new FakeFileAccess(), new FakeFileAccess(),
                new FakeEngine(), new LoadingSettings(30.0, NextAssetSettings.Default), () => 100.0,
                remoteBaseUrl: remoteBaseUrl);
        }

        /// <summary>离线与编辑器模拟没有远端地址也没有可写沙箱，必须显式拒绝。</summary>
        [Test]
        public void NonOnline_Mode_Refuses_With_Reason()
        {
            ResourcePackage package = Package(null, EPackageMode.Offline);

            var exception = Assert.Throws<InvalidOperationException>(
                () => package.CreateDownloaderFromTags());

            StringAssert.Contains("Online", exception.Message, "拒绝时必须说明只有联机模式能下包。");
        }

        /// <summary>缺远端地址时错误必须指名参数，而不是只说「无法创建」。</summary>
        [Test]
        public void Online_Without_Remote_Address_Names_The_Parameter()
        {
            ResourcePackage package = Package(null);

            var exception = Assert.Throws<InvalidOperationException>(
                () => package.CreateDownloaderFromTags());

            StringAssert.Contains("RemoteBaseUrl", exception.Message, "错误必须指名要给的参数。");
        }

        /// <summary>空标签数组等于全部包体；按标签筛选时只留匹配的条目。</summary>
        [Test]
        public void Tag_Filter_Matches_Manifest()
        {
            ResourcePackage package = Package("http://127.0.0.1:9/base/");

            DownloaderOperation all = package.CreateDownloaderFromTags(skipUpToDate: false);
            Assert.AreEqual(2, all.TotalDownloadCount, "空标签数组应选中全部包体。");

            DownloaderOperation dlc = package.CreateDownloaderFromTags(new[] { "dlc" }, skipUpToDate: false);
            Assert.AreEqual(1, dlc.TotalDownloadCount, "按标签筛选应只留匹配条目。");
            Assert.AreEqual(8L, dlc.TotalDownloadBytes, "总量应等于选中条目的清单大小。");
        }

        /// <summary>远端地址落在包实例上，调用方不必自己再存一份；末尾斜杠会被裁掉。</summary>
        [Test]
        public void Remote_Address_Is_Kept_On_The_Package()
        {
            ResourcePackage package = Package("http://127.0.0.1:9/base/");

            Assert.AreEqual("http://127.0.0.1:9/base", package.RemoteBaseUrl);
            Assert.IsNotNull(package.RemoteService);
        }

        /// <summary>并发小于 VIP 预留时不构造非法设置：1 到 2 个并发必须能用。</summary>
        [Test]
        public void Small_Concurrency_Is_Accepted()
        {
            ResourcePackage package = Package("http://127.0.0.1:9/base/");

            Assert.DoesNotThrow(() => package.CreateDownloaderFromTags(totalConcurrency: 1, skipUpToDate: false));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => package.CreateDownloaderFromTags(totalConcurrency: 0));
        }
    }
}
