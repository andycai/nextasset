using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Manifest.Tests
{
    [TestFixture]
    public class IntegrityAndDecryptTests
    {
        private const byte XorKey = 0x5A;

        private static PackageManifest BuildManifest()
        {
            return new PackageManifest(
                PackageManifest.CurrentFormatVersion, "pkg", "2.0.0",
                new[] { new AssetEntry("ui/button", 0, "button", new int[0]) },
                new[] { new BundleEntry("core", "hash", 128L, new[] { "ui/button" }, new[] { "base" }) });
        }

        private static byte[] BuildBytes()
        {
            return ManifestSerializer.ToBytes(BuildManifest());
        }

        private static byte[] Xor(byte[] data)
        {
            var result = new byte[data.Length];
            for (int i = 0; i < data.Length; i++)
            {
                result[i] = (byte)(data[i] ^ XorKey);
            }

            return result;
        }

        private sealed class XorDecryptor : IManifestDecryptor
        {
            public bool TryDecrypt(byte[] encrypted, string packageName, out byte[] decrypted, out string error)
            {
                decrypted = new byte[encrypted.Length];
                for (int i = 0; i < encrypted.Length; i++)
                {
                    decrypted[i] = (byte)(encrypted[i] ^ XorKey);
                }

                error = string.Empty;
                return true;
            }
        }

        private sealed class FailingDecryptor : IManifestDecryptor
        {
            public bool TryDecrypt(byte[] encrypted, string packageName, out byte[] decrypted, out string error)
            {
                decrypted = null;
                error = "密钥不匹配";
                return false;
            }
        }

        // AC-2 / REQ-5：篡改任意一个字节后开启校验的读取必须失败且不返回清单对象。
        [Test]
        public void AC2_TamperedByte_FailsWithoutManifest()
        {
            byte[] bytes = BuildBytes();
            for (int index = 0; index < bytes.Length; index++)
            {
                var tampered = (byte[])bytes.Clone();
                tampered[index] ^= 0xFF;
                bool ok = ManifestDeserializer.TryRead(tampered, ManifestReadOptions.Default, out PackageManifest manifest, out string error);
                Assert.IsFalse(ok, "篡改第 " + index + " 字节后应判定失败");
                Assert.IsNull(manifest);
                Assert.IsNotEmpty(error);
            }
        }

        // AC-3 / REQ-6：关闭校验后未篡改清单读取成功且与开启校验结果一致。
        [Test]
        public void AC3_IntegrityDisabled_ReadsUntamperedManifest()
        {
            byte[] bytes = BuildBytes();
            Assert.IsTrue(ManifestDeserializer.TryRead(bytes, new ManifestReadOptions { VerifyIntegrity = true }, out PackageManifest verified, out _));
            Assert.IsTrue(ManifestDeserializer.TryRead(bytes, new ManifestReadOptions { VerifyIntegrity = false }, out PackageManifest uncheckedManifest, out _));

            Assert.AreEqual(verified.PackageName, uncheckedManifest.PackageName);
            Assert.AreEqual(verified.PackageVersion, uncheckedManifest.PackageVersion);
            Assert.AreEqual(verified.Assets.Length, uncheckedManifest.Assets.Length);
            for (int i = 0; i < verified.Assets.Length; i++)
            {
                Assert.AreEqual(verified.Assets[i].Address, uncheckedManifest.Assets[i].Address);
                Assert.AreEqual(verified.Assets[i].AssetName, uncheckedManifest.Assets[i].AssetName);
            }
        }

        // AC-11 / REQ-7：挂载解密器后密文可读；未挂载时同样字节判定失败。
        [Test]
        public void AC11_MountedDecryptor_ReadsEncryptedManifest()
        {
            byte[] cipher = Xor(BuildBytes());
            var mounted = new ManifestReadOptions
            {
                VerifyIntegrity = true,
                Decrypt = true,
                Decryptor = new XorDecryptor(),
                PackageName = "pkg",
            };
            Assert.IsTrue(ManifestDeserializer.TryRead(cipher, mounted, out PackageManifest manifest, out string error), error);
            Assert.AreEqual("pkg", manifest.PackageName);

            Assert.IsFalse(ManifestDeserializer.TryRead(cipher, ManifestReadOptions.Default, out PackageManifest none, out string failError));
            Assert.IsNull(none);
            Assert.IsNotEmpty(failError);
        }

        // AC-11：解密失败与校验失败给出可区分的错误描述。
        [Test]
        public void AC11_DecryptFailureAndIntegrityFailure_AreDistinguishable()
        {
            var decryptFailure = new ManifestReadOptions { Decrypt = true, Decryptor = new FailingDecryptor() };
            Assert.IsFalse(ManifestDeserializer.TryRead(BuildBytes(), decryptFailure, out _, out string decryptError));

            byte[] bytes = BuildBytes();
            bytes[bytes.Length / 2] ^= 0xFF;
            Assert.IsFalse(ManifestDeserializer.TryRead(bytes, ManifestReadOptions.Default, out _, out string integrityError));

            StringAssert.Contains("解密", decryptError);
            StringAssert.Contains("完整性", integrityError);
            Assert.AreNotEqual(decryptError, integrityError);
        }
    }
}
