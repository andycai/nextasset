using System;
using System.Collections.Generic;
using NextAsset.Download;
using NextAsset.FileAccess;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Download.Tests
{
    /// <summary>
    /// 增量下载计划：本地已有的包不再重下，并给出准确的「还差多少字节」。
    /// 这是更新流量与更新时长的直接来源，必须有可判定的断言。
    /// </summary>
    [TestFixture]
    public class DownloadPlanTests
    {
        private static PackageManifest Manifest()
        {
            var assets = new[]
            {
                new AssetEntry("ui/a", 0, "a.prefab", new int[0]),
                new AssetEntry("ui/b", 1, "b.prefab", new int[] { 2 }),
                new AssetEntry("ui/c", 2, "c.prefab", new int[0]),
            };
            var bundles = new[]
            {
                new BundleEntry("bundle-a", "h", 1u, 100L, new[] { "ui/a" }, new[] { "base" }),
                new BundleEntry("bundle-b", "h", 2u, 200L, new[] { "ui/b" }, new[] { "base" }),
                new BundleEntry("bundle-c", "h", 3u, 300L, new[] { "ui/c" }, new[] { "extra" }),
            };
            return new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets, bundles);
        }

        // 本地已有且大小一致的包被跳过；只留下缺失与大小不符的条目。
        [Test]
        public void Plan_SkipsUpToDateEntries()
        {
            var local = new MemoryFileAccess();
            local.Seed("bundle-a", new byte[100]);
            local.Seed("bundle-b", new byte[50]);

            IReadOnlyList<DownloadPlanEntry> plan = DownloadPlan.ForTags(Manifest(), new[] { "base" }, local);

            Assert.AreEqual(1, plan.Count, "只有大小不符的 bundle-b 需要下载");
            Assert.AreEqual("bundle-b", plan[0].Bundle.BundleName);
            Assert.AreEqual(EDownloadPlanReason.SizeMismatch, plan[0].Reason);
            Assert.AreEqual(150L, plan[0].Size, "差值应为清单大小减去本地大小");
        }

        // 强制全量：无视本地状况，全部重下。
        [Test]
        public void Plan_ForceAll_ReturnsEveryEntry()
        {
            var local = new MemoryFileAccess();
            local.Seed("bundle-a", new byte[100]);

            IReadOnlyList<DownloadPlanEntry> plan = DownloadPlan.ForTags(Manifest(), new[] { "base" }, local, forceAll: true);

            Assert.AreEqual(2, plan.Count);
            Assert.AreEqual(EDownloadPlanReason.Forced, plan[0].Reason);
            Assert.AreEqual(300L, DownloadPlan.TotalSize(plan));
        }

        // 依赖闭包一并计入：b 依赖 c，按地址取计划时两者都要出现。
        [Test]
        public void Plan_AssetAddresses_IncludeDependencies()
        {
            var local = new MemoryFileAccess();
            local.Seed("bundle-c", new byte[300]);

            IReadOnlyList<DownloadPlanEntry> plan = DownloadPlan.ForAssetAddresses(Manifest(), new[] { "ui/b" }, local);

            Assert.AreEqual(1, plan.Count, "c 已就绪，只剩 b");
            Assert.AreEqual("bundle-b", plan[0].Bundle.BundleName);
            Assert.AreEqual(200L, DownloadPlan.TotalSize(plan));
        }

        // 下载器打开 skipUpToDate 后，任务数等于差异条目数，并暴露总字节与跳过数。
        [Test]
        public void Downloader_SkipUpToDate_CreatesOnlyMissingTasks()
        {
            var local = new MemoryFileAccess();
            local.Seed("bundle-a", new byte[100]);
            var backend = new FakeDownloadBackend(new byte[10]);
            var service = new RemoteService("http://test", "core");
            var settings = new DownloadSettings(totalConcurrency: 2, vipReservedSlots: 0, maxStartsPerFrame: 2);

            DownloaderOperation operation = DownloaderOperation.FromTags(
                Manifest(), new[] { "base" }, service, settings, backend, local,
                skipUpToDate: true);

            Assert.AreEqual(1, operation.Tasks.Count, "只应为缺失/不符的包建任务");
            Assert.AreEqual(1, operation.SkippedCount);
            Assert.AreEqual(200L, operation.TotalDownloadBytes);
        }

        // 默认（不打开开关）保持旧语义：全部条目都建任务，避免调用方被动改变行为。
        [Test]
        public void Downloader_Default_StillDownloadsEverything()
        {
            var local = new MemoryFileAccess();
            local.Seed("bundle-a", new byte[100]);
            var backend = new FakeDownloadBackend(new byte[10]);
            var service = new RemoteService("http://test", "core");
            var settings = new DownloadSettings(totalConcurrency: 2, vipReservedSlots: 0, maxStartsPerFrame: 2);

            DownloaderOperation operation = DownloaderOperation.FromTags(
                Manifest(), new[] { "base" }, service, settings, backend, local);

            Assert.AreEqual(2, operation.Tasks.Count);
            Assert.AreEqual(0, operation.SkippedCount);
            Assert.AreEqual(300L, operation.TotalDownloadBytes);
        }

        // 清单没记大小（旧产物）时不能跳过：宁可就地重下，也不要漏包。
        [Test]
        public void Plan_UnknownSize_IsTreatedAsMissing()
        {
            var assets = new[] { new AssetEntry("ui/a", 0, "a.prefab", new int[0]) };
            var bundles = new[] { new BundleEntry("bundle-a", "h", 1u, 0L, new[] { "ui/a" }, new[] { "base" }) };
            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets, bundles);

            var local = new MemoryFileAccess();
            local.Seed("bundle-a", new byte[100]);

            IReadOnlyList<DownloadPlanEntry> plan = DownloadPlan.ForTags(manifest, new[] { "base" }, local);
            Assert.AreEqual(1, plan.Count, "大小未知时必须按需要下载处理");
            Assert.AreEqual(EDownloadPlanReason.Missing, plan[0].Reason);
        }
    }
}
