using System;
using System.Collections.Generic;
using NextAsset.Download;
using NUnit.Framework;

namespace NextAsset.Download.Tests
{
    /// <summary>
    /// 超时与停滞看门狗：连接半开时任务必须有界失败，而不是永久停在传输中。
    /// 用例用可控时钟推进，不依赖真实等待。
    /// </summary>
    [TestFixture]
    public class DownloadWatchdogTests
    {
        private static DownloadSettings Settings(double stall, int retries = 3)
        {
            return new DownloadSettings(
                totalConcurrency: 1,
                vipReservedSlots: 0,
                maxStartsPerFrame: 1,
                maxRetries: retries,
                backoffSeconds: new double[] { 0, 0, 0 },
                stallTimeoutSeconds: stall);
        }

        // 连接卡死：连续无新字节超过阈值即判失败，且任务不再占用调度槽位。
        [Test]
        public void HangingConnection_FailsWithinStallTimeout()
        {
            double now = 0;
            var backend = new HangingDownloadBackend();
            var writable = new MemoryFileAccess();
            var settings = Settings(stall: 5, retries: 0);
            var request = new DownloadRequest("bundle-hang", "http://test/bundle-hang", "hash", 1024);
            var task = new DownloadTask(request, settings, backend, writable, () => now);

            task.StartTransfer();
            Assert.AreEqual(EDownloadTaskState.Transferring, task.State);

            // 阈值内不判失败。
            for (int i = 0; i < 4; i++)
            {
                now += 1;
                task.Step();
            }

            Assert.AreEqual(EDownloadTaskState.Transferring, task.State, "阈值内不得判定停滞");

            now += 2;
            task.Step();
            Assert.AreEqual(EDownloadTaskState.Failed, task.State, "超过停滞阈值必须判失败");
            StringAssert.Contains("停滞", task.Error);
            Assert.GreaterOrEqual(backend.CancelCount, 1, "判定停滞时必须取消在途请求");
        }

        // 有进展就不算停滞：慢速但持续推进的下载不得被误杀（大包在弱网下本来就可能下很久）。
        [Test]
        public void SlowButProgressingTransfer_IsNotTreatedAsStalled()
        {
            double now = 0;
            var content = new byte[64];
            var backend = new FakeDownloadBackend(content, bytesPerStep: 1, supportsRange: true);
            var writable = new MemoryFileAccess();
            var settings = Settings(stall: 5, retries: 0);
            var request = new DownloadRequest("bundle-slow", "http://test/bundle-slow", DownloadHash.Compute(content), content.Length);
            var task = new DownloadTask(request, settings, backend, writable, () => now);

            task.StartTransfer();
            for (int i = 0; i < 200 && !task.IsTerminal; i++)
            {
                // 每轮推进 10 秒（远超停滞阈值），但每轮都收到 1 字节：不应被判停滞。
                now += 10;
                task.Step();
                if (task.IsTerminal)
                {
                    break;
                }
            }

            Assert.AreEqual(EDownloadTaskState.Succeeded, task.State,
                "只要持续有字节进展就不算停滞：" + task.Error);
        }

        // 停滞后的重试仍受既有上限约束：次数用尽才终态失败，且每次都会重新发起请求。
        [Test]
        public void HangingConnection_RetriesAreBounded()
        {
            double now = 0;
            var backend = new HangingDownloadBackend();
            var writable = new MemoryFileAccess();
            var settings = Settings(stall: 2, retries: 2);
            var request = new DownloadRequest("bundle-retry", "http://test/bundle-retry", "hash", 128);
            var task = new DownloadTask(request, settings, backend, writable, () => now);

            for (int i = 0; i < 40 && !task.IsTerminal; i++)
            {
                now += 1;
                task.Step();
                if (task.State == EDownloadTaskState.Waiting)
                {
                    task.StartTransfer();
                }
            }

            Assert.AreEqual(EDownloadTaskState.Failed, task.State);
            Assert.AreEqual(3, backend.StartCount, "首次 + 2 次重试应恰好发起 3 次请求");
        }

        // 无超时配置时保持旧行为：不会凭空失败。
        [Test]
        public void ZeroThresholds_DisableWatchdog()
        {
            double now = 0;
            var backend = new HangingDownloadBackend();
            var writable = new MemoryFileAccess();
            var settings = Settings(stall: 0, retries: 0);
            var request = new DownloadRequest("bundle-forever", "http://test/bundle-forever", "hash", 128);
            var task = new DownloadTask(request, settings, backend, writable, () => now);

            task.StartTransfer();
            for (int i = 0; i < 100; i++)
            {
                now += 100;
                task.Step();
            }

            Assert.AreEqual(EDownloadTaskState.Transferring, task.State, "阈值为 0 表示不设限，保持旧行为");
        }

        // 版本与清单请求同样要有界：传输层失败后按退避重试，次数用尽才失败。
        [Test]
        public void RemoteRequest_RetriesTransportFailureThenFails()
        {
            double now = 0;
            var backend = new FlakyStartBackend(new byte[] { 1, 2, 3 }, failures: 10, () => now);
            var service = new RemoteService("http://test", "core");
            var operation = new RemoteVersionOperation(service, backend, maxRetries: 2, stallTimeoutSeconds: 5, timeProvider: () => now);

            operation.Begin();
            for (int i = 0; i < 40 && !operation.IsDone; i++)
            {
                now += 1;
                operation.Tick();
            }

            Assert.IsTrue(operation.IsFailed, "重试次数用尽后必须失败");
            Assert.AreEqual(3, backend.StartCount, "首次 + 2 次重试");
            StringAssert.Contains("重试", operation.Error);
        }

        // 抖动一次后成功：重试不是摆设，恢复后操作应成功。
        [Test]
        public void RemoteRequest_SucceedsAfterTransientFailure()
        {
            double now = 0;
            var backend = new FlakyStartBackend(new byte[] { (byte)'1', (byte)'.', (byte)'0' }, failures: 1, () => now);
            var service = new RemoteService("http://test", "core");
            var operation = new RemoteVersionOperation(service, backend, maxRetries: 2, stallTimeoutSeconds: 5, timeProvider: () => now);

            operation.Begin();
            for (int i = 0; i < 40 && !operation.IsDone; i++)
            {
                now += 1;
                operation.Tick();
            }

            Assert.IsTrue(operation.IsSucceeded, operation.Error);
            Assert.AreEqual("1.0", operation.Version);
            Assert.AreEqual(2, backend.StartCount);
        }
    }
}
