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
            Path.GetDirectoryName(Application.dataPath), "Library", "NextAssetTestFixtures", "RealEngine");

        /// <summary>交付目录：构建管线把清单、版本记录与包体都写在这里。</summary>
        private static string FixtureDirectory => Path.Combine(FixtureRoot, PackageVersion);

        /// <summary>
        /// 批处理播放模式（-nographics）下 Unity 会从 AssetBundle.LoadFromMemoryAsync 抛出
        /// 「Undefined thread priority」的原生 Assert 日志；它与被测行为无关，但会被测试框架判为失败。
        /// 只在本夹具内忽略失败日志，其余断言仍然生效。
        /// </summary>
        [SetUp]
        public void AllowEnvironmentAssertLogs()
        {
            LogAssert.ignoreFailingMessages = true;
        }

        [TearDown]
        public void RestoreLogAssertions()
        {
            LogAssert.ignoreFailingMessages = false;
        }

        public void Setup()
        {
#if UNITY_EDITOR
            try
            {
                CleanFixture();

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
                    OutputDirectory = FixtureRoot,
                    BuildTarget = EditorUserBuildSettings.activeBuildTarget,
                    Compression = EBundleCompression.LZ4,
                    FileNameStyle = EFileNameStyle.BundleName,
                    CleanOutput = true,
                    ClearBuildCache = true,
                };

                BuildResult result = BuildRunner.Run(parameters, BuildPipelineCatalog.AssetBundleName);
                if (!result.Success || result.Manifest == null)
                {
                    Assert.Fail("真机加载夹具构建失败：" + result.ErrorMessage);
                }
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
        }

        /// <summary>从夹具目录读回清单：版本记录 → 清单二进制，与运行期更新链路同一读法。</summary>
        private static PackageManifest LoadFixtureManifest(out string directory)
        {
            directory = FixtureDirectory;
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

        // 清单记录的包内键必须是包体里真实存在的资源键；否则真机加载必然失败。
        [Test]
        public void AC1_ManifestLoadKey_ExistsInsideBundle()
        {
            PackageManifest manifest = LoadFixtureManifest(out string directory);
            Assert.IsTrue(manifest.Assets.Length >= 2, "夹具应包含两个同名资源");

            string bundlePath = Path.Combine(directory, manifest.Bundles[0].GetFileName(manifest.OutputNameStyle));
            AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
            Assert.IsNotNull(bundle, "构建产物应能被引擎打开：" + bundlePath);
            try
            {
                string[] keys = bundle.GetAllAssetNames();
                Assert.IsNotEmpty(keys, "包体里应至少有一个资源键");
                for (int i = 0; i < manifest.Assets.Length; i++)
                {
                    string loadKey = manifest.Assets[i].AssetPath;
                    Assert.IsTrue(Array.IndexOf(keys, loadKey) >= 0,
                        "清单包内键 '" + loadKey + "' 不在包体的资源键里：[" + string.Join(", ", keys) + "]");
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
            Assert.IsTrue(manifest.Assets.Length >= 2, "夹具应包含两个同名资源");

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
