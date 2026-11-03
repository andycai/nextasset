using System.IO;
using System.Linq;
using NUnit.Framework;

namespace NextAsset.FileAccess.Tests
{
    [TestFixture]
    public class DecryptAndPathTests
    {
        private string m_TempRoot;

        [SetUp]
        public void SetUp()
        {
            m_TempRoot = Path.Combine(Path.GetTempPath(), "NextAssetFileAccessTests", System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_TempRoot);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(m_TempRoot))
            {
                Directory.Delete(m_TempRoot, true);
            }
        }

        private SandboxFileAccess NewSandbox()
        {
            return new SandboxFileAccess(m_TempRoot, "com.nextasset.test");
        }

        // AC-10 / REQ-12：未挂载返回密文原样；挂载后整体读取与流式读取都返回明文。
        [Test]
        public void DecryptorMount_ReturnsPlaintext_UnmountedReturnsCiphertext()
        {
            var sandbox = NewSandbox();
            byte[] plain = System.Text.Encoding.UTF8.GetBytes("NextAsset bundle payload");
            byte[] cipher = plain.Select(value => (byte)(value ^ 0x5A)).ToArray();
            Assert.IsTrue(sandbox.WriteAllBytes("pkg/encrypted.bin", cipher).Success, "写入路径不加密（加密由构建期完成）");

            var raw = sandbox.ReadAllBytes("pkg/encrypted.bin");
            Assert.IsTrue(raw.Success, raw.Error);
            Assert.AreEqual(cipher, raw.Value, "未挂载时读取密文原样");

            sandbox.SetDecryptor(new XorDecryptor(0x5A));

            var decrypted = sandbox.ReadAllBytes("pkg/encrypted.bin");
            Assert.IsTrue(decrypted.Success, decrypted.Error);
            Assert.AreEqual(plain, decrypted.Value);

            var streamResult = sandbox.OpenRead("pkg/encrypted.bin");
            Assert.IsTrue(streamResult.Success, streamResult.Error);
            using (var memory = new MemoryStream())
            {
                streamResult.Value.CopyTo(memory);
                Assert.AreEqual(plain, memory.ToArray(), "流式读取同样施加解密");
            }
        }

        // REQ-12：解密失败返回失败结论，且与文件不存在可区分。
        [Test]
        public void DecryptFailure_IsDistinguishableFromMissingFile()
        {
            var sandbox = NewSandbox();
            Assert.IsTrue(sandbox.WriteAllBytes("bad.bin", new byte[] { 1, 2 }).Success);
            sandbox.SetDecryptor(new FailingDecryptor());

            var decryptFailed = sandbox.ReadAllBytes("bad.bin");
            var missing = sandbox.ReadAllBytes("missing.bin");

            Assert.IsFalse(decryptFailed.Success);
            Assert.IsFalse(missing.Success);
            Assert.AreNotEqual(decryptFailed.Error, missing.Error);
        }

        // AC-11 / REQ-13：混用正斜杠与反斜杠书写同一路径解析到同一个文件。
        [Test]
        public void MixedSeparators_ResolveToSameFile()
        {
            var sandbox = NewSandbox();
            byte[] payload = { 1, 2, 3, 4 };
            Assert.IsTrue(sandbox.WriteAllBytes("a/b/c.bin", payload).Success);

            var forward = sandbox.ReadAllBytes("a/b/c.bin");
            var backward = sandbox.ReadAllBytes(@"a\b\c.bin");
            Assert.IsTrue(forward.Success, forward.Error);
            Assert.IsTrue(backward.Success, backward.Error);
            Assert.AreEqual(forward.Value, backward.Value);

            Assert.IsTrue(sandbox.Exists(@"a\b\c.bin"));
            Assert.IsTrue(sandbox.Exists("a/./b/../b/c.bin"), "相对片段被折叠到同一文件");
        }

        // AC-12 / REQ-13：混合大小写文件名按原样写入并按原样读回。
        [Test]
        public void MixedCaseFileName_PreservedExactly()
        {
            var sandbox = NewSandbox();
            const string mixedCase = "MiXeD-CaSe.DAT";
            byte[] payload = { 0xAB, 0xCD };

            Assert.IsTrue(sandbox.WriteAllBytes(mixedCase, payload).Success);
            Assert.IsTrue(sandbox.Exists(mixedCase));

            var read = sandbox.ReadAllBytes(mixedCase);
            Assert.IsTrue(read.Success, read.Error);
            Assert.AreEqual(payload, read.Value);

            var onDisk = Directory.GetFiles(m_TempRoot).Select(Path.GetFileName).ToArray();
            CollectionAssert.Contains(onDisk, mixedCase, "大小写必须按原样落盘");
        }

        // REQ-9：路径逃逸（规整后越出根目录）被拒绝并返回失败。
        [Test]
        public void Sandbox_RejectsPathEscapingRoot()
        {
            var sandbox = NewSandbox();
            var escape = sandbox.WriteAllBytes("../outside.bin", new byte[] { 1 });
            Assert.IsFalse(escape.Success);
            Assert.IsNotEmpty(escape.Error);

            var escapeRead = sandbox.ReadAllBytes("../../etc/hosts");
            Assert.IsFalse(escapeRead.Success);

            Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(m_TempRoot), "outside.bin")));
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
                error = "decrypt key missing";
                return false;
            }
        }
    }
}
