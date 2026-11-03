using System.Collections.Generic;
using NextAsset.AsyncOperation;
using NextAsset.Utility;
using NUnit.Framework;

namespace NextAsset.Foundation.Tests
{
    [TestFixture]
    public class PrioritySchedulingTests
    {
        private List<string> m_Log;
        private ManualClock m_Clock;

        [SetUp]
        public void SetUp()
        {
            AsyncOperationSystem.ResetForTests();
            m_Log = new List<string>();
            m_Clock = new ManualClock();
        }

        private static NextAssetSettings DefaultSlots()
        {
            // 设计默认：总槽位 8、VIP 预留 2 → 普通车道上限 6；老化间隔 5 秒、步长 100、上限 900。
            return new NextAssetSettings(8, 2, 0, 5.0, 100, 900, ELogLevel.Warning);
        }

        private PriorityScheduler NewDefaultScheduler()
        {
            return new PriorityScheduler(DefaultSlots(), () => m_Clock.Now);
        }

        // AC-1：槽位充足时，-100/0/1000 三个操作按优先级降序开始执行。
        [Test]
        public void HigherPriority_StartsFirst()
        {
            var scheduler = NewDefaultScheduler();
            scheduler.Submit(new StepOperation("low", 5, m_Log) { Priority = -100 });
            scheduler.Submit(new StepOperation("mid", 5, m_Log) { Priority = 0 });
            scheduler.Submit(new StepOperation("vip", 5, m_Log) { Priority = 1000 });

            scheduler.Tick();

            Assert.AreEqual(new[] { "vip", "mid", "low" }, m_Log);
        }

        // AC-2：同优先级操作按提交顺序开始执行。
        [Test]
        public void SamePriority_StartsInSubmissionOrder()
        {
            var scheduler = new PriorityScheduler(
                new NextAssetSettings(4, 1, 0, 5.0, 100, 900, ELogLevel.Warning), () => m_Clock.Now);
            for (int i = 0; i < 6; i++)
            {
                scheduler.Submit(new StepOperation("p" + i, 1, m_Log)); // 普通优先级 0，普通车道容量 3。
            }

            scheduler.Tick(); // p0..p2 准入并在本步完成。
            scheduler.Tick(); // p3..p5。

            Assert.AreEqual(new[] { "p0", "p1", "p2", "p3", "p4", "p5" }, m_Log);
        }

        // AC-3：等待超过老化间隔的普通项，排序位置优先于此后提交的同类（更高基础优先级）操作。
        [Test]
        public void AgedOperation_PrecedesLaterSubmittedPeer()
        {
            var scheduler = NewDefaultScheduler();
            FillNormalCapacity(scheduler, steps: 50);

            var aged = new StepOperation("aged", 5, m_Log) { Priority = -100 };
            scheduler.Submit(aged);
            m_Clock.Now = 10.0; // 两个老化间隔 → 有效优先级 -100 + 200 = 100。
            var later = new StepOperation("later", 5, m_Log) { Priority = 0 };
            scheduler.Submit(later);

            PumpUntilDrained(scheduler, maxTicks: 200);

            Assert.IsTrue(m_Log.Contains("aged") && m_Log.Contains("later"));
            Assert.Less(m_Log.IndexOf("aged"), m_Log.IndexOf("later"), "老化后的操作应先于后提交的同类操作");
        }

        // AC-3 反向对照：未老化时，后提交但优先级更高的操作先执行。
        [Test]
        public void WithoutAging_LaterHigherPriorityPeerStartsFirst()
        {
            var scheduler = NewDefaultScheduler();
            FillNormalCapacity(scheduler, steps: 50);

            var old = new StepOperation("old", 5, m_Log) { Priority = -100 };
            scheduler.Submit(old);
            var later = new StepOperation("later", 5, m_Log) { Priority = 0 };
            scheduler.Submit(later);

            PumpUntilDrained(scheduler, maxTicks: 200);

            Assert.Less(m_Log.IndexOf("later"), m_Log.IndexOf("old"));
        }

        // AC-4：普通操作无论老化多久都不得占用 VIP 预留槽位，且始终排在 VIP 请求之后。
        [Test]
        public void AgedNormalOperation_NeverBorrowsVipReservedSlot_AndAlwaysAfterVip()
        {
            var scheduler = NewDefaultScheduler();
            FillNormalCapacity(scheduler, steps: 100);

            var aged = new StepOperation("aged", 5, m_Log) { Priority = -100 };
            scheduler.Submit(aged);
            m_Clock.Now = 1000.0; // 老化增量触顶（900），有效优先级 800，仍属普通车道。

            for (int i = 0; i < 5; i++)
            {
                scheduler.Tick();
                Assert.AreEqual(6, scheduler.RunningNormalCount, "普通项不得借用 VIP 预留槽位");
                Assert.AreEqual(EOperationStatus.NotStarted, aged.Status);
            }

            var vip = new StepOperation("vip", 5, m_Log) { Priority = 1000 };
            scheduler.Submit(vip);
            scheduler.Tick();
            Assert.AreEqual(1, scheduler.RunningVipCount, "VIP 请求应立即使用预留槽位");
            Assert.AreEqual(6, scheduler.RunningNormalCount);
            Assert.AreEqual(ELane.Vip, scheduler.GetLane(vip));
            Assert.AreEqual(ELane.Normal, scheduler.GetLane(aged));

            PumpUntilDrained(scheduler, maxTicks: 200);
            Assert.Less(m_Log.IndexOf("vip"), m_Log.IndexOf("aged"), "VIP 请求始终先于普通项");
        }

        // AC-5：总槽位 8、VIP 预留 2 时，20 个普通请求任意时刻执行中不超过 6 个。
        [Test]
        public void TwentyNormalRequests_NeverExceedSixRunning()
        {
            var scheduler = NewDefaultScheduler();
            for (int i = 0; i < 20; i++)
            {
                scheduler.Submit(new StepOperation("n" + i, 3, m_Log));
            }

            int maxRunning = 0;
            for (int i = 0; i < 40 && scheduler.PendingCount > 0; i++)
            {
                scheduler.Tick();
                Assert.LessOrEqual(scheduler.RunningNormalCount, 6, $"tick {i}");
                maxRunning = System.Math.Max(maxRunning, scheduler.RunningNormalCount);
            }

            PumpUntilDrained(scheduler, maxTicks: 40);
            Assert.AreEqual(20, m_Log.Count, "全部 20 个普通请求最终都应执行");
            Assert.AreEqual(6, maxRunning, "普通车道容量应被完整利用");
        }

        // AC-6：6 个普通请求执行中提交 VIP 请求，VIP 无需等待即在预留槽位开始执行。
        [Test]
        public void VipRequest_StartsWhileSixNormalRunning()
        {
            var scheduler = NewDefaultScheduler();
            FillNormalCapacity(scheduler, steps: 100);
            Assert.AreEqual(6, scheduler.RunningNormalCount);

            var vip = new StepOperation("vip", 5, m_Log) { Priority = 1000 };
            scheduler.Submit(vip);
            scheduler.Tick();

            Assert.AreEqual(EOperationStatus.Running, vip.Status);
            Assert.AreEqual(1, scheduler.RunningVipCount);
            Assert.AreEqual(6, scheduler.RunningNormalCount, "VIP 准入不应等待在途普通请求结束");
        }

        // AC-7：共享工作的有效优先级等于全部请求者的最大值，并体现在调度排序中。
        [Test]
        public void SharedWork_EffectivePriority_IsRequesterMax()
        {
            var scheduler = NewDefaultScheduler();
            var registry = new SharedWorkRegistry();
            scheduler.Registry = registry;
            var requesterA = new object();
            var requesterB = new object();
            registry.RegisterRequester("work", requesterA, 10);
            registry.RegisterRequester("work", requesterB, 500);

            var shared = new StepOperation("shared", 3, m_Log) { Priority = 0 };
            var plain = new StepOperation("plain", 3, m_Log) { Priority = 100 };
            scheduler.Submit(shared, "work");
            scheduler.Submit(plain);

            Assert.IsTrue(registry.TryGetBasePriority("work", out int effective));
            Assert.AreEqual(500, effective);

            scheduler.Tick();
            Assert.AreEqual(new[] { "shared", "plain" }, m_Log, "请求者最大值 500 应压过普通项 100");
        }

        // AC-8：高优先级请求者释放后，有效优先级回落到剩余请求者最大值；请求者归零移除登记。
        [Test]
        public void HighRequesterReleased_PriorityFallsBackToRemainingMax()
        {
            var scheduler = NewDefaultScheduler();
            var registry = new SharedWorkRegistry();
            scheduler.Registry = registry;
            var low = new object();
            var high = new object();
            registry.RegisterRequester("work", low, 10);
            registry.RegisterRequester("work", high, 500);
            registry.ReleaseRequester("work", high);

            Assert.IsTrue(registry.TryGetBasePriority("work", out int effective));
            Assert.AreEqual(10, effective);

            var shared = new StepOperation("shared", 3, m_Log) { Priority = 0 };
            var plain = new StepOperation("plain", 3, m_Log) { Priority = 100 };
            scheduler.Submit(shared, "work");
            scheduler.Submit(plain);

            scheduler.Tick();
            Assert.AreEqual(new[] { "plain", "shared" }, m_Log, "回落到 10 后应排在 100 的普通项之后");

            registry.ReleaseRequester("work", low);
            Assert.IsFalse(registry.TryGetBasePriority("work", out _), "请求者归零后应移除登记");
        }

        // REQ-10：请求者优先级变化触发重排队。
        [Test]
        public void RequesterPriorityChange_ReordersQueue()
        {
            var scheduler = NewDefaultScheduler();
            var registry = new SharedWorkRegistry();
            scheduler.Registry = registry;
            var requester = new object();
            registry.RegisterRequester("work", requester, 10);

            var shared = new StepOperation("shared", 3, m_Log) { Priority = 0 };
            var plain = new StepOperation("plain", 3, m_Log) { Priority = 100 };
            scheduler.Submit(shared, "work");
            scheduler.Submit(plain);
            scheduler.Tick();
            Assert.AreEqual(new[] { "plain", "shared" }, m_Log);

            registry.SetRequesterPriority("work", requester, 700);
            Assert.IsTrue(registry.TryGetBasePriority("work", out int effective));
            Assert.AreEqual(700, effective);

            m_Log.Clear();
            var shared2 = new StepOperation("shared2", 3, m_Log) { Priority = 0 };
            var plain2 = new StepOperation("plain2", 3, m_Log) { Priority = 100 };
            scheduler.Submit(shared2, "work");
            scheduler.Submit(plain2);
            scheduler.Tick();
            Assert.AreEqual(new[] { "shared2", "plain2" }, m_Log, "优先级变化后共享工作应重新排到前面");
        }

        // AC-9：依赖方为关键优先级时，被依赖项的有效优先级不低于依赖方。
        [Test]
        public void DependentHighPriority_PropagatesToDependency()
        {
            var scheduler = NewDefaultScheduler();
            var registry = new SharedWorkRegistry();
            scheduler.Registry = registry;
            var root = new object();
            registry.RegisterRequester("root", root, 1000);
            registry.AddDependency("root", "dep");

            var dep = new StepOperation("dep", 3, m_Log) { Priority = 0 };
            var rootOp = new StepOperation("rootOp", 3, m_Log) { Priority = 0 };
            var plain = new StepOperation("plain", 3, m_Log) { Priority = 500 };
            scheduler.Submit(dep, "dep");
            scheduler.Submit(rootOp, "root");
            scheduler.Submit(plain);

            Assert.IsTrue(registry.TryGetBasePriority("dep", out int depPriority));
            Assert.IsTrue(registry.TryGetBasePriority("root", out int rootPriority));
            Assert.GreaterOrEqual(depPriority, rootPriority, "被依赖项有效优先级不得低于依赖方");
            Assert.AreEqual(1000, depPriority);

            scheduler.Tick();
            Assert.AreEqual(new[] { "dep", "rootOp", "plain" }, m_Log, "继承优先级后被依赖项应进入 VIP 车道并最先执行");
        }

        private void FillNormalCapacity(PriorityScheduler scheduler, int steps)
        {
            for (int i = 0; i < 6; i++)
            {
                scheduler.Submit(new StepOperation("fill" + i, steps, m_Log));
            }
            scheduler.Tick();
            Assert.AreEqual(6, scheduler.RunningNormalCount, "测试前置：普通车道应已占满");
        }

        private static void PumpUntilDrained(PriorityScheduler scheduler, int maxTicks)
        {
            for (int i = 0; i < maxTicks && (scheduler.PendingCount > 0 || scheduler.RunningCount > 0); i++)
            {
                scheduler.Tick();
            }
            Assert.AreEqual(0, scheduler.PendingCount, "应在安全上限内排空待执行表");
            Assert.AreEqual(0, scheduler.RunningCount, "应在安全上限内排空执行表");
        }
    }
}
