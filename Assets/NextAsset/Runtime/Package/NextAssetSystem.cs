using System;
using System.Collections.Generic;
using NextAsset.FileAccess;
using NextAsset.Manifest;

namespace NextAsset.Loading
{
    /// <summary>全局包注册表与驱动入口：宿主每帧调用 <see cref="Tick"/> 推进各包的加载准入、请求消费与延迟卸载。</summary>
    public static class NextAssetSystem
    {
        private static readonly Dictionary<string, ResourcePackage> s_Packages =
            new Dictionary<string, ResourcePackage>(StringComparer.Ordinal);

        /// <summary>
        /// 遍历用的复用缓冲区：Tick 与 DestroyAll 每帧调用，不能每次 new 一个列表。
        /// 复用它意味着这两个方法不可重入——它们本来就只在主线程的同一帧里被调用。
        /// </summary>
        private static readonly List<ResourcePackage> s_TickBuffer = new List<ResourcePackage>();

        public static int PackageCount => s_Packages.Count;

        public static ResourcePackage GetPackage(string packageName)
        {
            if (string.IsNullOrEmpty(packageName))
            {
                return null;
            }

            return s_Packages.TryGetValue(packageName, out ResourcePackage package) ? package : null;
        }

        /// <summary>创建包；同一包名已存在时返回既有实例并返回假。</summary>
        public static bool TryCreatePackage(
            string packageName,
            EPackageMode mode,
            PackageManifest manifest,
            IFileAccess readOnly,
            IFileAccess writable,
            IAssetEngine engine,
            LoadingSettings settings,
            out ResourcePackage package,
            out string error,
            IBundleDecryptor bundleDecryptor = null,
            IBundlePayloadProvider payloadProvider = null)
        {
            package = null;
            error = string.Empty;

            if (string.IsNullOrEmpty(packageName))
            {
                error = "包名不得为空";
                return false;
            }

            if (s_Packages.TryGetValue(packageName, out ResourcePackage existing))
            {
                package = existing;
                return false;
            }

            package = new ResourcePackage(
                packageName, mode, manifest, readOnly, writable, engine, settings, null, bundleDecryptor, payloadProvider);
            s_Packages[packageName] = package;
            return true;
        }

        /// <summary>创建包；同一包名已存在时返回既有实例。</summary>
        public static ResourcePackage CreatePackage(
            string packageName,
            EPackageMode mode,
            PackageManifest manifest,
            IFileAccess readOnly,
            IFileAccess writable,
            IAssetEngine engine,
            LoadingSettings settings,
            IBundleDecryptor bundleDecryptor = null,
            IBundlePayloadProvider payloadProvider = null)
        {
            TryCreatePackage(packageName, mode, manifest, readOnly, writable, engine, settings,
                out ResourcePackage package, out _, bundleDecryptor, payloadProvider);
            return package;
        }

        public static bool DestroyPackage(string packageName)
        {
            if (string.IsNullOrEmpty(packageName) || !s_Packages.TryGetValue(packageName, out ResourcePackage package))
            {
                return false;
            }

            package.Destroy();
            s_Packages.Remove(packageName);
            return true;
        }

        public static void DestroyAll()
        {
            CopyPackagesToBuffer();
            for (int i = 0; i < s_TickBuffer.Count; i++)
            {
                s_TickBuffer[i].Destroy();
            }

            s_TickBuffer.Clear();
            s_Packages.Clear();
        }

        public static void Tick()
        {
            CopyPackagesToBuffer();
            for (int i = 0; i < s_TickBuffer.Count; i++)
            {
                s_TickBuffer[i].Tick();
            }

            s_TickBuffer.Clear();
        }

        /// <summary>
        /// 把当前包复制到复用缓冲区：Tick 过程中包可能被销毁（回调里 Destroy),
        /// 直接遍历字典会在修改时抛异常，因此先快照——但快照本身不能每帧分配。
        /// </summary>
        private static void CopyPackagesToBuffer()
        {
            s_TickBuffer.Clear();
            foreach (ResourcePackage package in s_Packages.Values)
            {
                s_TickBuffer.Add(package);
            }
        }
    }
}
