using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 句柄必须可被语言级 await 消费。
    /// <para>
    /// 封装层写的是 <c>await handle</c>（先取句柄再等完成），句柄没有 GetAwaiter 时它连编译都过不了；
    /// 而句柄的完成由包级 Tick 推进，所以 await 的续体必须挂在「句柄完成」这一刻上，不能靠轮询。
    /// </para>
    /// </summary>
    public sealed class HandleAwaiterTests
    {
        private FakeFileAccess m_Files;
        private FakeEngine m_Engine;
        private ScriptableObject m_Asset;

        [SetUp]
        public void SetUp()
        {
            m_Files = new FakeFileAccess();
            m_Files.Add("core.bundle", new byte[] { 1, 2, 3, 4 });
            m_Engine = new FakeEngine();
            m_Asset = ScriptableObject.CreateInstance<ScriptableObject>();
            m_Engine.MainResult = m_Asset;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(m_Asset);
        }

        private ResourcePackage CreatePackage()
        {
            PackageManifest manifest = LoadingTestKit.Manifest(
                "core.bundle", new AssetSpec("ui/button", "Assets/UI/Button.prefab"));
            return LoadingTestKit.Package(
                EPackageMode.Online, manifest, m_Engine, m_Files,
                new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => 100.0);
        }

        [Test]
        public void Completion_ReloadSameKey_KeepsReplacementProvider()
        {
            var package = CreatePackage();
            m_Engine.HoldAssetRequests = true;
            var first = package.LoadAssetAsync("ui/button", null, 100);
            AssetHandle replacement = null;
            first.GetAwaiter().OnCompleted(() =>
            {
                first.Release();
                m_Engine.HoldAssetRequests = true;
                replacement = package.LoadAssetAsync("ui/button", null, 100);
            });
            LoadingTestKit.Pump(package, 4);
            m_Engine.ReleaseHeldAssetRequests();
            LoadingTestKit.Pump(package, 1);
            Assert.IsNotNull(replacement);
            m_Engine.ReleaseHeldAssetRequests();
            LoadingTestKit.Pump(package, 4);
            Assert.IsTrue(replacement.IsSucceeded);
            package.Destroy();
        }

        [Test]
        public void Completion_ReleaseInContinuation_DoesNotSkipSharedHandle()
        {
            ResourcePackage package = CreatePackage();
            var first = package.LoadAssetAsync("ui/button", null, 100);
            var second = package.LoadAssetAsync("ui/button", null, 100);
            first.GetAwaiter().OnCompleted(first.Release);
            LoadingTestKit.Pump(package, 4);
            Assert.IsTrue(second.IsSucceeded, second.Error);
            package.Destroy();
        }

        [Test]
        public void ReleasePending_CompletesAndNotifiesExactlyOnce()
        {
            ResourcePackage package = CreatePackage();
            var handle = package.LoadAssetAsync("ui/button", null, 100);
            int notifications = 0;
            handle.GetAwaiter().OnCompleted(() => notifications++);
            handle.Release();
            handle.Release();
            Assert.IsTrue(handle.IsFailed);
            Assert.AreEqual(1, notifications);
            package.Destroy();
        }

        [Test]
        public void Completion_DestroyInContinuation_DoesNotCorruptTraversal()
        {
            ResourcePackage package = CreatePackage();
            var first = package.LoadAssetAsync("ui/button", null, 100);
            var second = package.LoadAssetAsync("ui/button", null, 100);
            first.GetAwaiter().OnCompleted(package.Destroy);
            Assert.DoesNotThrow(() => LoadingTestKit.Pump(package, 4));
            Assert.IsTrue(second.IsDone);
            Assert.IsTrue(package.LoadAssetAsync("ui/button", null, 100).IsFailed);
        }

        [Test]
        public void Completion_ThrowingContinuation_DoesNotSkipOtherWaiters()
        {
            ResourcePackage package = CreatePackage();
            var handle = package.LoadAssetAsync("ui/button", null, 100);
            bool continued = false;
            handle.GetAwaiter().OnCompleted(() => throw new System.InvalidOperationException("callback probe"));
            handle.GetAwaiter().OnCompleted(() => continued = true);
            UnityEngine.TestTools.LogAssert.Expect(LogType.Exception,
                new System.Text.RegularExpressions.Regex("InvalidOperationException: callback probe"));
            Assert.DoesNotThrow(() => LoadingTestKit.Pump(package, 4));
            Assert.IsTrue(continued);
            package.Destroy();
        }

        // 核心判据：句柄未完成时 awaiter 未完成；包级 Tick 完成后 awaiter 完成且续体被调用。
        [Test]
        public void Awaiter_CompletesWhenHandleCompletes()
        {
            ResourcePackage package = CreatePackage();
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);

            var awaiter = handle.GetAwaiter();
            Assert.IsFalse(awaiter.IsCompleted, "未驱动前 awaiter 不应完成");

            bool continued = false;
            awaiter.OnCompleted(() => continued = true);

            LoadingTestKit.Pump(package, 4);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.IsTrue(awaiter.IsCompleted, "句柄完成后 awaiter 必须完成");
            Assert.IsTrue(continued, "awaiter 完成时必须调用续体");
            Assert.AreSame(handle, awaiter.GetResult(), "GetResult 应返回被等待的句柄");
        }

        // 失败句柄同样要唤醒等待者：否则 await 会永久挂起。
        [Test]
        public void Awaiter_CompletesOnFailure()
        {
            m_Engine.FailAsset = true;
            ResourcePackage package = CreatePackage();
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);

            var awaiter = handle.GetAwaiter();
            bool continued = false;
            awaiter.OnCompleted(() => continued = true);

            LoadingTestKit.Pump(package, 4);

            Assert.IsTrue(handle.IsFailed);
            Assert.IsTrue(awaiter.IsCompleted, "失败时 awaiter 也必须完成");
            Assert.IsTrue(continued);
            Assert.AreSame(handle, awaiter.GetResult());
        }

        // 对已完成句柄订阅续体必须立即触发，否则「加载很快、await 来得晚」时会丢唤醒。
        [Test]
        public void Awaiter_SubscribedAfterCompletion_FiresImmediately()
        {
            ResourcePackage package = CreatePackage();
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package, 4);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);

            var awaiter = handle.GetAwaiter();
            Assert.IsTrue(awaiter.IsCompleted);

            bool continued = false;
            awaiter.OnCompleted(() => continued = true);
            Assert.IsTrue(continued, "已完成句柄的续体必须立即触发");
        }
    }
}
