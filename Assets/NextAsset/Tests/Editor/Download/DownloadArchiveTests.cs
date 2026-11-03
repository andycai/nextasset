using System;
using System.Collections.Generic;
using NextAsset.Download;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Download.Tests
{
    /// <summary>
    /// 长会话的任务表回收：每次热更都会积一批终结任务，不归档会让每帧遍历与常驻内存随时间增长。
    /// 归档只清任务表与调度表，统计保留（失败清单还要能被人看到）。
    /// </summary>
    [TestFixture]
    public class DownloadArchiveTests
    {
        private static PackageManifest Manifest(params string[] bundleNames)
        {
            var assets = new List<AssetEntry>();
            var bundles = new List<BundleEntry>();
            for (int i = 0; i < bundleNames.Length; i++)
            {
                assets.Add(new AssetEntry("addr/" + i, i, bundleNames[i], new int[0]));
                bundles.Add(new BundleEntry(bundleNames[i], "h", 1u, 16L, new[] { "addr/" + i }, new[] { "base" }));
            }

            return new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets.ToArray(), bundles.ToArray());
        }

        [Test]
        public void ArchiveCompleted_TrimsTaskTablesKeepsStatistics()
        {
            var content = new byte[16];
            var backend = new FakeDownloadBackend(content);
            var writable = new MemoryFileAccess();
            var settings = new DownloadSettings(
                totalConcurrency: 2, vipReservedSlots: 0, maxStartsPerFrame: 2,
                maxRetries: 0, backoffSeconds: new double[] { 0 });
            var service = new RemoteService("http://test", "core");

            DownloaderOperation downloader = DownloaderOperation.FromTags(
                Manifest("bundle-a", "bundle-b"), Array.Empty<string>(), service, settings, backend, writable);
            downloader.Begin();
            for (int i = 0; i < 400 && !downloader.IsDone; i++)
            {
                downloader.Tick();
            }

            Assert.IsTrue(downloader.IsDone, "下载应在限定帧数内结束：" + downloader.Error);
            Assert.AreEqual(2, downloader.Tasks.Count);

            int archived = downloader.ArchiveCompleted();

            Assert.AreEqual(2, archived);
            Assert.AreEqual(0, downloader.Tasks.Count, "任务表应为空");
            Assert.AreEqual(2, downloader.Statistics.TotalCount, "统计必须保留历史");
        }
    }
}
