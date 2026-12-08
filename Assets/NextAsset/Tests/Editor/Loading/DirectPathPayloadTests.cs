using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 本地包体的路径读取：包体就在本机、且没有挂解密器时，加载器把物理路径交给引擎，
    /// 不再把整包读进托管数组。字节供给口没有消失，只是变成了「拿不到路径时」的兜底。
    /// </summary>
    [TestFixture]
    public class DirectPathPayloadTests
    {
        private string m_BuiltinRoot;
        private string m_WritableRoot;

        [SetUp]
        public void SetUp()
        {
            m_BuiltinRoot = TempDir("builtin");
            m_WritableRoot = TempDir("writable");
        }

        [TearDown]
        public void TearDown()
        {
            DeleteDir(m_BuiltinRoot);
            DeleteDir(m_WritableRoot);
        }

        // 同名的已下载包体必须盖住内置的那份：取值顺序与字节供给口一致。
        [Test]
        public void TryGetPhysicalPath_PrefersTheWritableCopyOverTheBuiltinOne()
        {
            WriteFile(m_BuiltinRoot, "bundle-a", new byte[] { 1, 2, 3, 4 });
            WriteFile(m_WritableRoot, "bundle-a", new byte[] { 5, 6, 7, 8 });
            var provider = new FileAccessPayloadProvider(
                new BuiltinFileAccess(m_BuiltinRoot), new CountingAccess(new SandboxFileAccess(m_WritableRoot, "core")));

            Assert.IsTrue(provider.TryGetPhysicalPath("bundle-a", out string path), "可写来源命中时应交出路径");
            Assert.AreEqual(PhysicalPath(m_WritableRoot, "bundle-a"), path);

            File.Delete(PhysicalPath(m_WritableRoot, "bundle-a"));
            Assert.IsTrue(provider.TryGetPhysicalPath("bundle-a", out path), "可写来源没有时才回落到内置那份");
            Assert.AreEqual(PhysicalPath(m_BuiltinRoot, "bundle-a"), path);

            File.Delete(PhysicalPath(m_BuiltinRoot, "bundle-a"));
            Assert.IsFalse(provider.TryGetPhysicalPath("bundle-a", out path), "文件不在时不得交出一条不存在的路径");
            Assert.IsNull(path);
        }

        // 来源自己会解密时不能交出路径：路径给出去的是密文，引擎按密文读只会报「包体损坏」。
        [Test]
        public void TryGetPhysicalPath_RefusesASourceThatDecryptsOnRead()
        {
            WriteFile(m_WritableRoot, "bundle-a", new byte[] { 1, 2, 3, 4 });
            var sandbox = new SandboxFileAccess(m_WritableRoot, "core");
            sandbox.SetDecryptor(new IdentityDecryptor());
            var provider = new FileAccessPayloadProvider(null, sandbox);

            Assert.IsFalse(provider.TryGetPhysicalPath("bundle-a", out string path), "会解密的来源不得交出路径");
            Assert.IsNull(path);
        }

        // 路径可用时：引擎按路径建包，包体一次也不会被读进托管数组。
        [Test]
        public void Load_UsesTheEnginePathRouteWithoutReadingBytes()
        {
            WriteFile(m_WritableRoot, "bundle-a", new byte[] { 1, 2, 3, 4 });
            var files = new CountingAccess(new SandboxFileAccess(m_WritableRoot, "core"));
            var engine = new FakeEngine();
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, Manifest("bundle-a"), files, null, engine, LoadingSettings.Default);

            AssetHandle handle = package.LoadAssetAsync("addr/0", null, 100);
            PumpUntil(package, () => handle.IsDone);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.AreEqual(0, files.ReadCount, "路径可用时不得把包体读进托管数组");
            Assert.AreEqual(0, engine.CreateBundleCount, "路径可用时不该走字节建包");
            Assert.AreEqual(
                new[] { PhysicalPath(m_WritableRoot, "bundle-a") + "|bundle-a" },
                engine.BundlePaths.ToArray(),
                "引擎应收到物理路径");

            handle.Release();
            package.Destroy();
        }

        // 挂了任何解密器都不能把密文路径交出去：解密需要明文，只能走字节供给口。
        [Test]
        public void Load_FallsBackToBytesWhenADecryptorIsMounted()
        {
            WriteFile(m_WritableRoot, "bundle-a", new byte[] { 1, 2, 3, 4 });
            var files = new CountingAccess(new SandboxFileAccess(m_WritableRoot, "core"));
            var engine = new FakeEngine();
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, Manifest("bundle-a"), files, null, engine, LoadingSettings.Default,
                bundleDecryptor: new IdentityDecryptor());

            AssetHandle handle = package.LoadAssetAsync("addr/0", null, 100);
            PumpUntil(package, () => handle.IsDone);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.Greater(files.ReadCount, 0, "挂了解密器就必须读出字节再交给引擎");
            Assert.AreEqual(1, engine.CreateBundleCount);
            Assert.IsEmpty(engine.BundlePaths, "挂了解密器时不得把密文路径交给引擎");

            handle.Release();
            package.Destroy();
        }

        // 来源不能交物理路径（例如平台桥接来源）时，行为与之前一致：照字节走。
        [Test]
        public void Load_FallsBackToBytesWhenTheSourceHasNoPhysicalPath()
        {
            var files = new MemoryAccess();
            files.Seed("bundle-a", new byte[] { 1, 2, 3, 4 });
            var engine = new FakeEngine();
            var package = new ResourcePackage(
                "core", EPackageMode.Offline, Manifest("bundle-a"), files, null, engine, LoadingSettings.Default);

            AssetHandle handle = package.LoadAssetAsync("addr/0", null, 100);
            PumpUntil(package, () => handle.IsDone);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.AreEqual(1, engine.CreateBundleCount);
            Assert.IsEmpty(engine.BundlePaths);

            handle.Release();
            package.Destroy();
        }

        private static PackageManifest Manifest(params string[] bundleNames)
        {
            var assets = new List<AssetEntry>();
            var bundles = new List<BundleEntry>();
            for (int i = 0; i < bundleNames.Length; i++)
            {
                string address = "addr/" + i;
                assets.Add(new AssetEntry(address, i, bundleNames[i], new int[0]));
                bundles.Add(new BundleEntry(bundleNames[i], "h", 1u, 4L, new[] { address }, new[] { "base" }));
            }

            return new PackageManifest(PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets.ToArray(), bundles.ToArray());
        }

        private static void PumpUntil(ResourcePackage package, Func<bool> condition)
        {
            for (int i = 0; i < 400 && !condition(); i++)
            {
                package.Tick();
            }
        }

        private static string TempDir(string kind)
        {
            string path = Path.Combine(
                Path.GetTempPath(), "NextAssetDirectPath", kind + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void DeleteDir(string path)
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }

        private static string PhysicalPath(string root, string fileName)
        {
            return Path.GetFullPath(Path.Combine(root, fileName));
        }

        private static void WriteFile(string root, string fileName, byte[] data)
        {
            File.WriteAllBytes(PhysicalPath(root, fileName), data);
        }

        /// <summary>真实文件来源的计数装饰：只关心「有没有被读」，其余全部转发。</summary>
        private sealed class CountingAccess : IFileAccess, IPhysicalPathProvider
        {
            private readonly IFileAccess m_Inner;
            private readonly IPhysicalPathProvider m_Paths;

            public CountingAccess(IFileAccess inner)
            {
                m_Inner = inner;
                m_Paths = inner as IPhysicalPathProvider;
            }

            public int ReadCount { get; private set; }

            public bool Exists(string path)
            {
                return m_Inner.Exists(path);
            }

            public FileAccessResult<byte[]> ReadAllBytes(string path)
            {
                ReadCount++;
                return m_Inner.ReadAllBytes(path);
            }

            public FileAccessResult<Stream> OpenRead(string path)
            {
                ReadCount++;
                return m_Inner.OpenRead(path);
            }

            public FileAccessResult WriteAllBytes(string path, byte[] data)
            {
                return m_Inner.WriteAllBytes(path, data);
            }

            public FileAccessResult Delete(string path)
            {
                return m_Inner.Delete(path);
            }

            public IReadOnlyList<string> ListFiles(string path)
            {
                return m_Inner.ListFiles(path);
            }

            public FileAccessResult<long> GetSize(string path)
            {
                return m_Inner.GetSize(path);
            }

            public bool TryGetPhysicalPath(string path, out string fullPath, out string error)
            {
                if (m_Paths == null)
                {
                    fullPath = null;
                    error = "来源不支持物理路径";
                    return false;
                }

                return m_Paths.TryGetPhysicalPath(path, out fullPath, out error);
            }
        }

        /// <summary>把密文原样当地明文的解密器：这里只验「走字节」，不解密算法。</summary>
        private sealed class IdentityDecryptor : IBundleDecryptor
        {
            public bool TryDecrypt(string bundleName, byte[] cipher, out byte[] plain, out string error)
            {
                plain = cipher;
                error = string.Empty;
                return cipher != null;
            }
        }

        /// <summary>内存来源：不实现 IPhysicalPathProvider，用来验证「来源交不出路径时照字节走」。</summary>
        private sealed class MemoryAccess : IFileAccess
        {
            private readonly Dictionary<string, byte[]> m_Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            public void Seed(string path, byte[] data)
            {
                m_Files[path] = data;
            }

            public bool Exists(string path)
            {
                return m_Files.ContainsKey(path);
            }

            public FileAccessResult<byte[]> ReadAllBytes(string path)
            {
                return m_Files.TryGetValue(path, out byte[] data)
                    ? FileAccessResult<byte[]>.Ok(data)
                    : FileAccessResult<byte[]>.Fail("文件不存在: " + path);
            }

            public FileAccessResult<Stream> OpenRead(string path)
            {
                return FileAccessResult<Stream>.Fail("不支持");
            }

            public FileAccessResult WriteAllBytes(string path, byte[] data)
            {
                m_Files[path] = data;
                return FileAccessResult.Ok;
            }

            public FileAccessResult Delete(string path)
            {
                return m_Files.Remove(path) ? FileAccessResult.Ok : FileAccessResult.Fail("文件不存在");
            }

            public IReadOnlyList<string> ListFiles(string path)
            {
                return new List<string>(m_Files.Keys);
            }

            public FileAccessResult<long> GetSize(string path)
            {
                return m_Files.TryGetValue(path, out byte[] data)
                    ? FileAccessResult<long>.Ok(data.Length)
                    : FileAccessResult<long>.Fail("文件不存在: " + path);
            }
        }
    }
}
