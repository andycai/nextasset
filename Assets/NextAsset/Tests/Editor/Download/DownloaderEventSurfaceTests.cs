using System;
using System.Collections.Generic;
using NextAsset.FileAccess;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Download.Tests
{
    /// <summary>
    /// 下载器的对外完成通知面。
    /// <para>
    /// 封装层按事件消费下载（进度变化、失败、完成），并需要「总下载个数」用于更新界面。
    /// 缺这些成员时封装层只能每帧轮询，且拿不到条目数——它的 DownloaderTests 就是这么断言的。
    /// </para>
    /// </summary>
    public sealed class DownloaderEventSurfaceTests
    {
        private static PackageManifest Manifest()
        {
            var assets = new[]
            {
                new AssetEntry("ui/a", 0, "a.prefab", new int[0]),
                new AssetEntry("ui/b", 1, "b.prefab", new int[0]),
            };
            var bundles = new[]
            {
                new BundleEntry("bundle-a", string.Empty, 0u, 100L, new[] { "ui/a" }, new[] { "base" }),
                new BundleEntry("bundle-b", string.Empty, 0u, 100L, new[] { "ui/b" }, new[] { "base" }),
            };
            return new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets, bundles);
        }

        private static DownloaderOperation Create(byte[] payload, IFileAccess local = null)
        {
            var settings = new DownloadSettings(
                totalConcurrency: 2, vipReservedSlots: 0, maxStartsPerFrame: 2);
            return DownloaderOperation.FromTags(
                Manifest(), new[] { "base" }, new RemoteService("http://test", "core"),
                settings, new FakeDownloadBackend(payload), local ?? new MemoryFileAccess());
        }

        private static void Drive(DownloaderOperation operation, int frames = 40)
        {
            for (int i = 0; i < frames && !operation.IsDone; i++)
            {
                operation.Tick();
            }
        }

        // 总下载个数必须与任务数一致：更新界面靠它算「还差几个」。
        [Test]
        public void TotalDownloadCount_MatchesTaskCount()
        {
            DownloaderOperation operation = Create(new byte[100]);

            Assert.AreEqual(2, operation.TotalDownloadCount);
            Assert.AreEqual(operation.Tasks.Count, operation.TotalDownloadCount);
        }

        // 成功完成时必须触发完成通知，且进度到达 1。
        [Test]
        public void Success_RaisesProgressAndCompleted()
        {
            DownloaderOperation operation = Create(new byte[100]);
            var progress = new List<float>();
            bool completed = false;
            operation.ProgressChanged += progress.Add;
            operation.Completed += () => completed = true;

            operation.Begin();
            Drive(operation);

            Assert.IsTrue(operation.IsSucceeded, operation.Error);
            Assert.IsTrue(completed, "成功完成必须触发完成通知");
            Assert.GreaterOrEqual(progress.Count, 1, "应至少上报一次进度");
            Assert.AreEqual(1f, operation.Progress, 0.001f);
        }

        // 失败时必须触发失败通知并带上原因，而不是只把状态改成 Failed。
        [Test]
        public void Failure_RaisesErrorWithReason()
        {
            var backend = new AlwaysFailingBackend();
            var settings = new DownloadSettings(
                totalConcurrency: 1, vipReservedSlots: 0, maxStartsPerFrame: 1,
                maxRetries: 0, backoffSeconds: new double[] { 0 });
            DownloaderOperation operation = DownloaderOperation.FromTags(
                Manifest(), new[] { "base" }, new RemoteService("http://test", "core"),
                settings, backend, new MemoryFileAccess());

            string reported = null;
            operation.ErrorReported += error => reported = error;

            operation.Begin();
            for (int i = 0; i < 200 && !operation.IsDone; i++)
            {
                operation.Tick();
            }

            Assert.IsTrue(operation.IsFailed, "后端持续失败时下载器应失败");
            Assert.IsFalse(string.IsNullOrEmpty(reported), "失败必须带原因上报");
        }

        // 进度只升不降：调用方据此画进度条，回退会让界面抖动。
        [Test]
        public void Progress_DoesNotGoBackwards()
        {
            DownloaderOperation operation = Create(new byte[100]);
            var progress = new List<float>();
            operation.ProgressChanged += progress.Add;

            operation.Begin();
            Drive(operation);

            for (int i = 1; i < progress.Count; i++)
            {
                Assert.GreaterOrEqual(progress[i], progress[i - 1], "上报的进度不得回退，index=" + i);
            }
        }

        /// <summary>永不成功的后端：用来把失败路径逼出来。</summary>
        private sealed class AlwaysFailingBackend : IDownloadBackend
        {
            public bool TryStart(string url, long startOffset, out string requestId, out string error)
            {
                requestId = Guid.NewGuid().ToString("N");
                error = string.Empty;
                return true;
            }

            public bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error)
            {
                progress = DownloadBackendProgress.Failed("network down", 0L, 100L, Array.Empty<byte>());
                error = string.Empty;
                return true;
            }

            public bool TryCancel(string requestId, out string error)
            {
                error = string.Empty;
                return true;
            }
        }
    }
}
