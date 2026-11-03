using System;
using System.Collections.Generic;
using NextAsset.AsyncOperation;
using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Loading.Tests
{
    /// <summary>优先级透传、非固定常量，以及并发准入与 VIP 预留槽位。</summary>
    public sealed class PriorityPassthroughTests
    {
        private FakeFileAccess m_Files;
        private FakeEngine m_Engine;
        private ScriptableObject m_Asset;
        private double m_Now;

        [SetUp]
        public void SetUp()
        {
            m_Files = new FakeFileAccess();
            m_Engine = new FakeEngine();
            m_Asset = ScriptableObject.CreateInstance<ScriptableObject>();
            m_Engine.MainResult = m_Asset;
            m_Now = 0.0;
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

        private ResourcePackage CreatePackage(string bundleName, params AssetSpec[] specs)
        {
            m_Files.Add(bundleName, new byte[] { 1, 2, 3, 4 });
            PackageManifest manifest = LoadingTestKit.Manifest(bundleName, specs);
            return LoadingTestKit.Package(EPackageMode.Online, manifest, m_Engine, m_Files,
                new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => m_Now);
        }

        // AC-13：高、低优先级两次加载，引擎请求的优先级分别为传入值。
        [Test]
        public void AC13_HighAndLowPriority_ReachEngineRequest()
        {
            ResourcePackage low = CreatePackage("low.bundle",
                new AssetSpec("low/asset", "Assets/Low.prefab"));
            AssetHandle lowHandle = low.LoadAssetAsync("low/asset", null, 100);
            LoadingTestKit.Pump(low);
            Assert.IsTrue(lowHandle.IsSucceeded, lowHandle.Error);

            ResourcePackage high = CreatePackage("high.bundle",
                new AssetSpec("high/asset", "Assets/High.prefab"));
            AssetHandle highHandle = high.LoadAssetAsync("high/asset", null, NextAssetSettings.CriticalPriority);
            LoadingTestKit.Pump(high);
            Assert.IsTrue(highHandle.IsSucceeded, highHandle.Error);

            Assert.AreEqual(100, m_Engine.AssetPriorities[0]);
            Assert.AreEqual(NextAssetSettings.CriticalPriority, m_Engine.AssetPriorities[1]);
        }

        // AC-14：非关键阈值优先级原样透传，不等于任何固定常量。
        [Test]
        public void AC14_ArbitraryPriority_IsNotRewritten()
        {
            ResourcePackage package = CreatePackage("core.bundle",
                new AssetSpec("ui/button", "Assets/UI/Button.prefab"));
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 7);
            LoadingTestKit.Pump(package);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);

            Assert.AreEqual(7, m_Engine.AssetPriorities[0]);
            Assert.AreEqual(7, m_Engine.BundlePriorities[0]);
            Assert.AreNotEqual(100, m_Engine.AssetPriorities[0]);
            Assert.AreNotEqual(0, m_Engine.AssetPriorities[0]);
        }

        // AC-15：总槽位 8、VIP 预留 2 下普通并发不超过 6，关键优先级无需等待在途普通加载。
        [Test]
        public void AC15_VipReservation_AdmitsCriticalWithoutWaiting()
        {
            var bundles = new List<BundleEntry>();
            var entries = new List<AssetEntry>();
            for (int i = 0; i < 10; i++)
            {
                string key = "k" + i;
                string bundleName = "b" + i;
                entries.Add(new AssetEntry(key, i, "Assets/A" + i + ".prefab", Array.Empty<int>()));
                m_Files.Add(bundleName, new byte[] { (byte)i, 1, 2, 3 });
                bundles.Add(new BundleEntry(bundleName, "h", 4L, new[] { key }, new[] { "base" }));
            }

            // 关键加载使用一个尚未在途的独立包，避免与已排队项合并。
            entries.Add(new AssetEntry("kcrit", 10, "Assets/Critical.prefab", Array.Empty<int>()));
            bundles.Add(new BundleEntry("bcrit", "h", 4L, new[] { "kcrit" }, new[] { "base" }));
            m_Files.Add("bcrit", new byte[] { 9, 9, 9, 9 });

            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0",
                entries.ToArray(), bundles.ToArray());
            manifest.BuildIndices();

            m_Engine.HoldBundleRequests = true;
            ResourcePackage package = LoadingTestKit.Package(EPackageMode.Online, manifest, m_Engine, m_Files,
                new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => m_Now);

            for (int i = 0; i < 10; i++)
            {
                package.LoadAssetAsync("k" + i, null, NextAssetSettings.NormalPriority);
            }

            LoadingTestKit.Pump(package, 1);
            Assert.AreEqual(6, package.Scheduler.RunningNormalCount,
                "普通车道硬上限 = 总槽位 8 - VIP 预留 2");
            Assert.AreEqual(0, package.Scheduler.RunningVipCount);
            Assert.AreEqual(6, m_Engine.InFlightBundleCount);

            AssetHandle critical = package.LoadAssetAsync("kcrit", null, NextAssetSettings.CriticalPriority);
            LoadingTestKit.Pump(package, 1);
            Assert.AreEqual(1, package.Scheduler.RunningVipCount,
                "关键优先级无需等在途普通加载结束即开始");
            Assert.AreEqual(7, m_Engine.CreateBundleCount);
            Assert.AreEqual(6, package.Scheduler.RunningNormalCount, "在途普通加载数量不变");
            Assert.AreEqual(NextAssetSettings.CriticalPriority, FindLoader(package, "bcrit").EffectivePriority);

            m_Engine.ReleaseAllBundles();
            LoadingTestKit.Pump(package, 2);
            Assert.IsTrue(critical.IsSucceeded, critical.Error);
        }
    }
}
