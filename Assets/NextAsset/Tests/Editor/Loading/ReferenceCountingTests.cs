using System;
using NextAsset.AsyncOperation;
using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Loading.Tests
{
    /// <summary>两级引用计数、延迟卸载、强制清理、场景钩子与加载失败路径。</summary>
    public sealed class ReferenceCountingTests
    {
        private FakeFileAccess m_Files;
        private FakeEngine m_Engine;
        private ScriptableObject m_Asset;
        private double m_Now;

        [SetUp]
        public void SetUp()
        {
            m_Files = new FakeFileAccess();
            m_Files.Add("core.bundle", new byte[] { 1, 2, 3, 4 });
            m_Engine = new FakeEngine();
            m_Asset = ScriptableObject.CreateInstance<ScriptableObject>();
            m_Engine.MainResult = m_Asset;
            m_Now = 100.0;
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(m_Asset);
        }

        private static BundleLoader FindLoader(ResourcePackage package, string bundleName)
        {
            for (int i = 0; i < package.Cache.Loaders.Count; i++)
            {
                if (package.Cache.Loaders[i].BundleName == bundleName)
                {
                    return package.Cache.Loaders[i];
                }
            }

            Assert.Fail("未找到包加载器: " + bundleName);
            return null;
        }

        private ResourcePackage CreatePackage(params AssetSpec[] specs)
        {
            PackageManifest manifest = LoadingTestKit.Manifest("core.bundle",
                specs.Length == 0 ? new[] { new AssetSpec("ui/button", "Assets/UI/Button.prefab") } : specs);
            return LoadingTestKit.Package(EPackageMode.Online, manifest, m_Engine, m_Files,
                new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => m_Now);
        }

        // AC-1：同一寻址键两次加载，底层包只解析一次。
        [Test]
        public void AC1_SameAddressTwice_ParsesBundleOnce()
        {
            ResourcePackage package = CreatePackage();
            AssetHandle first = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            Assert.IsTrue(first.IsSucceeded, first.Error);

            AssetHandle second = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            Assert.IsTrue(second.IsSucceeded, second.Error);

            Assert.AreEqual(1, m_Engine.CreateBundleCount);
            Assert.AreEqual(1, package.Cache.Loaders[0].ParseCount);
            Assert.AreEqual(1, m_Files.ReadCount);
        }

        // 回归（独立审查 P0）：资源加载必须把包创建请求交给引擎，传 null 会让真机加载必然失败。
        [Test]
        public void BundleRequest_IsPassedToEngineLoad()
        {
            ResourcePackage package = CreatePackage();
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.AreEqual(1, m_Engine.BundleRequestArgs.Count);
            Assert.IsNotNull(m_Engine.BundleRequestArgs[0], "引擎加载接口必须收到非空包创建请求");
        }

        // 回归（独立审查 P1）：同一寻址键必须共享提供者，不得重复调用引擎加载接口。
        [Test]
        public void SameAddressTwice_ReusesProvider_EngineLoadCalledOnce()
        {
            ResourcePackage package = CreatePackage();
            AssetHandle first = package.LoadAssetAsync("ui/button", null, 100);
            AssetHandle second = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);

            Assert.IsTrue(first.IsSucceeded, first.Error);
            Assert.IsTrue(second.IsSucceeded, second.Error);
            Assert.AreEqual(1, m_Engine.AssetPriorities.Count, "同键两次加载只应触发一次引擎加载");
            Assert.AreEqual(1, package.ProviderCount, "同键两次加载只应有一个提供者");
        }

        // 回归（独立审查 P1）：延迟卸载必须真正释放本机包体，而不只是清托管标志。
        [Test]
        public void DelayWindowUnload_ReleasesNativeBundle()
        {
            ResourcePackage package = CreatePackage();
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            handle.Release();
            LoadingTestKit.Pump(package); // 先进入待卸载窗口

            m_Now += 31.0;
            LoadingTestKit.Pump(package);

            Assert.IsTrue(package.Cache.Loaders[0].IsUnloaded);
            Assert.AreEqual(1, m_Engine.UnloadBundleCount, "卸载必须调用引擎释放本机包体");
        }

        // NA-4：旧失败句柄尚未释放时重试同地址，不得把可恢复失败固化成永久失败。
        // 复用判据是「未销毁且未失败」：引擎侧失败可恢复，重试必须重新发起加载；
        // 旧失败句柄保持失败终态，它的提供者随句柄释放一起回收，不会变成孤儿。
        [Test]
        public void FailedProvider_IsNotReusedByRetryWithoutReleasingOldHandle()
        {
            ResourcePackage package = CreatePackage();
            m_Engine.FailAsset = true;
            AssetHandle first = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            Assert.IsTrue(first.IsFailed, "引擎加载失败时本次加载应失败");
            string firstError = first.Error;

            // 引擎恢复可用后重试同一寻址键：不释放旧句柄。
            m_Engine.FailAsset = false;
            AssetHandle second = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            Assert.IsTrue(second.IsSucceeded, "重试被旧失败提供者连累了：" + second.Error);
            Assert.IsTrue(first.IsFailed, "旧失败句柄必须保持失败终态");
            Assert.AreEqual(firstError, first.Error, "旧失败句柄的错误描述不得被改写");
            Assert.AreEqual(1, package.ProviderCount, "重建时旧提供者必须从包的提供者表里摘掉");

            // 旧provider不得变成孤儿：旧句柄释放后与新句柄一起回收，包内提供者与加载器引用都归零。
            first.Release();
            LoadingTestKit.Pump(package);
            Assert.AreEqual(1, package.ProviderCount);
            second.Release();
            LoadingTestKit.Pump(package);
            Assert.AreEqual(0, package.ProviderCount, "旧失败提供者不得孤儿化留在表里");
            BundleLoader loader = FindLoader(package, "core.bundle");
            Assert.AreEqual(0, loader.ProviderCount, "加载器引用必须归零");

            m_Now += 31.0;
            LoadingTestKit.Pump(package);
            Assert.IsTrue(loader.IsUnloaded, "引用归零后加载器应能正常回收");
            Assert.AreEqual(1, m_Engine.UnloadBundleCount);
        }

        // NA-2：最后一个句柄在包加载途中释放时，加载器不得被回收——包创建请求还在飞，
        // 卸载只能清托管标志，而加载完成会把 IsUnloaded 复位并重新挂上包体，等于复活已卸载的加载器。
        [Test]
        public void InFlightBundleLoad_IsNotUnloadedByMaintenance()
        {
            m_Engine.HoldBundleRequests = true;
            ResourcePackage package = CreatePackage();
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            Assert.AreEqual(1, m_Engine.InFlightBundleCount, "包创建请求应停留在未完成状态");
            BundleLoader loader = FindLoader(package, "core.bundle");

            handle.Release();
            Assert.AreEqual(0, loader.ProviderCount, "句柄全部释放后提供者引用归零");

            package.NotifySceneUnloaded();
            Assert.AreEqual(0, m_Engine.UnloadBundleCount, "在途加载期间不得对引擎请求执行卸载");
            Assert.IsFalse(loader.IsUnloaded, "在途加载期间不得把加载器置为已卸载");

            m_Engine.ReleaseAllBundles();
            LoadingTestKit.Pump(package);
            Assert.IsTrue(loader.IsLoaded, "在途加载应正常完成并交出包体");
            Assert.IsFalse(loader.IsUnloaded, "加载完成不得复活一个已卸载的加载器");

            Assert.AreEqual(1, package.ForceUnloadUnused(), "引用归零后仍应被强制清理回收");
            Assert.AreEqual(1, m_Engine.UnloadBundleCount);
        }

        // 回归（独立审查 P1）：异步实例化必须可被调度器驱动，否则 await 与协程永不完成。
        [Test]
        public void InstantiateAsync_CompletesThroughOperationSystem()
        {
            var source = new GameObject("AC11AsyncSource");
            m_Engine.MainResult = source;
            ResourcePackage package = CreatePackage();
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);

            AsyncOperationBase operation = handle.InstantiateAsync();
            Assert.IsFalse(operation.IsDone, "异步实例化在推进前不应已完成");
            AsyncOperationSystem.ManualTick();

            Assert.IsTrue(operation.IsSucceeded, operation.Error);
            Assert.IsTrue(operation.IsDone);

            // 实例未直接暴露给测试，按名称清理本次创建的实例与源对象。
            foreach (GameObject created in UnityEngine.Object.FindObjectsOfType<GameObject>())
            {
                if (created.name.StartsWith("AC11AsyncSource", StringComparison.Ordinal))
                {
                    UnityEngine.Object.DestroyImmediate(created);
                }
            }

            UnityEngine.Object.DestroyImmediate(source);
        }

        // AC-2：同一包内两个寻址键，包只加载一次且两个资源均可用。
        [Test]
        public void AC2_TwoAddressesInOneBundle_LoadsBundleOnce()
        {
            ResourcePackage package = CreatePackage(
                new AssetSpec("ui/button", "Assets/UI/Button.prefab"),
                new AssetSpec("ui/panel", "Assets/UI/Panel.prefab"));
            AssetHandle button = package.LoadAssetAsync("ui/button", null, 100);
            AssetHandle panel = package.LoadAssetAsync("ui/panel", null, 100);
            LoadingTestKit.Pump(package);

            Assert.IsTrue(button.IsSucceeded, button.Error);
            Assert.IsTrue(panel.IsSucceeded, panel.Error);
            Assert.IsNotNull(button.Asset);
            Assert.IsNotNull(panel.Asset);
            Assert.AreEqual(1, m_Engine.CreateBundleCount);
        }

        // AC-3：引用归零后在延迟时间窗内再次加载，不触发新的磁盘读取。
        [Test]
        public void AC3_ReloadWithinDelayWindow_NoNewDiskRead()
        {
            ResourcePackage package = CreatePackage();
            AssetHandle first = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            first.Release();
            LoadingTestKit.Pump(package);
            Assert.AreEqual(0, package.Cache.Loaders[0].ProviderCount);
            Assert.IsFalse(package.Cache.Loaders[0].IsUnloaded);

            m_Now += 10.0;
            AssetHandle second = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            Assert.IsTrue(second.IsSucceeded, second.Error);
            Assert.AreEqual(1, m_Files.ReadCount);
            Assert.AreEqual(1, package.Cache.Loaders[0].ParseCount);
        }

        // AC-4：超过延迟时间窗后再次加载，触发一次新的磁盘读取。
        [Test]
        public void AC4_ReloadAfterDelayWindow_TriggersNewDiskRead()
        {
            ResourcePackage package = CreatePackage();
            AssetHandle first = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            first.Release();
            LoadingTestKit.Pump(package);

            m_Now += 31.0;
            LoadingTestKit.Pump(package);
            Assert.IsTrue(package.Cache.Loaders[0].IsUnloaded);

            AssetHandle second = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            Assert.IsTrue(second.IsSucceeded, second.Error);
            Assert.AreEqual(2, m_Files.ReadCount);
            Assert.AreEqual(2, m_Engine.CreateBundleCount);
        }

        // AC-5：时间窗为零时释放后立即卸载。
        [Test]
        public void AC5_ZeroDelayWindow_UnloadsImmediately()
        {
            PackageManifest manifest = LoadingTestKit.Manifest("core.bundle",
                new AssetSpec("ui/button", "Assets/UI/Button.prefab"));
            ResourcePackage package = LoadingTestKit.Package(EPackageMode.Online, manifest, m_Engine, m_Files,
                new LoadingSettings(0.0, NextAssetSettings.Default), "core", () => m_Now);

            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            handle.Release();
            LoadingTestKit.Pump(package);
            Assert.IsTrue(package.Cache.Loaders[0].IsUnloaded);
        }

        // AC-6：强制清理回收归零的包，未释放句柄的包保持加载。
        [Test]
        public void AC6_ForceUnload_KeepsReferencedBundle()
        {
            m_Files.Add("a.bundle", new byte[] { 1, 1, 1, 1 });
            m_Files.Add("b.bundle", new byte[] { 2, 2, 2, 2 });
            var entries = new[]
            {
                new AssetEntry("a/one", 0, "Assets/One.prefab", Array.Empty<int>()),
                new AssetEntry("b/two", 1, "Assets/Two.prefab", Array.Empty<int>()),
            };
            var bundles = new[]
            {
                new BundleEntry("a.bundle", "h", 4L, new[] { "a/one" }, new[] { "base" }),
                new BundleEntry("b.bundle", "h", 4L, new[] { "b/two" }, new[] { "base" }),
            };
            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", entries, bundles);
            manifest.BuildIndices();
            ResourcePackage package = LoadingTestKit.Package(EPackageMode.Online, manifest, m_Engine, m_Files,
                new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => m_Now);

            AssetHandle button = package.LoadAssetAsync("a/one", null, 100);
            AssetHandle panel = package.LoadAssetAsync("b/two", null, 100);
            LoadingTestKit.Pump(package);
            Assert.AreEqual(2, package.Cache.Loaders.Count);
            Assert.IsTrue(button.IsSucceeded, button.Error);
            Assert.IsTrue(panel.IsSucceeded, panel.Error);

            button.Release();
            Assert.AreEqual(1, package.ForceUnloadUnused(), "仅 a.bundle 引用归零，b.bundle 仍被面板引用");
            Assert.IsTrue(FindLoader(package, "a.bundle").IsUnloaded);
            Assert.IsFalse(FindLoader(package, "b.bundle").IsUnloaded);
            Assert.IsTrue(panel.IsValid);

            panel.Release();
            Assert.AreEqual(1, package.ForceUnloadUnused());
            Assert.IsTrue(FindLoader(package, "b.bundle").IsUnloaded);
        }

        // 依赖包必须先于目标包加载：目标包内的资源解析依赖它们。
        [Test]
        public void DependencyBundle_IsLoadedBeforeDependent()
        {
            m_Files.Add("dep.bundle", new byte[] { 5, 5, 5, 5 });
            m_Files.Add("main.bundle", new byte[] { 6, 6, 6, 6 });
            var entries = new[]
            {
                new AssetEntry("main/asset", 1, "Assets/Main.prefab", new[] { 0 }),
            };
            var bundles = new[]
            {
                new BundleEntry("dep.bundle", "h", 4L, Array.Empty<string>(), new[] { "base" }),
                new BundleEntry("main.bundle", "h", 4L, new[] { "main/asset" }, new[] { "base" }),
            };
            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", entries, bundles);
            manifest.BuildIndices();
            ResourcePackage package = LoadingTestKit.Package(EPackageMode.Online, manifest, m_Engine, m_Files,
                new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => m_Now);

            AssetHandle handle = package.LoadAssetAsync("main/asset", null, 100);
            LoadingTestKit.Pump(package, 4);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.IsTrue(FindLoader(package, "dep.bundle").IsLoaded, "依赖包必须先加载");
            Assert.IsTrue(FindLoader(package, "main.bundle").IsLoaded);
            Assert.AreEqual(2, m_Engine.CreateBundleCount);
            Assert.GreaterOrEqual(FindLoader(package, "dep.bundle").EffectivePriority, 100,
                "依赖包继承依赖方的有效优先级");
        }

        // 依赖包加载失败时把失败传播给目标包，不发起目标包的加载。
        [Test]
        public void DependencyBundleFailure_FailsDependent()
        {
            m_Files.Add("main.bundle", new byte[] { 6, 6, 6, 6 }); // 依赖包 dep.bundle 的包体故意缺失
            var entries = new[] { new AssetEntry("main/asset", 1, "Assets/Main.prefab", new[] { 0 }) };
            var bundles = new[]
            {
                new BundleEntry("dep.bundle", "h", 4L, Array.Empty<string>(), new[] { "base" }),
                new BundleEntry("main.bundle", "h", 4L, new[] { "main/asset" }, new[] { "base" }),
            };
            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", entries, bundles);
            manifest.BuildIndices();
            ResourcePackage package = LoadingTestKit.Package(EPackageMode.Online, manifest, m_Engine, m_Files,
                new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => m_Now);

            AssetHandle handle = package.LoadAssetAsync("main/asset", null, 100);
            LoadingTestKit.Pump(package, 4);

            Assert.IsTrue(handle.IsFailed, "依赖包失败必须让目标包句柄失败");
            Assert.IsFalse(string.IsNullOrEmpty(handle.Error), "失败必须带非空错误描述");
            Assert.IsTrue(FindLoader(package, "dep.bundle").IsFailed);
            Assert.IsFalse(FindLoader(package, "main.bundle").IsLoaded, "依赖失败不得继续加载目标包");
            Assert.AreEqual(0, m_Engine.CreateBundleCount, "依赖读取失败时不创建任何本机包");
        }

        // REQ-9 / AC-8：登记表持有包加载器的有效优先级；卸载后必须解除登记。
        [Test]
        public void LoaderUnloaded_ReleasesSharedWorkRegistration()
        {
            ResourcePackage package = CreatePackage();
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, NextAssetSettings.CriticalPriority);
            LoadingTestKit.Pump(package, 2);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.IsTrue(package.Scheduler.Registry.TryGetBasePriority("core.bundle", out int registered));
            Assert.AreEqual(NextAssetSettings.CriticalPriority, registered, "登记表应持有该包加载器的有效优先级");

            handle.Release();
            Assert.AreEqual(1, package.ForceUnloadUnused(), "释放后引用归零应被回收");
            Assert.IsFalse(package.Scheduler.Registry.TryGetBasePriority("core.bundle", out _),
                "卸载后必须解除登记，不得随加载器永久累积");
        }

        // AC-7：切场景通知后立即回收已归零的包，无需等待时间窗。
        [Test]
        public void AC7_SceneUnloaded_ReclaimsWithoutWaiting()
        {
            ResourcePackage package = CreatePackage();
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);
            handle.Release();
            package.NotifySceneUnloaded();
            Assert.IsTrue(package.Cache.Loaders[0].IsUnloaded);
        }

        // AC-11：实例化后实例存在且由同一资源派生；句柄释放后实例仍可用。
        [Test]
        public void AC11_Instantiate_SurvivesHandleRelease()
        {
            var source = new GameObject("AC11Source");
            m_Engine.MainResult = source;
            ResourcePackage package = CreatePackage();
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package);

            var instance = handle.Instantiate() as GameObject;
            Assert.IsNotNull(instance);
            Assert.IsTrue(instance.name.StartsWith(source.name, StringComparison.Ordinal),
                "实例由同一资源派生: " + instance.name);

            handle.Release();
            Assert.IsNotNull(instance);
            Assert.AreEqual(0, package.Cache.Loaders[0].ProviderCount);
            UnityEngine.Object.DestroyImmediate(instance);
            UnityEngine.Object.DestroyImmediate(source);
        }

        // AC-12：不存在的寻址键得到失败句柄与非空错误。
        [Test]
        public void AC12_MissingAddress_FailsWithError()
        {
            ResourcePackage package = CreatePackage();
            AssetHandle handle = package.LoadAssetAsync("ui/missing", null, 100);
            LoadingTestKit.Pump(package);

            Assert.IsTrue(handle.IsFailed);
            Assert.IsFalse(string.IsNullOrEmpty(handle.Error));
            Assert.IsFalse(handle.TryGetAsset(out UnityEngine.Object asset));
            Assert.IsNull(asset);
        }

        // AC-19：销毁一个包释放该包全部包，另一个包不受影响。
        [Test]
        public void AC19_DestroyOnePackage_LeavesOtherIntact()
        {
            ResourcePackage first = CreatePackage();
            AssetHandle firstHandle = first.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(first);
            Assert.IsTrue(firstHandle.IsSucceeded, firstHandle.Error);

            var secondEngine = new FakeEngine { MainResult = m_Asset };
            var secondFiles = new FakeFileAccess();
            secondFiles.Add("core.bundle", new byte[] { 9, 9, 9, 9 });
            PackageManifest secondManifest = LoadingTestKit.Manifest("core.bundle",
                new AssetSpec("ui/button", "Assets/UI/Button.prefab"));
            ResourcePackage second = LoadingTestKit.Package(EPackageMode.Online, secondManifest,
                secondEngine, secondFiles, null, "extra", () => m_Now);
            AssetHandle secondHandle = second.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(second);
            Assert.IsTrue(secondHandle.IsSucceeded, secondHandle.Error);

            first.Destroy();
            Assert.IsTrue(firstHandle.IsReleased);
            Assert.IsFalse(firstHandle.IsValid);
            Assert.IsTrue(first.Cache.Loaders[0].IsUnloaded);

            Assert.IsTrue(secondHandle.IsValid);
            Assert.IsFalse(second.Cache.Loaders[0].IsUnloaded);
            Assert.AreEqual(1, second.Cache.Loaders[0].ProviderCount);
        }
    }
}
