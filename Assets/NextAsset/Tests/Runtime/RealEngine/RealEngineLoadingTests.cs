using System;
using System.Collections;
using System.IO;
using NextAsset.FileAccess;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using UnityEditor;
#endif

namespace NextAsset.Loading.PlayMode.Tests
{
    /// <summary>
    /// 真机引擎路径的端到端覆盖：走真实收集与构建管线产出清单与包体，再用真实 AssetBundle 引擎加载。
    /// 夹具在进入播放模式前生成（IPrebuildSetup），因为播放模式下不允许构建 AssetBundle；
    /// 生成结果落在固定目录并由测试从磁盘读回，因为进入播模式会发生域重载，静态字段不保留。
    /// 不使用任何引擎替身——替身会掩盖包内加载键的歧义。
    /// </summary>
    [TestFixture]
    public sealed class RealEngineLoadingTests : IPrebuildSetup
    {
        private const string FixtureFolder = "Assets/NextAsset/Tests/Fixtures/DuplicateNames";
        private const string PackageName = "core";
        private const string PackageVersion = "1.0.0";

        /// <summary>夹具根目录：其下按构建约定分 `OutputCache` 与交付目录 `<版本>`。</summary>
        private static string FixtureRoot => Path.Combine(
            Path.GetDirectoryName(Application.dataPath), "Bundles", "NextAssetTestFixtures", "RealEngine");

        /// <summary>加密夹具根目录：与明文夹具同样的资源，构建期用 XorEncryptor 加密包体。</summary>
        private static string EncryptedFixtureRoot => Path.Combine(
            Path.GetDirectoryName(Application.dataPath), "Bundles", "NextAssetTestFixtures", "RealEngineEncrypted");

        /// <summary>默认管线的夹具根目录：默认管线改成 ScriptableBundle 后，真加载必须有它自己的产物。</summary>
        private static string ScriptedFixtureRoot => Path.Combine(
            Path.GetDirectoryName(Application.dataPath), "Bundles", "NextAssetTestFixtures", "RealEngineScripted");

        /// <summary>交付目录：构建管线把清单、版本记录与包体都写在这里。</summary>
        private static string FixtureDirectory => Path.Combine(FixtureRoot, PackageVersion);

        private const byte XorKey = 0x5A;

        private static string EncryptedFixtureDirectory => Path.Combine(EncryptedFixtureRoot, PackageVersion);

        private static string ScriptedFixtureDirectory => Path.Combine(ScriptedFixtureRoot, PackageVersion);

        public void Setup()
        {
#if UNITY_EDITOR
            try
            {
                CleanFixture();
                BuildFixture(FixtureRoot, null, BuildPipelineCatalog.AssetBundleName);

                // 加密夹具：构建期加密 + 运行期解密必须成对，否则包体无法被引擎识别。
                BuildFixture(EncryptedFixtureRoot, new XorEncryptor(XorKey), BuildPipelineCatalog.AssetBundleName);

                // 默认管线夹具：同一份资源走 ScriptableBundle 再产一份，用于真加载与产物对比。
                BuildFixture(ScriptedFixtureRoot, null, BuildPipelineCatalog.DefaultName);
            }
            catch (Exception exception)
            {
                Assert.Fail("真机加载夹具构建异常：" + exception);
            }
#endif
        }

        [OneTimeTearDown]
        public void TearDown()
        {
            CleanFixture();
        }

        private static void CleanFixture()
        {
            if (Directory.Exists(FixtureRoot))
            {
                Directory.Delete(FixtureRoot, true);
            }

            if (Directory.Exists(EncryptedFixtureRoot))
            {
                Directory.Delete(EncryptedFixtureRoot, true);
            }

            if (Directory.Exists(ScriptedFixtureRoot))
            {
                Directory.Delete(ScriptedFixtureRoot, true);
            }
        }

#if UNITY_EDITOR
        /// <summary>用指定的真机管线产出一个夹具；encryptor 为空表示不加密。</summary>
        private static void BuildFixture(string root, IBundleEncryptor encryptor, string pipelineName)
        {
            CollectorConfig config = ScriptableObject.CreateInstance<CollectorConfig>();
            CollectGroup group = config.AddGroup("duplicates");
            group.CollectPath = FixtureFolder;
            group.PackStrategy = EBundlePackStrategy.WholeFolder;
            group.AddressRule = EAddressRule.PathWithoutExtension;

            var context = new CollectorContext
            {
                Source = new AssetDatabaseCollectorSource(Path.GetDirectoryName(Application.dataPath)),
            };

            var parameters = new BuildParameters
            {
                Config = config,
                Context = context,
                PackageName = PackageName,
                PackageVersion = PackageVersion,
                OutputDirectory = root,
                BuildTarget = EditorUserBuildSettings.activeBuildTarget,
                Compression = EBundleCompression.LZ4,
                FileNameStyle = EFileNameStyle.BundleName,
                CleanOutput = true,
                ClearBuildCache = true,
                BundleEncryptor = encryptor,
            };

            BuildResult result = BuildRunner.Run(parameters, pipelineName);
            Assert.IsTrue(result.Success, "夹具构建失败（" + pipelineName + "）：" + result.ErrorMessage);
            Assert.IsNotNull(result.Manifest, "夹具构建未产出清单");
        }
#endif

        /// <summary>从夹具目录读回清单：版本记录 → 清单二进制，与运行期更新链路同一读法。</summary>
        private static PackageManifest LoadFixtureManifest(out string directory)
        {
            return LoadManifestFrom(FixtureDirectory, out directory);
        }

        private static PackageManifest LoadManifestFrom(string fixtureDirectory, out string directory)
        {
            directory = fixtureDirectory;
            Assert.IsTrue(Directory.Exists(directory), "夹具目录不存在：" + directory);

            var files = new BuiltinFileAccess(directory);
            var versionFile = files.ReadAllBytes(PackageFileNaming.GetPackageVersionFileName(PackageName));
            Assert.IsTrue(versionFile.Success, versionFile.Error);
            string version = System.Text.Encoding.UTF8.GetString(versionFile.Value).Trim();

            var manifestBytes = files.ReadAllBytes(PackageFileNaming.GetManifestBinaryFileName(PackageName, version));
            Assert.IsTrue(manifestBytes.Success, manifestBytes.Error);

            Assert.IsTrue(
                ManifestDeserializer.TryRead(manifestBytes.Value, ManifestReadOptions.Default, out PackageManifest manifest, out string error),
                error);
            return manifest;
        }

        // 清单记录的包内键必须能在包体里找到；否则真机加载必然失败。
        // 比对必须忽略大小写：内置 BuildPipeline 产出的包体资源键被编辑器统一小写，
        // 而清单刻意保留工程路径的原始大小写（写端见 ManifestWriter.GetLoadKey；SBP 产出的键也是原始大小写）。
        // 引擎侧 LoadAsset 对键不区分大小写，同一份夹具的 AC2/AC5 真加载通过即为证。
        [Test]
        public void AC1_ManifestLoadKey_ExistsInsideBundle()
        {
            PackageManifest manifest = LoadFixtureManifest(out string directory);
            Assert.IsTrue(manifest.Assets.Count >= 2, "夹具应包含两个同名资源");

            string bundlePath = Path.Combine(directory, manifest.Bundles[0].GetFileName(manifest.OutputNameStyle));
            AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
            Assert.IsNotNull(bundle, "构建产物应能被引擎打开：" + bundlePath);
            try
            {
                string[] keys = bundle.GetAllAssetNames();
                Assert.IsNotEmpty(keys, "包体里应至少有一个资源键");

                var loweredKeys = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
                for (int k = 0; k < keys.Length; k++)
                {
                    loweredKeys.Add(keys[k].ToLowerInvariant());
                }

                for (int i = 0; i < manifest.Assets.Count; i++)
                {
                    string loadKey = manifest.Assets[i].AssetPath;
                    StringAssert.StartsWith("Assets/", loadKey, "清单包内键必须是原始大小写的工程路径，不能被小写化");
                    Assert.IsTrue(loweredKeys.Contains(loadKey.ToLowerInvariant()),
                        "清单包内键 '" + loadKey + "' 不在包体的资源键里（忽略大小写后仍不匹配）：[" + string.Join(", ", keys) + "]");
                }
            }
            finally
            {
                bundle.Unload(true);
            }
        }

        // 同包内两个同名资源必须各自加载到自己的对象，而不是共用第一个（basename 键的静默错配）。
        [UnityTest]
        public IEnumerator AC2_SameBundleDuplicateNames_ResolveToOwnAsset()
        {
            PackageManifest manifest = LoadFixtureManifest(out string directory);
            Assert.IsTrue(manifest.Assets.Count >= 2, "夹具应包含两个同名资源");

            var files = new BuiltinFileAccess(directory);
            var package = new ResourcePackage("real", EPackageMode.Offline, manifest, files, null, null,
                LoadingSettings.Default);

            string addressA = manifest.Assets[0].Address;
            string addressB = manifest.Assets[1].Address;
            AssetHandle a = package.LoadAssetAsync(addressA, typeof(Texture2D), 100);
            AssetHandle b = package.LoadAssetAsync(addressB, typeof(Texture2D), 100);
            yield return Pump(package, a, b);

            Assert.IsTrue(a.IsSucceeded, a.Error);
            Assert.IsTrue(b.IsSucceeded, b.Error);
            Assert.IsNotNull(a.Asset);
            Assert.IsNotNull(b.Asset);
            Assert.AreNotSame(a.Asset, b.Asset,
                "同包内同名资源必须解析到各自的对象，而不是共用第一个（地址 " + addressA + " 与 " + addressB + "）");

            a.Release();
            b.Release();
            package.Destroy();
        }

        // 构建期加密 + 运行期解密必须成对：配对的密钥加载成功，错的密钥给出解密失败而不是「包创建失败」。
        [UnityTest]
        public IEnumerator AC3_EncryptedBuild_LoadsWithMatchingDecryptor()
        {
            PackageManifest manifest = LoadManifestFrom(EncryptedFixtureDirectory, out string directory);
            Assert.IsTrue(manifest.Assets.Count >= 1, "加密夹具应至少包含一个资源");

            // 先证明夹具确实是密文：未挂解密器时引擎无法识别包体。
            // 本地来源能交物理路径时引擎直接从文件读，失败文案是「读不出包体数据」；交不出路径时
            // 走字节、文案是「解压失败」。两种都来自引擎，这里都声明为期望，避免被判为未处理日志。
            LogAssert.Expect(
                LogType.Error,
                new System.Text.RegularExpressions.Regex("Failed to (decompress data|read data for the AssetBundle)"));

            var files = new BuiltinFileAccess(directory);
            var withoutDecryptor = new ResourcePackage(
                "enc-plain", EPackageMode.Offline, manifest, files, null, null, LoadingSettings.Default);
            AssetHandle plainHandle = withoutDecryptor.LoadAssetAsync(manifest.Assets[0].Address, typeof(Texture2D), 100);
            yield return Pump(withoutDecryptor, plainHandle);
            Assert.IsTrue(plainHandle.IsFailed, "未挂解密器时加密包体不应加载成功");
            withoutDecryptor.Destroy();
            plainHandle.Release();

            var withDecryptor = new ResourcePackage(
                "enc-ok", EPackageMode.Offline, manifest, files, null, null, LoadingSettings.Default, null,
                new XorDecryptor(XorKey));
            AssetHandle okHandle = withDecryptor.LoadAssetAsync(manifest.Assets[0].Address, typeof(Texture2D), 100);
            yield return Pump(withDecryptor, okHandle);
            Assert.IsTrue(okHandle.IsSucceeded, okHandle.Error);
            Assert.IsNotNull(okHandle.Asset);
            okHandle.Release();
            withDecryptor.Destroy();
        }

        // 错误的密钥必须给出可辨识的解密失败，而不是笼统的「包创建失败」。
        [UnityTest]
        public IEnumerator AC4_EncryptedBuild_WrongKey_ReportsDecryptFailure()
        {
            PackageManifest manifest = LoadManifestFrom(EncryptedFixtureDirectory, out string directory);
            var files = new BuiltinFileAccess(directory);
            var package = new ResourcePackage(
                "enc-bad", EPackageMode.Offline, manifest, files, null, null, LoadingSettings.Default, null,
                new FailingDecryptor());
            AssetHandle handle = package.LoadAssetAsync(manifest.Assets[0].Address, typeof(Texture2D), 100);
            yield return Pump(package, handle);

            Assert.IsTrue(handle.IsFailed);
            StringAssert.Contains("包解密失败", handle.Error);
            handle.Release();
            package.Destroy();
        }

        /// <summary>测试用异或加解密：只用于证明「构建期加密 ↔ 运行期解密」的装配是通的。</summary>
        private sealed class XorEncryptor : IBundleEncryptor
        {
            private readonly byte m_Key;

            public XorEncryptor(byte key)
            {
                m_Key = key;
            }

            public string DisplayName => "TestXor";

            public byte[] Encrypt(byte[] data)
            {
                var result = new byte[data.Length];
                for (int i = 0; i < data.Length; i++)
                {
                    result[i] = (byte)(data[i] ^ m_Key);
                }

                return result;
            }
        }

        private sealed class XorDecryptor : IBundleDecryptor
        {
            private readonly byte m_Key;

            public XorDecryptor(byte key)
            {
                m_Key = key;
            }

            public bool TryDecrypt(string bundleName, byte[] cipher, out byte[] plain, out string error)
            {
                plain = new byte[cipher.Length];
                for (int i = 0; i < cipher.Length; i++)
                {
                    plain[i] = (byte)(cipher[i] ^ m_Key);
                }

                error = string.Empty;
                return true;
            }
        }

        private sealed class FailingDecryptor : IBundleDecryptor
        {
            public bool TryDecrypt(string bundleName, byte[] cipher, out byte[] plain, out string error)
            {
                plain = null;
                error = "测试用解密器拒绝解密";
                return false;
            }
        }

        // 预热后正式加载不再读盘：说明 EnsureBundleAsync 确实把包体提前读进了缓存。
        [UnityTest]
        public IEnumerator AC5_EnsureBundle_PreloadsPayloadSoLoadSkipsDisk()
        {
            PackageManifest manifest = LoadFixtureManifest(out string directory);
            var files = new BuiltinFileAccess(directory);
            var package = new ResourcePackage("preload", EPackageMode.Offline, manifest, files, null, null,
                LoadingSettings.Default);

            string address = manifest.Assets[0].Address;
            long before = package.GetDownloadSize(address);
            Assert.GreaterOrEqual(before, 0L, "体积估算不得为负");

            EnsureBundleOperation ensure = package.EnsureBundleAsync(address, 100);
            yield return PumpUntil(package, () => ensure.IsDone);
            Assert.IsTrue(ensure.IsSucceeded, ensure.Error);
            Assert.IsTrue(ensure.IsReady);

            int readsAfterPreload = package.Cache.DiskReadCount;
            AssetHandle handle = package.LoadAssetAsync(address, typeof(Texture2D), 100);
            yield return PumpUntil(package, () => handle.IsDone);

            Assert.IsTrue(handle.IsSucceeded, handle.Error);
            Assert.AreEqual(readsAfterPreload, package.Cache.DiskReadCount, "预热后正式加载不应再读盘");

            handle.Release();
            package.Destroy();
        }

        // 默认管线（ScriptableBundle）产出的包体必须能被引擎打开，且清单里的包内键确实在包内。
        // 这条不依赖任何替身：夹具由真构建产出，这里只读磁盘并调引擎。
        [Test]
        public void AC6_DefaultPipeline_ProducesBundlesWhoseKeysMatchManifest()
        {
            Assert.AreEqual(
                BuildPipelineCatalog.ScriptableBundleName,
                BuildPipelineCatalog.DefaultName,
                "夹具根目录 RealEngineScripted 只对默认管线有意义");

            PackageManifest manifest = LoadManifestFrom(ScriptedFixtureDirectory, out string directory);
            Assert.IsNotEmpty(manifest.Bundles, "默认管线夹具应至少产出一个包体");
            Assert.IsNotEmpty(manifest.Assets, "默认管线夹具应至少包含一个资源");

            for (int i = 0; i < manifest.Bundles.Count; i++)
            {
                string bundlePath = Path.Combine(directory, manifest.Bundles[i].GetFileName(manifest.OutputNameStyle));
                Assert.IsTrue(File.Exists(bundlePath), "清单登记的包体不存在：" + bundlePath);

                AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
                Assert.IsNotNull(bundle, "默认管线产出的包体无法被引擎打开：" + bundlePath);
                try
                {
                    string[] keys = bundle.GetAllAssetNames();
                    Assert.IsNotEmpty(keys, "包体内没有资源键：" + bundlePath);
                    for (int a = 0; a < manifest.Assets.Count; a++)
                    {
                        if (manifest.Assets[a].BundleIndex != i)
                        {
                            continue;
                        }

                        string loadKey = manifest.Assets[a].AssetPath;
                        Assert.IsTrue(Array.IndexOf(keys, loadKey) >= 0,
                            "清单包内键 '" + loadKey + "' 不在包体资源键里：[" + string.Join(", ", keys) + "]");
                    }
                }
                finally
                {
                    bundle.Unload(true);
                }
            }
        }

        // 默认管线的产物必须能走完运行时的整条加载链（清单 → 包体 → 资源），而不只是「能被引擎打开」。
        [UnityTest]
        public IEnumerator AC7_DefaultPipeline_LoadsThroughResourcePackage()
        {
            PackageManifest manifest = LoadManifestFrom(ScriptedFixtureDirectory, out string directory);
            var files = new BuiltinFileAccess(directory);
            var package = new ResourcePackage("scripted", EPackageMode.Offline, manifest, files, null, null,
                LoadingSettings.Default);

            string addressA = manifest.Assets[0].Address;
            string addressB = manifest.Assets[1].Address;
            AssetHandle a = package.LoadAssetAsync(addressA, typeof(Texture2D), 100);
            AssetHandle b = package.LoadAssetAsync(addressB, typeof(Texture2D), 100);
            yield return Pump(package, a, b);

            Assert.IsTrue(a.IsSucceeded, a.Error);
            Assert.IsTrue(b.IsSucceeded, b.Error);
            Assert.IsNotNull(a.Asset);
            Assert.IsNotNull(b.Asset);
            Assert.AreNotSame(a.Asset, b.Asset, "同名资源在默认管线产物里也必须各自解析");

            a.Release();
            b.Release();
            package.Destroy();
        }

        // 两条真机管线对同一份输入应给出同一套包名与地址：这是「产物可互换」对外的部分，
        // 字节不可能逐字相等（各自序列化不同），但清单契约必须一致。
        [Test]
        public void AC8_BothPipelines_AgreeOnBundleNamesAndAddresses()
        {
            PackageManifest builtin = LoadFixtureManifest(out _);
            PackageManifest scripted = LoadManifestFrom(ScriptedFixtureDirectory, out _);

            var builtinBundles = new System.Collections.Generic.List<string>();
            for (int i = 0; i < builtin.Bundles.Count; i++)
            {
                builtinBundles.Add(builtin.Bundles[i].BundleName);
            }

            var scriptedBundles = new System.Collections.Generic.List<string>();
            for (int i = 0; i < scripted.Bundles.Count; i++)
            {
                scriptedBundles.Add(scripted.Bundles[i].BundleName);
            }

            builtinBundles.Sort(StringComparer.Ordinal);
            scriptedBundles.Sort(StringComparer.Ordinal);
            CollectionAssert.AreEqual(builtinBundles, scriptedBundles, "两条管线的包名集合必须一致");

            var builtinAddresses = new System.Collections.Generic.List<string>();
            for (int i = 0; i < builtin.Assets.Count; i++)
            {
                builtinAddresses.Add(builtin.Assets[i].Address);
            }

            var scriptedAddresses = new System.Collections.Generic.List<string>();
            for (int i = 0; i < scripted.Assets.Count; i++)
            {
                scriptedAddresses.Add(scripted.Assets[i].Address);
            }

            builtinAddresses.Sort(StringComparer.Ordinal);
            scriptedAddresses.Sort(StringComparer.Ordinal);
            CollectionAssert.AreEqual(builtinAddresses, scriptedAddresses, "两条管线的地址集合必须一致");
        }

        private static IEnumerator PumpUntil(ResourcePackage package, Func<bool> condition)
        {
            float deadline = Time.realtimeSinceStartup + 30f;
            while (Time.realtimeSinceStartup < deadline && !condition())
            {
                package.Tick();
                yield return null;
            }
        }

        private static IEnumerator Pump(ResourcePackage package, params HandleBase[] handles)
        {
            float deadline = Time.realtimeSinceStartup + 30f;
            while (Time.realtimeSinceStartup < deadline)
            {
                package.Tick();
                bool allDone = true;
                for (int i = 0; i < handles.Length; i++)
                {
                    if (!handles[i].IsDone)
                    {
                        allDone = false;
                        break;
                    }
                }

                if (allDone)
                {
                    yield break;
                }

                yield return null;
            }
        }
    }
}
