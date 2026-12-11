using System;
using NextAsset.Download;
using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;

namespace NextAsset.Download.Tests
{
    /// <summary>
    /// 清单哈希校验：清单自带的尾部 CRC 只能发现传输损坏，发现不了整份清单被替换
    /// （替换者可以对替换后的内容重算 CRC）。远端 `.hash` 提供的是独立于内容的期望值。
    /// </summary>
    [TestFixture]
    public class ManifestHashTests
    {
        private static byte[] ManifestBytes(string version = "1.0.0")
        {
            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, "core", version,
                new[] { new AssetEntry("a", 0, "a", new int[0]) },
                new[] { new BundleEntry("bundle-a", "h", 1u, 4L, new[] { "a" }, new[] { "base" }) });
            return ManifestSerializer.ToBytes(manifest);
        }

        private static RemoteService Service()
        {
            return new RemoteService("http://test", "core");
        }

        // 哈希一致：清单照常解析并落地。
        [Test]
        public void MatchingHash_PersistsManifest()
        {
            byte[] bytes = ManifestBytes();
            string hash = PayloadHash(bytes);
            var writable = new MemoryFileAccess();
            var backend = new FakeDownloadBackend(bytes);

            var operation = new UpdateManifestOperation(Service(), "1.0.0", backend, writable)
            {
                ExpectedHash = hash,
            };
            operation.Begin();
            Drive(operation);

            Assert.IsTrue(operation.IsSucceeded, operation.Error);
            Assert.AreEqual(hash, operation.ActualHash);
            Assert.IsNotNull(operation.Manifest);
            Assert.IsTrue(writable.Exists(operation.ManifestFilePath));
        }

        // 哈希不符：拒绝落地，并且连解析都不做（不可信的内容没有解析价值）。
        [Test]
        public void MismatchedHash_FailsWithoutPersisting()
        {
            byte[] bytes = ManifestBytes();
            var writable = new MemoryFileAccess();
            var backend = new FakeDownloadBackend(bytes);

            var operation = new UpdateManifestOperation(
                Service(), "1.0.0", backend, writable,
                maxRetries: 0, backoffSeconds: new[] { 0.0 })
            {
                ExpectedHash = "deadbeef",
            };
            operation.Begin();
            Drive(operation);

            Assert.IsTrue(operation.IsFailed);
            StringAssert.Contains("清单哈希不符", operation.Error);
            Assert.IsNull(operation.Manifest);
            Assert.IsFalse(writable.Exists(operation.ManifestFilePath), "哈希不符时不得落地");
        }

        // 大小写不敏感：构建产物写小写，但历史文件可能是大写。
        [Test]
        public void HashComparison_IsCaseInsensitive()
        {
            byte[] bytes = ManifestBytes();
            string hash = PayloadHash(bytes).ToUpperInvariant();
            var writable = new MemoryFileAccess();
            var backend = new FakeDownloadBackend(bytes);

            var operation = new UpdateManifestOperation(Service(), "1.0.0", backend, writable)
            {
                ExpectedHash = hash + "\n",
            };
            operation.Begin();
            Drive(operation);

            Assert.IsTrue(operation.IsSucceeded, operation.Error);
        }

        // 不设期望值：保持旧行为，只做清单尾部 CRC 校验。
        [Test]
        public void NoExpectedHash_KeepsOldBehavior()
        {
            byte[] bytes = ManifestBytes();
            var writable = new MemoryFileAccess();
            var backend = new FakeDownloadBackend(bytes);

            var operation = new UpdateManifestOperation(Service(), "1.0.0", backend, writable);
            operation.Begin();
            Drive(operation);

            Assert.IsTrue(operation.IsSucceeded, operation.Error);
            Assert.IsNotEmpty(operation.ActualHash, "即使不比对应记录实际哈希，便于排障");
        }

        // 哈希原语：非十六进制内容必须判失败，而不是当成哈希用。
        [Test]
        public void RemoteHashOperation_RejectsNonHexPayload()
        {
            var backend = new FakeDownloadBackend(System.Text.Encoding.UTF8.GetBytes("not-a-hash"));
            var operation = new RemotePackageHashOperation(
                Service(), "1.0.0", backend, maxRetries: 0, backoffSeconds: new[] { 0.0 });
            operation.Begin();
            Drive(operation);

            Assert.IsTrue(operation.IsFailed);
            StringAssert.Contains("格式不合法", operation.Error);
        }

        // 回归：整份清单文件（载荷 + 尾部 CRC32）的 CRC32 恒为 0x2144DF1C，不能拿来当内容哈希；
        // 包级哈希必须覆盖载荷本身，否则任何清单都能通过校验。
        [Test]
        public void WholeFileCrc_IsConstant_SoPayloadHashDiffers()
        {
            byte[] first = ManifestBytes();
            byte[] second = ManifestBytes("0.9.0");

            Assert.AreEqual(0x2144DF1Cu, NextAsset.Utility.CRC32.Compute(first), "整份文件的 CRC32 是常数");
            Assert.AreEqual(NextAsset.Utility.CRC32.Compute(first), NextAsset.Utility.CRC32.Compute(second));

            Assert.AreNotEqual(PayloadHash(first), PayloadHash(second), "载荷哈希必须能区分不同清单");
        }

        private static string PayloadHash(byte[] manifestBytes)
        {
            Assert.IsTrue(NextAsset.Manifest.ManifestHash.TryCompute(manifestBytes, out string hash, out string error), error);
            return hash;
        }

        private static void Drive(AsyncOperation.AsyncOperationBase operation, int maxTicks = 200)
        {
            for (int i = 0; i < maxTicks && !operation.IsDone; i++)
            {
                if (operation is RemoteRequestOperation remote)
                {
                    remote.Tick();
                }
                else
                {
                    operation.WaitForCompletion();
                }
            }
        }
    }
}
