using System;
using System.Collections;
using System.Collections.Generic;
using NextAsset.AsyncOperation;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NextAsset.Foundation.Tests
{
    [TestFixture]
    public class AsyncOperationTests
    {
        [SetUp]
        public void SetUp()
        {
            AsyncOperationSystem.ResetForTests();
        }

        // REQ-1 / T-07：新操作未开始、进度为 0。
        [Test]
        public void NewOperation_IsNotStartedWithZeroProgress()
        {
            var op = new ManualOperation();
            Assert.AreEqual(EOperationStatus.NotStarted, op.Status);
            Assert.IsFalse(op.IsDone);
            Assert.AreEqual(0f, op.Progress);
            Assert.AreEqual(string.Empty, op.Error);
        }

        // REQ-1 / T-07：置成功后状态成功、错误为空；完成后再置失败被忽略（幂等结束）。
        [Test]
        public void SetSucceeded_ThenSetFailed_IsIgnored()
        {
            var op = new ManualOperation();
            op.WaitForCompletion();
            op.Fail("late error");

            Assert.AreEqual(EOperationStatus.Succeeded, op.Status);
            Assert.IsTrue(op.IsDone);
            Assert.IsTrue(op.IsSucceeded);
            Assert.AreEqual(string.Empty, op.Error);
        }

        // REQ-1：进度反映子操作平均进度（组合操作可观测）。
        [Test]
        public void CompositeProgress_IsAverageOfChildren()
        {
            var parent = new ManualOperation();
            var childA = new StepOperation("a", 2);
            var childB = new StepOperation("b", 4);
            parent.AddChild(childA);
            parent.AddChild(childB);

            var scheduler = NewScheduler(totalSlots: 2, vipReservedSlots: 0);
            scheduler.Submit(parent);
            scheduler.Tick(); // 两个子操作各推进 1 步：0.5 与 0.25。

            Assert.AreEqual(0.375f, parent.Progress, 1e-4f);
            Assert.AreEqual(EOperationStatus.Running, parent.Status);
        }

        // AC-16 / REQ-3：父操作在全部子操作完成前不进入完成态。
        [Test]
        public void ParentStaysRunning_UntilAllChildrenComplete()
        {
            var parent = new ManualOperation();
            parent.AddChild(new StepOperation("fast", 2));
            parent.AddChild(new StepOperation("slow", 4));

            var scheduler = NewScheduler(totalSlots: 2, vipReservedSlots: 0);
            scheduler.Submit(parent);
            for (int i = 0; i < 3; i++)
            {
                scheduler.Tick();
                Assert.AreEqual(EOperationStatus.Running, parent.Status, $"tick {i}");
            }

            scheduler.Tick(); // 第 4 步：slow 完成，父操作随即完成。
            Assert.IsTrue(parent.IsDone);
            Assert.AreEqual(EOperationStatus.Succeeded, parent.Status);
        }

        // AC-16：任一子操作失败时父操作失败并携带该子操作错误。
        [Test]
        public void ChildFailure_FailsParentWithChildError()
        {
            var parent = new ManualOperation();
            var bad = new FailingOperation("bad", 2, error: "child boom");
            var slow = new StepOperation("slow", 5);
            parent.AddChild(bad);
            parent.AddChild(slow);

            var scheduler = NewScheduler(totalSlots: 2, vipReservedSlots: 0);
            scheduler.Submit(parent);
            scheduler.Tick();
            scheduler.Tick();

            Assert.AreEqual(EOperationStatus.Failed, parent.Status);
            Assert.AreEqual("child boom", parent.Error);
        }

        // AC-11 / 同步等待契约：同步等待失败操作返回失败结论，不抛未捕获异常。
        [Test]
        public void WaitForCompletion_OnFailedOperation_ReturnsFalseWithoutThrowing()
        {
            var op = new FailingOperation("f", 2);
            bool succeeded = op.WaitForCompletion();

            Assert.IsFalse(succeeded);
            Assert.AreEqual(EOperationStatus.Failed, op.Status);
            Assert.AreEqual(FailingOperation.DefaultError, op.Error);
        }

        // AC-12 / REQ-4：完成时订阅者恰好收到一次通知。
        [Test]
        public void CompletionCallback_FiredExactlyOnce()
        {
            var op = new StepOperation("once", 2);
            int calls = 0;
            op.AddCompletionCallback(o => calls++);

            op.WaitForCompletion();
            Assert.AreEqual(1, calls);
        }

        // AC-12：已完成的操作被再次订阅时立即收到一次通知。
        [Test]
        public void SubscribeAfterCompletion_InvokesImmediatelyOnce()
        {
            var op = new StepOperation("late", 1);
            op.WaitForCompletion();

            int calls = 0;
            op.AddCompletionCallback(o => calls++);
            Assert.AreEqual(1, calls);

            op.AddCompletionCallback(o => calls++);
            Assert.AreEqual(2, calls); // 每次订阅各立即触发一次。
        }

        // 完成通知契约：同一订阅者注册两次视为两次订阅，各收到一次。
        [Test]
        public void DuplicateSubscription_CountsAsTwoSubscriptions()
        {
            var op = new StepOperation("dup", 1);
            int calls = 0;
            Action<AsyncOperationBase> handler = o => calls++;
            op.AddCompletionCallback(handler);
            op.AddCompletionCallback(handler);

            op.WaitForCompletion();
            Assert.AreEqual(2, calls);
        }

        // AC-10：语言级 await 通道——续体在完成时被调用一次，GetResult 返回同一操作。
        [Test]
        public void Awaiter_ContinuationInvokedOnceAndGetResultReturnsOperation()
        {
            var op = new StepOperation("await", 3);
            var awaiter = op.GetAwaiter();
            Assert.IsFalse(awaiter.IsCompleted);

            int resumes = 0;
            awaiter.OnCompleted(() => resumes++);
            op.WaitForCompletion();

            Assert.IsTrue(awaiter.IsCompleted);
            Assert.AreEqual(1, resumes);
            Assert.AreSame(op, awaiter.GetResult());
        }

        // AC-10：已完成操作的等待器：IsCompleted 为真、续体立即同步调用、GetResult 返回同一操作。
        // （await 关键字编译产物即这三个调用；Unity NUnit 3.5 不支持 async Task 测试方法，故手动驱动。）
        [Test]
        public void Await_OnCompletedOperation_ReturnsSameConclusion()
        {
            var op = new StepOperation("await-done", 2);
            op.WaitForCompletion();

            var awaiter = op.GetAwaiter();
            Assert.IsTrue(awaiter.IsCompleted);

            bool resumed = false;
            awaiter.OnCompleted(() => resumed = true);
            Assert.IsTrue(resumed, "已完成操作的续体应立即同步调用");

            AsyncOperationBase result = awaiter.GetResult();
            Assert.AreSame(op, result);
            Assert.AreEqual(EOperationStatus.Succeeded, result.Status);
            Assert.AreEqual("done:await-done", op.Payload);
        }

        // AC-10：协程通道——MoveNext 在完成前返回 true、完成后返回 false，结论一致。
        [Test]
        public void CoroutineYield_MoveNextReflectsCompletion()
        {
            var scheduler = NewScheduler(totalSlots: 2, vipReservedSlots: 0);
            var op = new StepOperation("coroutine", 3);
            scheduler.Submit(op);

            var enumerator = (IEnumerator)op;
            int guard = 0;
            while (enumerator.MoveNext() && ++guard < 1000)
            {
                scheduler.Tick(); // 模拟 Unity：每帧轮询 MoveNext，由调度器推进操作。
            }

            Assert.Less(guard, 1000, "推进循环超出安全上限");
            Assert.AreEqual(EOperationStatus.Succeeded, op.Status);
            Assert.AreEqual("done:coroutine", op.Payload);
        }

        // AC-10：三种等待方式对同一失败操作得到相同结论。
        [Test]
        public void ThreeWaitChannels_AgreeOnFailure()
        {
            var awaitOp = new FailingOperation("ch-a", 2);
            var coroutineOp = new FailingOperation("ch-c", 2);
            var syncOp = new FailingOperation("ch-s", 2);

            bool syncResult = syncOp.WaitForCompletion();
            Assert.IsFalse(syncResult);

            var scheduler = NewScheduler(totalSlots: 2, vipReservedSlots: 0);
            var awaiter = awaitOp.GetAwaiter();
            bool awaitResumed = false;
            awaiter.OnCompleted(() => awaitResumed = true);
            scheduler.Submit(awaitOp);
            scheduler.Submit(coroutineOp);

            int guard = 0;
            while (!(awaitOp.IsDone && coroutineOp.IsDone) && ++guard < 1000)
            {
                scheduler.Tick();
            }

            Assert.Less(guard, 1000, "推进循环超出安全上限");
            Assert.IsTrue(awaitResumed);
            Assert.AreEqual(EOperationStatus.Failed, awaitOp.Status);
            Assert.AreEqual(EOperationStatus.Failed, coroutineOp.Status);
            Assert.AreEqual(EOperationStatus.Failed, syncOp.Status);
            Assert.AreEqual(FailingOperation.DefaultError, awaitOp.Error);
            Assert.AreEqual(FailingOperation.DefaultError, coroutineOp.Error);
            Assert.AreEqual(FailingOperation.DefaultError, syncOp.Error);
        }

        // AC-13 / REQ-5：没有任何业务手动驱动时，提交的操作自行推进至完成。
        [UnityTest]
        public IEnumerator AutoDrive_CompletesOperationWithoutManualDrive()
        {
            AsyncOperationSystem.EnsureAutoDrive(); // 与运行时初始化钩子同一入口。
            Assert.IsTrue(AsyncOperationSystem.IsAutoDriveActive);

            var op = new StepOperation("auto", 3);
            AsyncOperationSystem.Submit(op);

            double deadline = Time.realtimeSinceStartupAsDouble + 30.0;
            while (!op.IsDone && Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return null; // 测试本身不做任何驱动。
            }

            Assert.IsTrue(op.IsDone, "自动驱动未在时限内完成操作");
            Assert.AreEqual(EOperationStatus.Succeeded, op.Status);
            Assert.AreEqual("done:auto", op.Payload);
        }

        // REQ-5 / T-13：业务先调用手动驱动入口后，自动驱动对象不再创建；手动驱动可推进操作。
        [Test]
        public void ManualTick_SuppressesAutoDrive_AndDrivesOperations()
        {
            AsyncOperationSystem.ManualTick();
            AsyncOperationSystem.EnsureAutoDrive();
            Assert.IsFalse(AsyncOperationSystem.IsAutoDriveActive);

            var op = new StepOperation("manual", 2);
            AsyncOperationSystem.Submit(op);
            Assert.AreEqual(EOperationStatus.NotStarted, op.Status);

            AsyncOperationSystem.ManualTick(); // 准入并推进第 1 步。
            Assert.AreEqual(EOperationStatus.Running, op.Status);
            AsyncOperationSystem.ManualTick(); // 第 2 步完成。
            Assert.IsTrue(op.IsSucceeded);
            Assert.AreEqual("done:manual", op.Payload);
        }

        internal static PriorityScheduler NewScheduler(int totalSlots, int vipReservedSlots)
        {
            return new PriorityScheduler(new NextAssetSettings(
                totalSlots, vipReservedSlots, 0, 5.0, 100, 900, ELogLevel.Warning));
        }
    }

    /// <summary>一步即成功的操作；也用作组合操作的父节点。</summary>
    internal sealed class ManualOperation : AsyncOperationBase
    {
        public string Payload;

        public void Fail(string error)
        {
            SetFailed(error);
        }

        protected override void OnUpdate()
        {
            SetProgress(1f);
            Payload = "done";
            SetSucceeded();
        }
    }

    /// <summary>测试操作：推进指定步数后成功，启动时把自己的 Id 记入共享日志。</summary>
    internal sealed class StepOperation : AsyncOperationBase
    {
        public readonly string Id;
        public string Payload;
        private readonly int m_StepsToComplete;
        private readonly List<string> m_StartLog;
        private int m_Steps;

        public StepOperation(string id, int stepsToComplete, List<string> startLog = null)
        {
            Id = id;
            m_StepsToComplete = Math.Max(1, stepsToComplete);
            m_StartLog = startLog;
        }

        protected override void OnStart()
        {
            m_StartLog?.Add(Id);
        }

        protected override void OnUpdate()
        {
            m_Steps++;
            SetProgress(m_Steps / (float)m_StepsToComplete);
            if (m_Steps >= m_StepsToComplete)
            {
                Payload = "done:" + Id;
                SetSucceeded();
            }
        }
    }

    /// <summary>测试操作：推进指定步数后失败。</summary>
    internal sealed class FailingOperation : AsyncOperationBase
    {
        public const string DefaultError = "boom";
        public readonly string Id;
        private readonly int m_StepsToComplete;
        private readonly List<string> m_StartLog;
        private readonly string m_Error;
        private int m_Steps;

        public FailingOperation(string id, int stepsToComplete, List<string> startLog = null, string error = DefaultError)
        {
            Id = id;
            m_StepsToComplete = Math.Max(1, stepsToComplete);
            m_StartLog = startLog;
            m_Error = error;
        }

        protected override void OnStart()
        {
            m_StartLog?.Add(Id);
        }

        protected override void OnUpdate()
        {
            m_Steps++;
            SetProgress(m_Steps / (float)m_StepsToComplete);
            if (m_Steps >= m_StepsToComplete)
            {
                SetFailed(m_Error);
            }
        }
    }

    /// <summary>可注入的虚拟时钟。</summary>
    internal sealed class ManualClock
    {
        public double Now;
    }
}
