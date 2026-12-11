using System;
using System.Collections.Generic;
using NextAsset.Download;
using NUnit.Framework;

namespace NextAsset.Download.Tests
{
    /// <summary>
    /// 远端多地址回退：一组有序地址（主地址在前）在重试时按尝试次数轮转，
    /// 主地址不可用时请求自动落到下一个地址，单个地址的旧行为不变。
    /// </summary>
    [TestFixture]
    public class RemoteFallbackTests
    {
        private static DownloadSettings FastSettings(int retries)
        {
            return new DownloadSettings(
                totalConcurrency: 1,
                vipReservedSlots: 0,
                maxStartsPerFrame: 1,
                maxRetries: retries,
                backoffSeconds: new double[] { 0, 0, 0 });
        }

        private static byte[] Content(int length)
        {
            var data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = (byte)((i * 13) % 251);
            }

            return data;
        }

        // AC-1：地址列表按尝试次数轮转；单地址与列表首元素行为一致。
        [Test]
        public void AC1_AddressList_RotatesByAttempt()
        {
            var service = new RemoteService(new[] { "http://main/", "http://backup" }, "core");

            Assert.AreEqual(2, service.BaseUrls.Count, "两个地址都要保留");
            Assert.AreEqual("http://main", service.BaseUrl, "主地址必须是最先给出的那个，且去掉尾部斜杠");
            Assert.AreEqual("http://main", service.GetBaseUrl(0));
            Assert.AreEqual("http://backup", service.GetBaseUrl(1), "第二次尝试必须换到备用地址");
            Assert.AreEqual("http://main", service.GetBaseUrl(2), "地址用尽后回到主地址轮转");

            CollectionAssert.AreEqual(
                new[] { "http://main/core.version", "http://backup/core.version" },
                new[] { service.GetVersionUrl(0), service.GetVersionUrl(1) });
            CollectionAssert.AreEqual(
                new[] { "http://main/core_1.0.0.bytes", "http://backup/core_1.0.0.bytes" },
                new[] { service.GetManifestUrl("1.0.0", 0), service.GetManifestUrl("1.0.0", 1) });
            CollectionAssert.AreEqual(
                new[] { "http://main/core_1.0.0.hash", "http://backup/core_1.0.0.hash" },
                new[] { service.GetPackageHashUrl("1.0.0", 0), service.GetPackageHashUrl("1.0.0", 1) });
            CollectionAssert.AreEqual(
                new[] { "http://main/core.bundle", "http://backup/core.bundle" },
                service.GetBundleUrls("core.bundle"));

            var single = new RemoteService("http://only", "core");
            Assert.AreEqual(1, single.BaseUrls.Count);
            Assert.AreEqual("http://only", single.GetBaseUrl(3), "单地址时无论第几次尝试都用同一个地址");
        }

        // AC-1（负向）：空列表与含空项的列表必须立刻报错，而不是在第一次请求时给出空地址。
        [Test]
        public void AC1_EmptyAddressList_Throws()
        {
            Assert.Throws<ArgumentException>(() => new RemoteService(Array.Empty<string>(), "core"));
            Assert.Throws<ArgumentException>(() => new RemoteService(new[] { "http://main", "" }, "core"));
        }

        // AC-2：版本请求传输层失败后换到备用地址，恢复后成功。
        [Test]
        public void AC2_VersionRequest_RetriesOnNextAddress()
        {
            double now = 0;
            byte[] content = System.Text.Encoding.UTF8.GetBytes("1.0.0");
            var backend = new FakeDownloadBackend(content, bytesPerStep: 1)
            {
                FailuresRemaining = 1,
                FailureAtBytes = 0,
            };
            var service = new RemoteService(new[] { "http://main", "http://backup" }, "core");
            var operation = new RemoteVersionOperation(
                service, backend, maxRetries: 2, stallTimeoutSeconds: 5, timeProvider: () => now);

            operation.Begin();
            for (int i = 0; i < 40 && !operation.IsDone; i++)
            {
                now += 1;
                operation.Tick();
            }

            Assert.IsTrue(operation.IsSucceeded, operation.Error);
            Assert.AreEqual("1.0.0", operation.Version);
            Assert.AreEqual(2, backend.RequestedUrls.Count, "首次 + 一次重试");
            StringAssert.StartsWith("http://main/", backend.RequestedUrls[0]);
            StringAssert.StartsWith("http://backup/", backend.RequestedUrls[1], "重试必须换到备用地址");
            StringAssert.EndsWith("/core.version", backend.RequestedUrls[1]);
        }

        /// <summary>主地址传输失败、备用地址正常：用来验证下载任务的重试真的换了地址。</summary>
        private sealed class MainAddressFailsBackend : IDownloadBackend
        {
            private readonly byte[] m_Content;
            private readonly List<string> m_Urls = new List<string>();

            public MainAddressFailsBackend(byte[] content)
            {
                m_Content = content;
            }

            public IReadOnlyList<string> Urls => m_Urls;

            public bool TryStart(string url, long startOffset, out string requestId, out string error)
            {
                m_Urls.Add(url);
                requestId = m_Urls.Count.ToString();
                error = string.Empty;
                return true;
            }

            public bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error)
            {
                error = string.Empty;
                string url = m_Urls[int.Parse(requestId) - 1];
                if (url.StartsWith("http://main/", StringComparison.Ordinal))
                {
                    progress = DownloadBackendProgress.Failed("主地址不可用", 0, m_Content.Length, Array.Empty<byte>());
                    return true;
                }

                progress = DownloadBackendProgress.Completed(m_Content, 0, m_Content.Length);
                return true;
            }

            public bool TryCancel(string requestId, out string error)
            {
                error = string.Empty;
                return true;
            }
        }

        // AC-3：包体下载在主地址传输失败时换备用地址，成功后落在同一文件上。
        [Test]
        public void AC3_DownloadTask_RetriesOnNextAddress()
        {
            double now = 0;
            byte[] content = Content(10);
            string main = "http://main/core.bundle";
            string backup = "http://backup/core.bundle";
            var backend = new MainAddressFailsBackend(content);
            var scheduler = new DownloadScheduler(FastSettings(retries: 2), () => now);
            var request = new DownloadRequest(
                "core.bundle", "core.bundle", new[] { main, backup }, DownloadHash.Compute(content), 0u, content.Length);
            var writable = new MemoryFileAccess();
            var task = new DownloadTask(request, FastSettings(retries: 2), backend, writable, () => now);
            scheduler.Submit(task);

            for (int i = 0; i < 400 && !task.IsTerminal; i++)
            {
                scheduler.Tick();
            }

            Assert.AreEqual(EDownloadTaskState.Succeeded, task.State, task.Error);
            CollectionAssert.AreEqual(
                new[] { main, backup }, backend.Urls, "首次用主地址，重试用备用地址");
            Assert.AreEqual(backup, task.Url, "重试后任务对外暴露的地址必须是当前尝试的地址");
            CollectionAssert.AreEqual(content, writable.ReadAllBytes("core.bundle").Value, "内容必须落到同一个文件名");
        }

        // AC-4：单地址请求的重试仍在同一地址上重试，不引入任何新行为。
        [Test]
        public void AC4_SingleAddressRequest_KeepsSameUrl()
        {
            double now = 0;
            byte[] content = Content(8);
            var backend = new FakeDownloadBackend(content, bytesPerStep: 2)
            {
                FailuresRemaining = 1,
                FailureAtBytes = 2,
            };
            var request = new DownloadRequest("core.bundle", "core.bundle", "http://only/core.bundle", DownloadHash.Compute(content), 0u, content.Length);
            var task = new DownloadTask(request, FastSettings(retries: 2), backend, new MemoryFileAccess(), () => now);
            var scheduler = new DownloadScheduler(FastSettings(retries: 2), () => now);
            scheduler.Submit(task);

            for (int i = 0; i < 400 && !task.IsTerminal; i++)
            {
                scheduler.Tick();
            }

            Assert.AreEqual(EDownloadTaskState.Succeeded, task.State, task.Error);
            CollectionAssert.AreEqual(
                new[] { "http://only/core.bundle", "http://only/core.bundle" },
                backend.RequestedUrls,
                "单地址时每次重试都是同一个地址");
        }

        // AC-6：主地址回 HTTP 200 但内容坏（空响应）时，内容校验失败必须轮到下一条地址，而不是当场终结。
        [Test]
        public void AC6_VersionContentFailure_RotatesToNextAddress()
        {
            double now = 0;
            byte[] good = System.Text.Encoding.UTF8.GetBytes("1.0.0");
            var backend = new FakeDownloadBackend(
                url => url.StartsWith("http://main/", StringComparison.Ordinal) ? Array.Empty<byte>() : good);
            var service = new RemoteService(new[] { "http://main", "http://backup" }, "core");
            var operation = new RemoteVersionOperation(
                service, backend, maxRetries: 2, stallTimeoutSeconds: 5, timeProvider: () => now);

            operation.Begin();
            for (int i = 0; i < 40 && !operation.IsDone; i++)
            {
                now += 1;
                operation.Tick();
            }

            Assert.IsTrue(operation.IsSucceeded, operation.Error);
            Assert.AreEqual("1.0.0", operation.Version);
            Assert.AreEqual(2, backend.RequestedUrls.Count, "内容失败也要消耗一次尝试");
            StringAssert.StartsWith("http://backup/", backend.RequestedUrls[1], "内容失败后必须换到备用地址");
        }

        // AC-7：主地址给的是旧清单（哈希不符）时，同样换备用地址，并且只有正确内容才落地。
        [Test]
        public void AC7_ManifestHashMismatch_RotatesToNextAddress()
        {
            double now = 0;
            byte[] good = ManifestBytes();
            byte[] stale = ManifestBytes("0.9.0");
            var backend = new FakeDownloadBackend(
                url => url.StartsWith("http://main/", StringComparison.Ordinal) ? stale : good);
            var service = new RemoteService(new[] { "http://main", "http://backup" }, "core");
            var writable = new MemoryFileAccess();
            var operation = new UpdateManifestOperation(
                service, "1.0.0", backend, writable,
                maxRetries: 2, backoffSeconds: new[] { 0.0, 0.0 }, stallTimeoutSeconds: 5, timeProvider: () => now)
            {
                ExpectedHash = PayloadHashOf(good),
            };

            operation.Begin();
            for (int i = 0; i < 40 && !operation.IsDone; i++)
            {
                now += 1;
                operation.Tick();
            }
            Assert.IsTrue(operation.IsSucceeded, operation.Error);
            Assert.AreEqual("1.0.0", operation.Manifest.PackageVersion);
            Assert.AreEqual(2, backend.RequestedUrls.Count, "哈希不符要消耗一次尝试");
            StringAssert.StartsWith("http://backup/", backend.RequestedUrls[1]);
        }

        private static string PayloadHashOf(byte[] manifestBytes)
        {
            Assert.IsTrue(NextAsset.Manifest.ManifestHash.TryCompute(manifestBytes, out string hash, out string error), error);
            return hash;
        }

        private static byte[] Flipped(byte[] source, int index)
        {
            var copy = (byte[])source.Clone();
            copy[index] ^= 0xFF;
            return copy;
        }

        // 清单夹具：与 ManifestHashTests 同一份最小清单，版本可替换。
        private static byte[] ManifestBytes(string version = "1.0.0")
        {
            var manifest = new NextAsset.Manifest.PackageManifest(
                NextAsset.Manifest.PackageManifest.CurrentFormatVersion, "core", version,
                new[] { new NextAsset.Manifest.AssetEntry("a", 0, "a", new int[0]) },
                new[] { new NextAsset.Manifest.BundleEntry("bundle-a", "h", 1u, 4L, new[] { "a" }, new[] { "base" }) });
            return NextAsset.Manifest.ManifestSerializer.ToBytes(manifest);
        }

        // AC-5：DownloadRequest 只给单个地址的旧构造仍然给出同一地址，且 GetUrl 不越界。
        [Test]
        public void AC5_LegacyRequestConstructor_ExposesSingleUrl()
        {
            var legacy = new DownloadRequest("core.bundle", "http://only/core.bundle", "hash", 10);
            Assert.AreEqual("http://only/core.bundle", legacy.Url);
            Assert.AreEqual(1, legacy.Urls.Count);
            Assert.AreEqual("http://only/core.bundle", legacy.GetUrl(5), "单地址时第几次尝试都是同一个地址");
        }
    }
}
