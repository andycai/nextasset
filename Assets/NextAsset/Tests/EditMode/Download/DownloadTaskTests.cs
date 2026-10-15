using System;
using NextAsset.Download;
using NUnit.Framework;

namespace NextAsset.Download.Tests
{
    [TestFixture]
    public class DownloadTaskTests
    {
        private static byte[] Content(int length)
        {
            var data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = (byte)((i * 7) % 251);
            }

            return data;
        }

        private static DownloadTask NewTask(
            string bundleName,
            byte[] content,
            string fileHash,
            long fileSize,
            DownloadSettings settings,
            IDownloadBackend backend,
            MemoryFileAccess writable,
            Func<double> clock,
            int priority = 0)
        {
            var request = new DownloadRequest(bundleName, "http://test/" + bundleName, fileHash, fileSize);
            return new DownloadTask(request, settings, backend, writable, clock, priority);
        }

        private static DownloadSettings FastSettings(int retries = 3)
        {
            return new DownloadSettings(
                totalConcurrency: 1,
                vipReservedSlots: 0,
                maxStartsPerFrame: 1,
                maxRetries: retries,
                backoffSeconds: new double[] { 0, 0, 0 });
        }

        private static void Drive(DownloadScheduler scheduler, DownloadTask task, int maxTicks = 400)
        {
            for (int i = 0; i < maxTicks && !task.IsTerminal; i++)
            {
                scheduler.Tick();
            }
        }

        // AC-8 / REQ-6 与 AC-9 / REQ-7：同一包只产生一个任务；有效优先级取请求者最大值，释放后回落。
        [Test]
        public void AC8_AC9_TaskIsUnique_AndRequesterPriorityPropagates()
        {
            double now = 0;
            byte[] content = Content(16);
            var settings = FastSettings();
            var backend = new FakeDownloadBackend(content, bytesPerStep: 16);
            var writable = new MemoryFileAccess();
            var registry = new DownloadTaskRegistry(settings, backend, writable, () => now);
            var request = new DownloadRequest("pkg", "http://test/pkg", DownloadHash.Compute(content), content.Length);

            DownloadTask first = registry.Acquire(request, "user-a", 100);
            DownloadTask second = registry.Acquire(request, "user-b", 500);

            Assert.AreSame(first, second, "同一包只允许一个任务");
            Assert.AreEqual(1, registry.Tasks.Count);
            Assert.AreEqual(2, first.RequesterCount);
            Assert.AreEqual(500, first.EffectivePriority, "有效优先级取请求者最大值");

            Assert.IsTrue(registry.Release("pkg", "user-b"));
            Assert.AreEqual(1, first.RequesterCount);
            Assert.AreEqual(100, first.EffectivePriority, "释放高优先级请求者后回落到剩余最大值");
            Assert.IsFalse(first.IsTerminal);

            Assert.IsTrue(registry.Release("pkg", "user-a"));
            Assert.IsTrue(first.IsTerminal, "请求者归零后任务被取消");
            Assert.AreEqual(EDownloadTaskState.Cancelled, first.State);
        }

        // AC-12 / REQ-10：中断后重试从已下载字节位置继续，请求携带的起点等于已下载字节数。
        [Test]
        public void AC12_Retry_ResumesFromDownloadedOffset()
        {
            double now = 0;
            byte[] content = Content(10);
            var settings = FastSettings();
            var backend = new FakeDownloadBackend(content, bytesPerStep: 2)
            {
                FailuresRemaining = 1,
                FailureAtBytes = 4,
            };
            var writable = new MemoryFileAccess();
            var statistics = new DownloadStatistics();
            var scheduler = new DownloadScheduler(settings, () => now, statistics);
            DownloadTask task = NewTask("pkg", content, DownloadHash.Compute(content), content.Length, settings, backend, writable, () => now);
            scheduler.Submit(task);

            Drive(scheduler, task);

            Assert.AreEqual(EDownloadTaskState.Succeeded, task.State, task.Error);
            CollectionAssert.AreEqual(new long[] { 0, 4 }, backend.RequestedOffsets, "第二次请求起点应等于中断时的已下载字节数");
            CollectionAssert.AreEqual(content, writable.ReadAllBytes("pkg").Value);
            Assert.AreEqual(1, statistics.CompletedCount);
        }

        // AC-18：存在残留临时文件时不作为续传依据，重新下载从零开始且不拼接。
        [Test]
        public void AC18_StaleTempFile_IsIgnored()
        {
            double now = 0;
            byte[] content = Content(10);
            var settings = FastSettings();
            var backend = new FakeDownloadBackend(content, bytesPerStep: 10);
            var writable = new MemoryFileAccess();
            writable.Seed("pkg.downloading", new byte[] { 9, 9, 9, 9, 9, 9 });
            var scheduler = new DownloadScheduler(settings, () => now);
            DownloadTask task = NewTask("pkg", content, DownloadHash.Compute(content), content.Length, settings, backend, writable, () => now);
            scheduler.Submit(task);

            Drive(scheduler, task);

            Assert.AreEqual(EDownloadTaskState.Succeeded, task.State, task.Error);
            Assert.AreEqual(0L, backend.RequestedOffsets[0], "首次请求必须从零开始，不读取残留临时文件");
            CollectionAssert.AreEqual(content, writable.ReadAllBytes("pkg").Value, "不得把残留内容与新内容拼接");
            Assert.IsFalse(writable.Exists("pkg.downloading"), "完成后临时文件应被清理");
        }

        // AC-13 / REQ-9：重试次数达到上限后进入失败清单且不再重试。
        [Test]
        public void AC13_RetryExhaustion_FailsAndStops()
        {
            double now = 0;
            byte[] content = Content(10);
            var settings = FastSettings(retries: 3);
            var backend = new FakeDownloadBackend(content, bytesPerStep: 2)
            {
                FailuresRemaining = 100,
                FailureAtBytes = 2,
            };
            var writable = new MemoryFileAccess();
            var statistics = new DownloadStatistics();
            var scheduler = new DownloadScheduler(settings, () => now, statistics);
            DownloadTask task = NewTask("pkg", content, DownloadHash.Compute(content), content.Length, settings, backend, writable, () => now);
            scheduler.Submit(task);

            Drive(scheduler, task);

            Assert.AreEqual(EDownloadTaskState.Failed, task.State);
            Assert.IsNotEmpty(task.Error);
            Assert.AreEqual(4, backend.RequestCount, "初始请求加 3 次重试后不再发起请求");
            Assert.IsFalse(writable.Exists("pkg"));
            Assert.IsFalse(writable.Exists("pkg.downloading"), "失败后不留临时文件");
            Assert.AreEqual(1, statistics.FailedCount);
            CollectionAssert.Contains(statistics.FailedBundles, "pkg");

            int after = backend.RequestCount;
            for (int i = 0; i < 20; i++)
            {
                scheduler.Tick();
            }

            Assert.AreEqual(after, backend.RequestCount, "失败后不得再重试");
        }

        // AC-10 / REQ-8：暂停后不再传输，恢复后继续并最终完成。
        [Test]
        public void AC10_Pause_StopsTransfer_ResumeCompletes()
        {
            double now = 0;
            byte[] content = Content(10);
            var settings = FastSettings();
            var backend = new FakeDownloadBackend(content, bytesPerStep: 1);
            var writable = new MemoryFileAccess();
            var scheduler = new DownloadScheduler(settings, () => now);
            DownloadTask task = NewTask("pkg", content, DownloadHash.Compute(content), content.Length, settings, backend, writable, () => now);
            scheduler.Submit(task);

            while (task.DownloadedBytes < 3 && !task.IsTerminal)
            {
                scheduler.Tick();
            }

            Assert.AreEqual(EDownloadTaskState.Transferring, task.State);
            long pausedAt = task.DownloadedBytes;
            Assert.GreaterOrEqual(pausedAt, 3L);

            Assert.IsTrue(scheduler.Pause(task));
            Assert.AreEqual(EDownloadTaskState.Paused, task.State);
            for (int i = 0; i < 10; i++)
            {
                scheduler.Tick();
            }

            Assert.AreEqual(pausedAt, task.DownloadedBytes, "暂停后不得继续传输新数据");
            Assert.AreEqual(EDownloadTaskState.Paused, task.State);

            Assert.IsTrue(scheduler.Resume(task));
            Drive(scheduler, task);

            Assert.AreEqual(EDownloadTaskState.Succeeded, task.State, task.Error);
            CollectionAssert.AreEqual(content, writable.ReadAllBytes("pkg").Value);
        }

        // AC-11 / REQ-8：取消后停止传输且不残留文件，后续重新下载不受影响。
        [Test]
        public void AC11_Cancel_TerminatesAndCleansArtifacts()
        {
            double now = 0;
            byte[] content = Content(10);
            var settings = FastSettings();
            var backend = new FakeDownloadBackend(content, bytesPerStep: 1);
            var writable = new MemoryFileAccess();
            var scheduler = new DownloadScheduler(settings, () => now);
            DownloadTask task = NewTask("pkg", content, DownloadHash.Compute(content), content.Length, settings, backend, writable, () => now);
            scheduler.Submit(task);

            while (task.DownloadedBytes < 3 && !task.IsTerminal)
            {
                scheduler.Tick();
            }

            Assert.IsTrue(scheduler.Cancel(task));
            Assert.AreEqual(EDownloadTaskState.Cancelled, task.State);
            Assert.IsFalse(writable.Exists("pkg"), "取消后目标位置不残留该文件");
            Assert.IsFalse(writable.Exists("pkg.downloading"), "取消后清理未完成产物");

            var retryBackend = new FakeDownloadBackend(content, bytesPerStep: 10);
            var retryScheduler = new DownloadScheduler(settings, () => now);
            DownloadTask redownload = NewTask("pkg", content, DownloadHash.Compute(content), content.Length, settings, retryBackend, writable, () => now);
            retryScheduler.Submit(redownload);
            Drive(retryScheduler, redownload);

            Assert.AreEqual(EDownloadTaskState.Succeeded, redownload.State, redownload.Error);
            CollectionAssert.AreEqual(content, writable.ReadAllBytes("pkg").Value);
        }

        // AC-14 / REQ-11：内容哈希不符判定失败且不标记完成。
        [Test]
        public void AC14_HashMismatch_FailsAndIsNotCompleted()
        {
            double now = 0;
            byte[] content = Content(10);
            var settings = FastSettings();
            var backend = new FakeDownloadBackend(content, bytesPerStep: 10);
            var writable = new MemoryFileAccess();
            var statistics = new DownloadStatistics();
            var scheduler = new DownloadScheduler(settings, () => now, statistics);
            DownloadTask task = NewTask("pkg", content, "ffffffff", content.Length, settings, backend, writable, () => now);
            scheduler.Submit(task);

            Drive(scheduler, task);

            Assert.AreEqual(EDownloadTaskState.Failed, task.State);
            StringAssert.Contains("哈希", task.Error);
            Assert.IsFalse(writable.Exists("pkg"), "哈希不符的文件不得落地");
            Assert.IsFalse(writable.Exists("pkg.downloading"), "哈希不符时删除临时文件");
            Assert.AreEqual(0, statistics.CompletedCount);
            Assert.AreEqual(1, statistics.FailedCount);
        }

        // AC-14 / REQ-11：文件大小不符同样判定失败，且先于哈希校验。
        [Test]
        public void AC14_SizeMismatch_Fails()
        {
            double now = 0;
            byte[] content = Content(10);
            var settings = FastSettings();
            var backend = new FakeDownloadBackend(content, bytesPerStep: 10);
            var writable = new MemoryFileAccess();
            var scheduler = new DownloadScheduler(settings, () => now);
            DownloadTask task = NewTask("pkg", content, DownloadHash.Compute(content), content.Length + 5, settings, backend, writable, () => now);
            scheduler.Submit(task);

            Drive(scheduler, task);

            Assert.AreEqual(EDownloadTaskState.Failed, task.State);
            StringAssert.Contains("大小", task.Error);
            Assert.IsFalse(writable.Exists("pkg"));
        }

        // AC-15 / REQ-12：总量、已完成量与进度随传输单调推进；失败文件进入失败清单且不计入已完成。
        [Test]
        public void AC15_Statistics_TrackProgressAndFailures()
        {
            double now = 0;
            byte[] first = Content(10);
            byte[] second = Content(20);
            var settings = FastSettings();
            var backend = new FakeDownloadBackend(url => url.EndsWith("/a") ? first : second, bytesPerStep: 1);
            var writable = new MemoryFileAccess();
            var statistics = new DownloadStatistics();
            var scheduler = new DownloadScheduler(settings, () => now, statistics);
            DownloadTask taskA = NewTask("a", first, DownloadHash.Compute(first), first.Length, settings, backend, writable, () => now);
            DownloadTask taskB = NewTask("b", second, DownloadHash.Compute(second), second.Length, settings, backend, writable, () => now);
            scheduler.Submit(taskA);
            scheduler.Submit(taskB);

            float last = -1f;
            for (int i = 0; i < 400 && !(taskA.IsTerminal && taskB.IsTerminal); i++)
            {
                scheduler.Tick();
                float progress = statistics.Progress;
                Assert.LessOrEqual(last, progress + 1e-6f, "进度必须单调不减");
                last = progress;
            }

            Assert.AreEqual(2, statistics.TotalCount);
            Assert.AreEqual(2, statistics.CompletedCount);
            Assert.AreEqual(0, statistics.FailedCount);
            Assert.AreEqual(30L, statistics.TotalBytes);
            Assert.AreEqual(30L, statistics.CompletedBytes);
            Assert.AreEqual(1f, statistics.Progress, 1e-6f);

            var badBackend = new FakeDownloadBackend(first, bytesPerStep: 10);
            DownloadTask bad = NewTask("bad", first, "ffffffff", first.Length, settings, badBackend, writable, () => now);
            scheduler.Submit(bad);
            Drive(scheduler, bad);

            Assert.AreEqual(EDownloadTaskState.Failed, bad.State);
            Assert.AreEqual(2, statistics.CompletedCount, "失败文件不计入已完成");
            Assert.AreEqual(1, statistics.FailedCount);
            CollectionAssert.Contains(statistics.FailedBundles, "bad");
        }

        /// <summary>报告超出已收内容的服务端起始偏移，用于模拟服务端偏移异常。</summary>
        private sealed class OffsetGapBackend : IDownloadBackend
        {
            private readonly byte[] m_Data;

            public OffsetGapBackend(byte[] data)
            {
                m_Data = data;
            }

            public bool TryStart(string url, long startOffset, out string requestId, out string error)
            {
                requestId = "gap";
                error = string.Empty;
                return true;
            }

            public bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error)
            {
                error = string.Empty;
                progress = DownloadBackendProgress.Completed(m_Data, m_Data.Length + 4L, m_Data.Length + 8L);
                return true;
            }

            public bool TryCancel(string requestId, out string error)
            {
                error = string.Empty;
                return true;
            }
        }

        // 服务端起始偏移超出已收内容时判定失败，不得用零填充合成内容。
        [Test]
        public void OffsetGap_FailsInsteadOfZeroFilling()
        {
            double now = 0;
            byte[] content = Content(8);
            DownloadSettings settings = FastSettings(retries: 0);
            var writable = new MemoryFileAccess();
            var scheduler = new DownloadScheduler(settings, () => now);
            var backend = new OffsetGapBackend(new byte[] { 1, 2, 3, 4 });
            DownloadTask task = NewTask("gap", content, DownloadHash.Compute(content), content.Length,
                settings, backend, writable, () => now);
            scheduler.Submit(task);

            Drive(scheduler, task);

            Assert.AreEqual(EDownloadTaskState.Failed, task.State, task.Error);
            StringAssert.Contains("偏移", task.Error);
            Assert.IsFalse(writable.Exists("gap"), "偏移异常时不得落地任何内容");
        }
    }
}
