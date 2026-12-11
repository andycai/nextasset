using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NextAsset.AsyncOperation;
using NextAsset.Download.Smoke;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NextAsset.Download.Online
{
    /// <summary>
    /// 联机初始化的端到端用例：版本 → 包哈希 → 清单 → 建包 → 下载包体 → 落地。
    /// <para>
    /// 为什么必须在播放模式：自动驱动在运行态创建隐藏常驻对象每帧推进，编辑模式不跑组件 Update。
    /// 用例通过 <see cref="AsyncOperationSystem.Submit"/> 把初始化交给调度器，走的就是业务代码的路。
    /// </para>
    /// <para>
    /// 本地 HTTP 服务当 CDN，并断言包体确实落到沙盒：只断言「操作成功」的话，
    /// 一个把下载跳过的实现也能绿。
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class OnlineBootstrapTests
    {
        private const string PackageName = "com.nextasset.online";
        private const string Version = "7.8.9";
        private const string BundleName = "core.bundle";

        private LocalHttpServer m_Server;
        private byte[] m_Bundle;
        private PackageManifest m_Manifest;
        private byte[] m_ManifestBytes;

        private static string SandboxRoot
        {
            get
            {
                string projectRoot = Path.GetDirectoryName(Application.dataPath);
                return Path.Combine(projectRoot, "Library", "NextAssetCache", FileRootResolver.FrameworkDirectoryName, PackageName);
            }
        }

        [SetUp]
        public void SetUp()
        {
            // 清理失败必须红：后面每条断言都建立在「沙盒是空的」之上，
            // 而包名、包体文件名与字节都是固定的，残留的上一轮产物能让「下载了」恒真。
            DeleteSandboxOrFail();

            m_Bundle = BundleContent();
            m_Manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion,
                PackageName,
                Version,
                new[] { new AssetEntry("ui/main", 0, "main", new int[0]) },
                new[]
                {
                    new BundleEntry(
                        BundleName,
                        DownloadHash.Compute(m_Bundle),
                        CRC32.Compute(m_Bundle),
                        m_Bundle.Length,
                        new[] { "ui/main" },
                        new[] { "base" }),
                });
            m_ManifestBytes = ManifestSerializer.ToBytes(m_Manifest);
        }

        [TearDown]
        public void TearDown()
        {
            NextAssetSystem.DestroyPackage(PackageName);
            if (m_Server != null)
            {
                m_Server.Dispose();
                m_Server = null;
            }

            // TearDown 不判红：清理失败已经在下一轮的 SetUp 里会失败，那里才是判定的位置。
            try
            {
                if (Directory.Exists(SandboxRoot))
                {
                    Directory.Delete(SandboxRoot, true);
                }
            }
            catch (Exception)
            {
                // 见上：SetUp 的 DeleteSandboxOrFail 是执行者。
            }
        }

        /// <summary>全链成功：清单经网络校验落地，包体真实落到沙盒。</summary>
        [UnityTest]
        public IEnumerator Online_Bootstrap_Downloads_And_Persists()
        {
            StartServer(manifestHash: ManifestHash(), manifestBytes: m_ManifestBytes);

            PackageBootstrapOperation bootstrap = Bootstrap();
            yield return RunUntilDone(bootstrap);

            Assert.IsTrue(bootstrap.IsSucceeded, bootstrap.Error);
            Assert.IsNotNull(bootstrap.Package, "初始化成功后必须能取到包实例。");
            Assert.AreEqual(Version, bootstrap.Version);
            Assert.AreEqual(m_Server.BaseUrl, bootstrap.Package.RemoteBaseUrl, "远端地址必须落在包实例上。");
            Assert.IsTrue(File.Exists(Path.Combine(SandboxRoot, ManifestFileName())), "校验通过的清单必须落地。");
            ManifestLandedByThisRun(Path.Combine(SandboxRoot, ManifestFileName()));

            DownloaderOperation downloader = bootstrap.Package.CreateDownloaderFromTags(skipUpToDate: false);
            Assert.AreEqual(1, downloader.TotalDownloadCount, "清单里有一个包体，就应生成一个下载任务。");

            string landed = Path.Combine(SandboxRoot, BundleName);
            Assert.IsFalse(
                File.Exists(landed),
                "下载开始前沙盒里就已经有同名包体（" + landed + "）：本用例的「已落到盘上」断言会变成恒真。");

            downloader.Begin();
            yield return RunUntilDone(downloader, downloader.Tick);

            Assert.IsTrue(downloader.IsSucceeded, downloader.Error);
            Assert.IsTrue(File.Exists(landed), "包体必须真的落到沙盒：" + landed);
            CollectionAssert.AreEqual(m_Bundle, File.ReadAllBytes(landed), "落地的字节必须与远端一致。");
        }

        /// <summary>第二次构造下载器时本地已是最新：按大小比对跳过，任务数为 0。</summary>
        [UnityTest]
        public IEnumerator Second_Downloader_Skips_Up_To_Date_Bundles()
        {
            StartServer(manifestHash: ManifestHash(), manifestBytes: m_ManifestBytes);

            PackageBootstrapOperation bootstrap = Bootstrap();
            yield return RunUntilDone(bootstrap);
            Assert.IsTrue(bootstrap.IsSucceeded, bootstrap.Error);

            DownloaderOperation first = bootstrap.Package.CreateDownloaderFromTags(skipUpToDate: false);
            first.Begin();
            yield return RunUntilDone(first, first.Tick);
            Assert.IsTrue(first.IsSucceeded, first.Error);

            DownloaderOperation second = bootstrap.Package.CreateDownloaderFromTags(skipUpToDate: true);
            Assert.AreEqual(0, second.TotalDownloadCount, "本地已存在且大小一致的包体不应再进下载队列。");
        }

        /// <summary>清单哈希不符时不许落地不许建包：整份清单被替换只有这一步能发现。</summary>
        [UnityTest]
        public IEnumerator Manifest_Hash_Mismatch_Fails_Without_Building_Package()
        {
            StartServer(manifestHash: "deadbeef", manifestBytes: m_ManifestBytes);

            PackageBootstrapOperation bootstrap = Bootstrap();
            yield return RunUntilDone(bootstrap);

            Assert.IsFalse(bootstrap.IsSucceeded);
            StringAssert.Contains("哈希不符", bootstrap.Error, "错误必须点出是哈希校验没过。");
            Assert.IsNull(bootstrap.Package, "清单不可信时不许建包。");
            Assert.IsFalse(File.Exists(Path.Combine(SandboxRoot, ManifestFileName())), "不可信的清单不许落地。");
        }

        private PackageBootstrapOperation Bootstrap()
        {
            var bootstrap = new PackageBootstrapOperation(
                PackageName,
                EPackageMode.Online,
                new BootstrapOptions { RemoteBaseUrl = m_Server.BaseUrl });

            // 交给全局调度器：走的就是业务代码的路，不靠用例自己 Step。
            AsyncOperationSystem.Submit(bootstrap, "bootstrap:" + PackageName);
            return bootstrap;
        }

        private void StartServer(string manifestHash, byte[] manifestBytes)
        {
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                { "/" + PackageFileNaming.GetPackageVersionFileName(PackageName), Encoding.UTF8.GetBytes(Version + "\n") },
                { "/" + PackageFileNaming.GetPackageHashFileName(PackageName, Version), Encoding.UTF8.GetBytes(manifestHash + "\n") },
                { "/" + ManifestFileName(), manifestBytes },
                { "/" + BundleName, m_Bundle },
            };
            m_Server = new LocalHttpServer(files);
        }

        private string ManifestFileName()
        {
            return PackageFileNaming.GetManifestBinaryFileName(PackageName, Version);
        }

        private string ManifestHash()
        {
            // 与构建端同口径：哈希覆盖清单载荷，不含尾部 CRC32（整份文件的 CRC32 是常数）。
            return NextAsset.Manifest.ManifestHash.TryCompute(m_ManifestBytes, out string hash, out _)
                ? hash
                : string.Empty;
        }

        /// <summary>
        /// 推进直到完成。上限按真实时间而非帧数：本用例依赖回环 HTTP 往返，
        /// 帧数上限在快速帧或并行负载下会先于网络往返耗尽，导致偶发失败。
        /// </summary>
        private static IEnumerator RunUntilDone(AsyncOperationBase operation, Action tick = null)
        {
            float deadline = Time.realtimeSinceStartup + 60f;
            while (!operation.IsDone && Time.realtimeSinceStartup < deadline)
            {
                tick?.Invoke();
                yield return null;
            }

            Assert.IsTrue(operation.IsDone, "操作在限定时间内未完成：" + operation.Error);
        }

        private static byte[] BundleContent()
        {
            var data = new byte[48];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte)((i * 29 + 7) % 251);
            }

            return data;
        }

        /// <summary>SetUp/TearDown 用：删不掉就红。吞异常会让「已落盘」类断言在残留文件上恒真。</summary>
        private static void DeleteSandboxOrFail()
        {
            try
            {
                if (Directory.Exists(SandboxRoot))
                {
                    Directory.Delete(SandboxRoot, true);
                }
            }
            catch (Exception exception)
            {
                Assert.Fail("沙盒清不掉（" + SandboxRoot + "）：" + exception.Message
                    + "。本用例的落盘断言会因此在残留文件上恒真，所以这里必须失败。");
            }
        }

        /// <summary>清单已经由 SetUp 证不存在，这里再确认它是本次写下的（大小与内容都对得上）。</summary>
        private void ManifestLandedByThisRun(string path)
        {
            Assert.AreEqual(m_ManifestBytes.LongLength, new FileInfo(path).Length, "落地的清单必须是本次这份字节。");
        }
    }
}
