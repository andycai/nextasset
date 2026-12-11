using System;
using System.Collections.Generic;
using NextAsset.Loading;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 缓存清理筛选：按标签或寻址键只清命中的包体，筛选只收窄范围，不放宽「在用不删」的安全边界。
    /// </summary>
    [TestFixture]
    public class CacheClearFilterTests
    {
        private const string UiBundle = "ui.bundle";
        private const string ArtBundle = "art.bundle";

        private static PackageManifest Manifest()
        {
            var assets = new[]
            {
                new AssetEntry("addr/ui", 0, UiBundle, new int[0]),
                new AssetEntry("addr/art", 1, ArtBundle, new int[0]),
            };
            var bundles = new[]
            {
                new BundleEntry(UiBundle, "h", 0u, 4L, new[] { "addr/ui" }, new[] { "ui" }),
                new BundleEntry(ArtBundle, "h", 0u, 4L, new[] { "addr/art" }, new[] { "art" }),
            };
            return new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets, bundles);
        }

        private static ResourcePackage NewDiskPackage(out FakeFileAccess writable)
        {
            writable = new FakeFileAccess();
            writable.Add(UiBundle, new byte[4]);
            writable.Add(ArtBundle, new byte[4]);
            writable.Add("stale.bundle", new byte[4]);
            return new ResourcePackage(
                "core", EPackageMode.Online, Manifest(), null, writable, new FakeEngine(), LoadingSettings.Default);
        }

        private static void Pump(AsyncOperation.AsyncOperationBase operation)
        {
            for (int i = 0; i < 200 && !operation.IsDone; i++)
            {
                AsyncOperation.AsyncOperationSystem.Tick();
            }
        }

        private static void PumpUntil(ResourcePackage package, Func<bool> condition)
        {
            for (int i = 0; i < 200 && !condition(); i++)
            {
                package.Tick();
            }
        }

        // AC-1：按标签清理磁盘，只删该标签的包体文件，其余包体与旧版本残留都不动。
        [Test]
        public void AC1_ByTag_Disk_DeletesOnlyTaggedBundles()
        {
            ResourcePackage package = NewDiskPackage(out FakeFileAccess writable);

            ClearCacheOperation clear = package.ClearCacheAsync(ECacheClearScope.Disk, CacheClearFilter.ByTags("art"));
            Pump(clear);

            Assert.IsTrue(clear.IsSucceeded, clear.Error);
            Assert.AreEqual(1, clear.DeletedFiles);
            Assert.IsFalse(writable.Exists(ArtBundle), "命中标签的包体必须被删除");
            Assert.IsTrue(writable.Exists(UiBundle), "未命中标签的包体不得删除");
            Assert.IsTrue(writable.Exists("stale.bundle"), "带筛选时不得顺手清掉筛选范围外的旧文件");
            package.Destroy();
        }

        // AC-2：按寻址键清理磁盘，删的是该地址所属的包体。
        [Test]
        public void AC2_ByAddress_Disk_DeletesOwningBundle()
        {
            ResourcePackage package = NewDiskPackage(out FakeFileAccess writable);

            ClearCacheOperation clear = package.ClearCacheAsync(
                ECacheClearScope.Disk, CacheClearFilter.ByAddresses("addr/ui"));
            Pump(clear);

            Assert.IsTrue(clear.IsSucceeded, clear.Error);
            Assert.AreEqual(1, clear.DeletedFiles);
            Assert.IsFalse(writable.Exists(UiBundle), "地址所属包体必须删除");
            Assert.IsTrue(writable.Exists(ArtBundle));
            package.Destroy();
        }

        // AC-3：带筛选的内存清理只释放命中的、引用归零的包体；未命中的包体保持已加载。
        [Test]
        public void AC3_ByTag_Memory_ReleasesOnlyTaggedBundles()
        {
            var files = new FakeFileAccess();
            files.Add(UiBundle, new byte[] { 1, 2, 3, 4 });
            files.Add(ArtBundle, new byte[] { 5, 6, 7, 8 });
            var engine = new FakeEngine();
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, Manifest(), files, null, engine, LoadingSettings.Default);

            AssetHandle ui = package.LoadAssetAsync("addr/ui", null, 100);
            AssetHandle art = package.LoadAssetAsync("addr/art", null, 100);
            PumpUntil(package, () => ui.IsDone && art.IsDone);
            Assert.IsTrue(ui.IsSucceeded, ui.Error);
            Assert.IsTrue(art.IsSucceeded, art.Error);
            ui.Release();
            art.Release();

            int readsBefore = files.ReadCount;
            ClearCacheOperation clear = package.ClearCacheAsync(ECacheClearScope.Memory, CacheClearFilter.ByTags("ui"));
            Pump(clear);

            Assert.IsTrue(clear.IsSucceeded, clear.Error);
            Assert.AreEqual(1, clear.ReleasedBundles, "只释放命中标签且引用归零的包体");

            AssetHandle uiAgain = package.LoadAssetAsync("addr/ui", null, 100);
            PumpUntil(package, () => uiAgain.IsDone);
            Assert.IsTrue(uiAgain.IsSucceeded, uiAgain.Error);
            Assert.Greater(files.ReadCount, readsBefore, "被释放的包体再次加载必须重新读盘");

            int readsAfterUi = files.ReadCount;
            AssetHandle artAgain = package.LoadAssetAsync("addr/art", null, 100);
            PumpUntil(package, () => artAgain.IsDone);
            Assert.IsTrue(artAgain.IsSucceeded, artAgain.Error);
            Assert.AreEqual(readsAfterUi, files.ReadCount, "未命中的包体必须仍在内存里，不重新读盘");

            uiAgain.Release();
            artAgain.Release();
            package.Destroy();
        }

        // AC-4：空筛选与旧调用完全一致——磁盘清理回收全部旧版本残留。
        [Test]
        public void AC4_EmptyFilter_KeepsLegacyBehavior()
        {
            ResourcePackage package = NewDiskPackage(out FakeFileAccess writable);

            ClearCacheOperation clear = package.ClearCacheAsync(ECacheClearScope.Disk, new CacheClearFilter());
            Pump(clear);

            Assert.IsTrue(clear.IsSucceeded, clear.Error);
            Assert.AreEqual(1, clear.DeletedFiles);
            Assert.IsFalse(writable.Exists("stale.bundle"), "空筛选等价于清理全部旧文件");
            Assert.IsTrue(writable.Exists(UiBundle));
            Assert.IsTrue(writable.Exists(ArtBundle));
            package.Destroy();
        }

        // AC-5（负向）：清单里没有的地址不产生任何删除，也不把清理判失败。
        [Test]
        public void AC5_UnknownAddress_DeletesNothingAndSucceeds()
        {
            ResourcePackage package = NewDiskPackage(out FakeFileAccess writable);

            ClearCacheOperation clear = package.ClearCacheAsync(
                ECacheClearScope.Disk, CacheClearFilter.ByAddresses("addr/does-not-exist"));
            Pump(clear);

            Assert.IsTrue(clear.IsSucceeded, clear.Error);
            Assert.AreEqual(0, clear.DeletedFiles);
            Assert.IsTrue(writable.Exists(UiBundle));
            Assert.IsTrue(writable.Exists(ArtBundle));
            Assert.IsTrue(writable.Exists("stale.bundle"));
            package.Destroy();
        }

        // AC-6（负向）：命中筛选但仍在使用的包体不删——筛选不是强拆的理由。
        [Test]
        public void AC6_InUseBundle_IsNotDeleted()
        {
            ResourcePackage package = NewDiskPackage(out FakeFileAccess writable);

            AssetHandle handle = package.LoadAssetAsync("addr/ui", null, 100);
            PumpUntil(package, () => handle.IsDone);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);

            ClearCacheOperation clear = package.ClearCacheAsync(ECacheClearScope.Disk, CacheClearFilter.ByTags("ui"));
            Pump(clear);

            Assert.IsTrue(clear.IsSucceeded, clear.Error);
            Assert.AreEqual(0, clear.DeletedFiles, "在用的包体文件不得删除");
            Assert.IsTrue(writable.Exists(UiBundle));

            handle.Release();
            package.Destroy();
        }
    }
}
