using System;
using System.Collections.Generic;
using NextAsset.Loading;
using NextAsset.Manifest;
using NextAsset.FileAccess;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 活跃集的行为契约：每帧只推进「还没解析」的提供者，已解析的不许再被遍历，
    /// 但共享、迟到句柄与释放回收都不能因此退化。
    /// 计时在 TickBenchmarkTests 里；这里只钉住行为，让 P2 的优化有可证伪的边界。
    /// </summary>
    [TestFixture]
    public sealed class ProviderActiveSetTests
    {
        private static readonly Texture2D s_Result = new Texture2D(1, 1);

        // 全部解析完成后活跃集必须清空：这是 P2 收益的来源，也是「不清空」最容易悄悄回归的地方。
        [Test]
        public void ActiveSet_AfterAllResolved_IsEmpty()
        {
            ResourcePackage package = Build(200, out List<AssetHandle> handles, out _, holdRequests: false);

            Assert.AreEqual(0, package.ActiveProviderCount, "已解析的提供者不应留在活跃集里");
            Assert.AreEqual(200, package.ProviderCount, "已解析的提供者仍要留在共享表里供迟到句柄复用");

            Release(handles, package);
        }

        // 在途的提供者必须留在活跃集：丢了它们，进度不再更新，完成也不会被消费。
        [Test]
        public void ActiveSet_PendingProvidersStayActive()
        {
            ResourcePackage package = Build(20, out List<AssetHandle> handles, out FakeEngine engine, holdRequests: true);

            Assert.AreEqual(20, package.ActiveProviderCount, "在途提供者必须全部在活跃集里");

            engine.SetAssetRequestProgress(0.5f);
            package.Tick();
            Assert.AreEqual(0.5f, handles[0].Progress, 0.001f, "在途提供者的进度仍要每帧同步到句柄");
            Assert.AreEqual(20, package.ActiveProviderCount);

            Release(handles, package);
        }

        // 解析前释放：提供者被销毁，活跃集与共享表都必须立刻不再持有它。
        [Test]
        public void ActiveSet_ReleasedBeforeResolved_LeavesNothing()
        {
            ResourcePackage package = Build(20, out List<AssetHandle> handles, out _, holdRequests: true);

            Release(handles);

            Assert.AreEqual(0, package.ActiveProviderCount, "已释放的提供者必须离开活跃集");
            Assert.AreEqual(0, package.ProviderCount, "已释放的提供者必须离开共享表");

            package.Tick();
            Assert.AreEqual(0, package.ActiveProviderCount);

            package.Destroy();
        }

        // 解析后释放：共享表的回收不能依赖「下一帧扫一遍」，否则空闲包每次释放都要等一帧才干净。
        [Test]
        public void ActiveSet_ReleasedAfterResolved_LeavesNoProviderWithoutTick()
        {
            ResourcePackage package = Build(5, out List<AssetHandle> handles, out _, holdRequests: false);

            Release(handles);

            Assert.AreEqual(0, package.ProviderCount, "释放最后一个句柄后共享表应立刻清空，不依赖 Tick");
            Assert.AreEqual(0, package.ActiveProviderCount);

            package.Destroy();
        }

        // 活跃集清空之后新发起的加载仍要能被推进：不留「只在第一轮有效」的隐性前提。
        [Test]
        public void ActiveSet_NewLoadAfterIdle_Resolves()
        {
            ResourcePackage package = Build(10, out List<AssetHandle> handles, out _, holdRequests: false);
            Release(handles);

            AssetHandle late = package.LoadAssetAsync("addr/0", typeof(Texture2D), 100);
            Tick(package, 20);

            Assert.IsTrue(late.IsSucceeded, late.Error);
            Assert.AreEqual(0, package.ActiveProviderCount);

            late.Release();
            package.Destroy();
        }

        // 失败是终态：解析失败（寻址不到）同样不能留在活跃集里被每帧重试。
        [Test]
        public void ActiveSet_FailedProviderIsNotRetriedEveryFrame()
        {
            ResourcePackage package = Build(1, out List<AssetHandle> handles, out _, holdRequests: false);

            AssetHandle missing = package.LoadAssetAsync("missing/addr", typeof(Texture2D), 100);
            Tick(package, 5);

            Assert.IsTrue(missing.IsFailed, "寻址不到的资源应被判失败");
            Assert.AreEqual(0, package.ActiveProviderCount, "失败的提供者不应留在活跃集里");

            missing.Release();
            Release(handles, package);
        }


        private static void Tick(ResourcePackage package, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                package.Tick();
            }
        }

        /// <summary>夹具：count 个资源挂在单个包体上，默认全部解析完成。</summary>
        private static ResourcePackage Build(
            int count, out List<AssetHandle> handles, out FakeEngine fake, bool holdRequests)
        {
            handles = new List<AssetHandle>(count);
            var assets = new List<AssetEntry>(count);
            var addresses = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                string address = "addr/" + i;
                addresses.Add(address);
                assets.Add(new AssetEntry(address, 0, "asset" + i, Array.Empty<int>()));
            }

            var bundles = new[]
            {
                new BundleEntry("bundle-0", "hash0", 1u, 4L, addresses.ToArray(), new[] { "base" }),
            };

            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets.ToArray(), bundles);
            manifest.BuildIndices();

            var files = new FakeFileAccess();
            files.Add("bundle-0", new byte[] { 1, 2, 3, 4 });

            var engine = new FakeEngine { HoldAssetRequests = holdRequests, MainResult = s_Result };
            fake = engine;

            var package = new ResourcePackage(
                "core", EPackageMode.Offline, manifest, files, null, engine,
                new LoadingSettings(30.0, NextAsset.Utility.NextAssetSettings.Default));

            for (int i = 0; i < count; i++)
            {
                handles.Add(package.LoadAssetAsync("addr/" + i, typeof(Texture2D), 100));
            }

            Tick(package, 5);
            return package;
        }

        private static void Release(List<AssetHandle> handles)
        {
            for (int i = 0; i < handles.Count; i++)
            {
                handles[i].Release();
            }

            handles.Clear();
        }

        private static void Release(List<AssetHandle> handles, ResourcePackage package)
        {
            Release(handles);
            package.Destroy();
        }
    }
}
