using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Loading.Tests
{
    /// <summary>句柄进度必须来自引擎请求：只有 0 和 1 的进度条等于没有进度条。</summary>
    public sealed class HandleProgressTests
    {
        [Test]
        public void HandleProgress_FollowsEngineRequest()
        {
            var files = new FakeFileAccess();
            files.Add("core.bundle", new byte[] { 1, 2, 3, 4 });
            var engine = new FakeEngine();
            var asset = ScriptableObject.CreateInstance<ScriptableObject>();
            engine.MainResult = asset;

            PackageManifest manifest = LoadingTestKit.Manifest("core.bundle", new AssetSpec("ui/button", "Assets/UI/Button.prefab"));
            ResourcePackage package = LoadingTestKit.Package(
                EPackageMode.Online, manifest, engine, files, new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => 100.0);

            engine.HoldAssetRequests = true;
            AssetHandle handle = package.LoadAssetAsync("ui/button", null, 100);
            LoadingTestKit.Pump(package, 4);

            Assert.IsFalse(handle.IsDone, "请求被扣住时句柄不应完成");
            Assert.AreEqual(0f, handle.Progress, 0.001f, "未开始时应为 0");

            engine.SetAssetRequestProgress(0.42f);
            LoadingTestKit.Pump(package, 1);
            Assert.AreEqual(0.42f, handle.Progress, 0.001f, "句柄进度应跟随引擎请求");

            engine.ReleaseHeldAssetRequests();
            LoadingTestKit.Pump(package, 2);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.AreEqual(1f, handle.Progress, 0.001f, "完成后进度应为 1");

            Object.DestroyImmediate(asset);
        }
    }
}
