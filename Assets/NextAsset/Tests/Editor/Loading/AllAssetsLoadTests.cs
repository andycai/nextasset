using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 整包资源句柄必须走引擎的整包接口：用子资源加载冒充时，清单里没有独立寻址键的资源永远拿不到。
    /// </summary>
    public sealed class AllAssetsLoadTests
    {
        [Test]
        public void AllAssetsHandle_UsesWholeBundleLoad()
        {
            var files = new FakeFileAccess();
            files.Add("atlas.bundle", new byte[] { 1, 2, 3, 4 });
            var engine = new FakeEngine();
            var a = ScriptableObject.CreateInstance<ScriptableObject>();
            var b = ScriptableObject.CreateInstance<ScriptableObject>();
            engine.MainResult = a;
            engine.SubResults = new Object[] { a, b };

            var entries = new[] { new AssetEntry("ui/icons", 0, "icons.png", "assets/ui/icons.png", new int[0]) };
            var bundles = new[] { new BundleEntry("atlas.bundle", "h", 4L, new[] { "ui/icons" }, new[] { "ui" }) };
            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", entries, bundles);
            manifest.BuildIndices();
            ResourcePackage package = LoadingTestKit.Package(
                EPackageMode.Online, manifest, engine, files, new LoadingSettings(30.0, NextAssetSettings.Default), "core", () => 100.0);

            AllAssetsHandle handle = package.LoadAllAssetsAsync("ui/icons", 100);
            LoadingTestKit.Pump(package, 4);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.AreEqual(1, engine.LoadAllCount, "整包句柄必须调用引擎的整包加载接口");
            Assert.AreEqual(2, handle.Count, "整包句柄应返回包内全部资源");

            Object.DestroyImmediate(a);
            Object.DestroyImmediate(b);
        }
    }
}
