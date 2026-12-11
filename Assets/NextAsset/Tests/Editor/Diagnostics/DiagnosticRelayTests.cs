using System;
using System.Collections.Generic;
using System.Text;
using NextAsset.Loading;
using NextAsset.Loading.Tests;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Diagnostics.Tests
{
    /// <summary>
    /// 远端采样协议：编辑器发请求 → 真机采集 → 原路返回同一份结构。
    /// 用严格替身验证一次往返的字段，不依赖真的开一个 Player。
    /// </summary>
    [TestFixture]
    public class DiagnosticRelayTests
    {
        private const string OkBundle = "ok.bundle";
        private const string FailBundle = "fail.bundle";

        [SetUp]
        public void SetUp()
        {
            DiagnosticRelay.Uninstall();
        }

        [TearDown]
        public void TearDown()
        {
            DiagnosticRelay.Uninstall();
        }

        private static PackageManifest Manifest()
        {
            var assets = new[]
            {
                new AssetEntry("addr/ok", 0, OkBundle, new int[0]),
                new AssetEntry("addr/fail", 1, FailBundle, new int[0]),
            };
            var bundles = new[]
            {
                new BundleEntry(OkBundle, "h", 0u, 4L, new[] { "addr/ok" }, new[] { "base" }),
                new BundleEntry(FailBundle, "h", 0u, 4L, new[] { "addr/fail" }, new[] { "base" }),
            };
            return new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", "1.0.0", assets, bundles);
        }

        private static ResourcePackage LoadedPackage(FakeEngine engine, out FakeFileAccess files)
        {
            files = new FakeFileAccess();
            files.Add(OkBundle, new byte[] { 1, 2, 3, 4 });
            files.Add(FailBundle, new byte[] { 5, 6, 7, 8 });
            return new ResourcePackage(
                "core", EPackageMode.Offline, Manifest(), files, null, engine, LoadingSettings.Default);
        }

        private static void PumpUntil(ResourcePackage package, Func<bool> condition)
        {
            for (int i = 0; i < 200 && !condition(); i++)
            {
                package.Tick();
            }
        }

        private static FakeTransport InstallRelay(IReadOnlyList<ResourcePackage> packages)
        {
            var transport = new FakeTransport();
            DiagnosticRelay.Install(transport, failuresOnly => DiagnosticReport.Capture(packages, failuresOnly));
            return transport;
        }

        // AC-1：一次往返带回同一份结构；响应走响应频道，请求计一次。
        [Test]
        public void AC1_OneRoundTrip_ReturnsParsedReport()
        {
            var engine = new FakeEngine();
            ResourcePackage package = LoadedPackage(engine, out _);
            AssetHandle handle = package.LoadAssetAsync("addr/ok", null, 100);
            PumpUntil(package, () => handle.IsDone);
            Assert.IsTrue(handle.IsSucceeded, handle.Error);

            FakeTransport transport = InstallRelay(new[] { package });
            transport.Deliver(
                DiagnosticRelay.SampleRequestId,
                Encoding.UTF8.GetBytes("{\"ProtocolVersion\":1,\"FailuresOnly\":false}"));

            Assert.AreEqual(1, transport.Sent.Count);
            Assert.AreEqual(DiagnosticRelay.SampleResponseId, transport.Sent[0].Key);
            Assert.IsTrue(
                DiagnosticReport.TryParse(Encoding.UTF8.GetString(transport.Sent[0].Value), out DiagnosticReport report, out string error),
                error);
            Assert.AreEqual(DiagnosticReport.CurrentProtocolVersion, report.ProtocolVersion);
            Assert.AreEqual(1, report.Packages.Count);
            Assert.AreEqual("core", report.Packages[0].PackageName);
            Assert.AreEqual("1.0.0", report.Packages[0].Version);
            Assert.AreEqual(1, report.BundleCount);
            Assert.AreEqual(OkBundle, report.Packages[0].Bundles[0].BundleName);
            Assert.IsFalse(string.IsNullOrEmpty(report.GeneratedAtUtc));
            Assert.AreEqual(1, DiagnosticRelay.ServedRequestCount);

            handle.Release();
            package.Destroy();
        }

        // AC-2：请求里的失败筛选真的收窄了返回内容。
        [Test]
        public void AC2_FailuresOnly_ReturnsFailedBundlesOnly()
        {
            var engine = new FakeEngine();
            ResourcePackage package = LoadedPackage(engine, out FakeFileAccess files);
            AssetHandle ok = package.LoadAssetAsync("addr/ok", null, 100);
            PumpUntil(package, () => ok.IsDone);
            Assert.IsTrue(ok.IsSucceeded, ok.Error);

            // 失败包体要让「包体读取」失败，而不是只让资源加载失败：只有前者会把 loader 标成失败。
            files.Delete(FailBundle);
            AssetHandle fail = package.LoadAssetAsync("addr/fail", null, 100);
            PumpUntil(package, () => fail.IsDone);
            Assert.IsTrue(fail.IsFailed, "替身必须真的让这次加载失败: " + fail.Error);

            FakeTransport transport = InstallRelay(new[] { package });
            transport.Deliver(
                DiagnosticRelay.SampleRequestId,
                Encoding.UTF8.GetBytes("{\"ProtocolVersion\":1,\"FailuresOnly\":true}"));

            Assert.IsTrue(
                DiagnosticReport.TryParse(Encoding.UTF8.GetString(transport.Sent[0].Value), out DiagnosticReport report, out string error),
                error);
            Assert.AreEqual(1, report.BundleCount, "失败筛选只返回失败包体");
            Assert.AreEqual(1, report.FailedBundleCount);
            Assert.AreEqual(FailBundle, report.Packages[0].Bundles[0].BundleName);

            ok.Release();
            package.Destroy();
        }

        // AC-3（负向）：空请求体按默认值采样，不抛错。
        [Test]
        public void AC3_EmptyPayload_SamplesEverything()
        {
            var engine = new FakeEngine();
            ResourcePackage package = LoadedPackage(engine, out _);
            AssetHandle ok = package.LoadAssetAsync("addr/ok", null, 100);
            AssetHandle fail = package.LoadAssetAsync("addr/fail", null, 100);
            PumpUntil(package, () => ok.IsDone && fail.IsDone);

            FakeTransport transport = InstallRelay(new[] { package });
            transport.Deliver(DiagnosticRelay.SampleRequestId, Array.Empty<byte>());

            Assert.AreEqual(1, transport.Sent.Count);
            Assert.IsTrue(
                DiagnosticReport.TryParse(Encoding.UTF8.GetString(transport.Sent[0].Value), out DiagnosticReport report, out string error),
                error);
            Assert.AreEqual(2, report.BundleCount);

            ok.Release();
            fail.Release();
            package.Destroy();
        }

        // AC-4：重复安装不重复注册；卸载后可重装。
        [Test]
        public void AC4_InstallTwice_RegistersOnce_UninstallAllowsReinstall()
        {
            var transport = new FakeTransport();
            DiagnosticRelay.Install(transport, _ => DiagnosticReport.Capture(Array.Empty<ResourcePackage>()));
            DiagnosticRelay.Install(transport, _ => DiagnosticReport.Capture(Array.Empty<ResourcePackage>()));
            Assert.AreEqual(1, transport.RegisterCalls);
            Assert.IsTrue(DiagnosticRelay.IsInstalled);

            DiagnosticRelay.Uninstall();
            Assert.IsFalse(DiagnosticRelay.IsInstalled);
            Assert.AreEqual(1, transport.UnregisterCalls);

            DiagnosticRelay.Install(transport, _ => DiagnosticReport.Capture(Array.Empty<ResourcePackage>()));
            Assert.AreEqual(2, transport.RegisterCalls);
        }

        private sealed class FakeTransport : IDiagnosticTransport
        {
            private readonly Dictionary<Guid, Action<byte[]>> m_Handlers = new Dictionary<Guid, Action<byte[]>>();

            public int RegisterCalls { get; private set; }

            public int UnregisterCalls { get; private set; }

            public readonly List<KeyValuePair<Guid, byte[]>> Sent = new List<KeyValuePair<Guid, byte[]>>();

            public void Deliver(Guid messageId, byte[] payload)
            {
                Assert.IsTrue(m_Handlers.TryGetValue(messageId, out Action<byte[]> handler), "没有注册请求频道");
                handler(payload);
            }

            public void Register(Guid messageId, Action<byte[]> handler)
            {
                RegisterCalls++;
                m_Handlers[messageId] = handler;
            }

            public void Unregister(Guid messageId)
            {
                UnregisterCalls++;
                m_Handlers.Remove(messageId);
            }

            public void Send(Guid messageId, byte[] payload)
            {
                Sent.Add(new KeyValuePair<Guid, byte[]>(messageId, payload));
            }
        }
    }
}
