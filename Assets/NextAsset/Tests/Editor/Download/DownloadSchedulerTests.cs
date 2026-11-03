using System;
using NextAsset.Download;
using NUnit.Framework;

namespace NextAsset.Download.Tests
{
    [TestFixture]
    public class DownloadSchedulerTests
    {
        private static byte[] Content(int length)
        {
            var data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = (byte)(i % 251);
            }

            return data;
        }

        private static DownloadTask NewTask(
            string name,
            DownloadSettings settings,
            IDownloadBackend backend,
            MemoryFileAccess writable,
            Func<double> clock,
            int priority = 0,
            long size = 2000)
        {
            var request = new DownloadRequest(name, "http://test/" + name, "hash", size);
            return new DownloadTask(request, settings, backend, writable, clock, priority);
        }

        // T-01 DoD / REQ-4 / REQ-5 / REQ-9：默认构造实例等于设计声明的默认值。
        [Test]
        public void Defaults_MatchDesign()
        {
            DownloadSettings settings = DownloadSettings.Default;
            Assert.AreEqual(8, settings.TotalConcurrency);
            Assert.AreEqual(2, settings.VipReservedSlots);
            Assert.AreEqual(4, settings.MaxStartsPerFrame);
            Assert.AreEqual(3, settings.MaxRetries);
            CollectionAssert.AreEqual(new[] { 1.0, 2.0, 4.0 }, settings.BackoffSeconds);
            Assert.AreEqual(5.0, settings.AgingIntervalSeconds);
            Assert.AreEqual(6, settings.NormalConcurrency);
            Assert.IsNotNull(settings.HashProvider);
            Assert.AreEqual("00000000", settings.HashProvider(new byte[0]));
        }

        // AC-1 / REQ-1：提交远多于并发上限的任务时，传输中数量始终不超过总并发（8）。
        [Test]
        public void AC1_TotalConcurrency_IsNeverExceeded()
        {
            double now = 0;
            var settings = new DownloadSettings(totalConcurrency: 8, vipReservedSlots: 2, maxStartsPerFrame: 4);
            var backend = new FakeDownloadBackend(Content(4000), bytesPerStep: 1);
            var writable = new MemoryFileAccess();
            var scheduler = new DownloadScheduler(settings, () => now);

            for (int i = 0; i < 20; i++)
            {
                scheduler.Submit(NewTask("bundle-" + i.ToString("D2"), settings, backend, writable, () => now));
            }

            int maxRunning = 0;
            for (int tick = 0; tick < 60; tick++)
            {
                now += 0.1;
                scheduler.Tick();
                Assert.LessOrEqual(scheduler.RunningCount, 8, "传输中数量不得超过总并发");
                maxRunning = Math.Max(maxRunning, scheduler.RunningCount);
            }

            Assert.Greater(maxRunning, 0, "调度器必须真的启动任务");
            Assert.AreEqual(20, scheduler.Tasks.Count);
        }

        // AC-2 / REQ-2：单帧新启动数量不超过每帧上限 4。
        [Test]
        public void AC2_PerFrameStartLimit_IsHonored()
        {
            double now = 0;
            var settings = new DownloadSettings(totalConcurrency: 8, vipReservedSlots: 2, maxStartsPerFrame: 4);
            var backend = new FakeDownloadBackend(Content(4000), bytesPerStep: 1);
            var writable = new MemoryFileAccess();
            var scheduler = new DownloadScheduler(settings, () => now);

            for (int i = 0; i < 20; i++)
            {
                scheduler.Submit(NewTask("bundle-" + i, settings, backend, writable, () => now));
            }

            scheduler.Tick();
            Assert.AreEqual(4, scheduler.RunningCount, "单帧最多启动 4 个任务");
        }

        // AC-3 / REQ-3：槽位紧张时高优先级任务先被启动。
        [Test]
        public void AC3_HigherPriority_StartsFirst()
        {
            double now = 0;
            var settings = new DownloadSettings(totalConcurrency: 1, vipReservedSlots: 0, maxStartsPerFrame: 2);
            var backend = new FakeDownloadBackend(Content(4000), bytesPerStep: 1);
            var writable = new MemoryFileAccess();
            var scheduler = new DownloadScheduler(settings, () => now);

            DownloadTask low = NewTask("low", settings, backend, writable, () => now, priority: 0);
            DownloadTask high = NewTask("high", settings, backend, writable, () => now, priority: 500);
            scheduler.Submit(low);
            scheduler.Submit(high);

            scheduler.Tick();

            Assert.AreEqual(EDownloadTaskState.Transferring, high.State, "高优先级任务应先启动");
            Assert.AreEqual(EDownloadTaskState.Waiting, low.State, "低优先级任务应继续等待");
        }

        // AC-4 / REQ-4：总并发 8、VIP 预留 2 下，传输中的普通任务不超过 6。
        [Test]
        public void AC4_NormalLaneConcurrency_IsCappedAtSix()
        {
            double now = 0;
            var settings = new DownloadSettings(totalConcurrency: 8, vipReservedSlots: 2, maxStartsPerFrame: 8);
            var backend = new FakeDownloadBackend(Content(4000), bytesPerStep: 1);
            var writable = new MemoryFileAccess();
            var scheduler = new DownloadScheduler(settings, () => now);

            for (int i = 0; i < 20; i++)
            {
                scheduler.Submit(NewTask("normal-" + i, settings, backend, writable, () => now));
            }

            int maxNormal = 0;
            for (int tick = 0; tick < 40; tick++)
            {
                now += 0.1;
                scheduler.Tick();
                Assert.LessOrEqual(scheduler.RunningNormalCount, 6, "普通任务不得超过普通槽位上限");
                maxNormal = Math.Max(maxNormal, scheduler.RunningNormalCount);
            }

            Assert.AreEqual(6, maxNormal, "普通任务应填满普通槽位而不再多");
        }

        // AC-5 / REQ-4：6 个普通任务在传输时，关键优先级任务无需等待即可启动。
        [Test]
        public void AC5_CriticalTask_StartsWithoutWaitingForNormals()
        {
            double now = 0;
            var settings = new DownloadSettings(totalConcurrency: 8, vipReservedSlots: 2, maxStartsPerFrame: 8);
            var backend = new FakeDownloadBackend(Content(4000), bytesPerStep: 1);
            var writable = new MemoryFileAccess();
            var scheduler = new DownloadScheduler(settings, () => now);

            for (int i = 0; i < 6; i++)
            {
                scheduler.Submit(NewTask("normal-" + i, settings, backend, writable, () => now));
            }

            scheduler.Tick();
            Assert.AreEqual(6, scheduler.RunningCount, "先填满普通槽位");

            DownloadTask critical = NewTask(
                "critical",
                settings,
                backend,
                writable,
                () => now,
                priority: DownloadSettings.CriticalPriority);
            scheduler.Submit(critical);
            scheduler.Tick();

            Assert.AreEqual(EDownloadTaskState.Transferring, critical.State, "关键任务应立即启动");
            Assert.AreEqual(7, scheduler.RunningCount, "关键任务占用 VIP 预留槽位");
            Assert.AreEqual(6, scheduler.RunningNormalCount);
        }

        // AC-6 / REQ-5：排队超过老化间隔的普通任务，启动顺序优先于此后加入的同类任务。
        [Test]
        public void AC6_AgedNormalTask_StartsBeforeNewerNormalTask()
        {
            double now = 0;
            var settings = new DownloadSettings(
                totalConcurrency: 1,
                vipReservedSlots: 0,
                maxStartsPerFrame: 1,
                agingIntervalSeconds: 1.0,
                agingBoostPerStep: 100,
                agingMaxBoost: 900);
            var backend = new FakeDownloadBackend(Content(4000), bytesPerStep: 1);
            var writable = new MemoryFileAccess();
            var scheduler = new DownloadScheduler(settings, () => now);

            DownloadTask older = NewTask("older", settings, backend, writable, () => now, priority: 0);
            scheduler.Submit(older);

            now = 1.5;
            DownloadTask newer = NewTask("newer", settings, backend, writable, () => now, priority: 0);
            scheduler.Submit(newer);

            scheduler.Tick();

            Assert.AreEqual(EDownloadTaskState.Transferring, older.State, "老化后的任务应先启动");
            Assert.AreEqual(EDownloadTaskState.Waiting, newer.State, "后加入的同类任务应等待");
        }

        // AC-7 / REQ-5：普通任务排队再久也不占用 VIP 预留槽位。
        [Test]
        public void AC7_NormalTasks_NeverUseReservedSlots()
        {
            double now = 0;
            var settings = new DownloadSettings(totalConcurrency: 8, vipReservedSlots: 2, maxStartsPerFrame: 8);
            var backend = new FakeDownloadBackend(Content(4000), bytesPerStep: 1);
            var writable = new MemoryFileAccess();
            var scheduler = new DownloadScheduler(settings, () => now);

            for (int i = 0; i < 6; i++)
            {
                scheduler.Submit(NewTask("normal-" + i, settings, backend, writable, () => now));
            }

            scheduler.Tick();
            Assert.AreEqual(6, scheduler.RunningNormalCount);

            for (int i = 6; i < 12; i++)
            {
                scheduler.Submit(NewTask("normal-" + i, settings, backend, writable, () => now));
            }

            DownloadTask critical = NewTask(
                "critical",
                settings,
                backend,
                writable,
                () => now,
                priority: DownloadSettings.CriticalPriority);
            scheduler.Submit(critical);

            for (int tick = 0; tick < 20; tick++)
            {
                now += 30.0; // 远超老化间隔，确保老化提升也无法越入预留
                scheduler.Tick();
                Assert.LessOrEqual(scheduler.RunningNormalCount, 6, "普通任务不得占用 VIP 预留槽位");
            }

            Assert.AreEqual(1, scheduler.RunningVipCount, "关键任务占用预留槽位");
            Assert.AreEqual(7, scheduler.RunningCount);
        }
    }
}
