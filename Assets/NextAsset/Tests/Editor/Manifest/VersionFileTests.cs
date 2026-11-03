using System;
using System.IO;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Manifest.Tests
{
    [TestFixture]
    public class VersionFileTests
    {
        private string m_Directory;

        [SetUp]
        public void SetUp()
        {
            m_Directory = Path.Combine(Path.GetTempPath(), "na-manifest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Directory);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(m_Directory))
            {
                Directory.Delete(m_Directory, true);
            }
        }

        // AC-10 / REQ-14：版本记录写入后读回一致；删除文件后返回未找到而非空值。
        [Test]
        public void AC10_VersionFile_WriteReadAndMissing()
        {
            string path = Path.Combine(m_Directory, "package.version");
            PackageVersionFile.WriteVersion(path, "1.2.3");

            Assert.AreEqual(EFileReadStatus.Found, PackageVersionFile.TryReadVersion(path, out string value));
            Assert.AreEqual("1.2.3", value);

            PackageVersionFile.WriteVersion(path, "2.0.0");
            Assert.AreEqual(EFileReadStatus.Found, PackageVersionFile.TryReadVersion(path, out string overwritten));
            Assert.AreEqual("2.0.0", overwritten, "写入应覆盖既有内容");
            Assert.AreEqual(1, File.ReadAllLines(path).Length, "版本记录应为单行文本");

            File.Delete(path);
            Assert.AreEqual(EFileReadStatus.NotFound, PackageVersionFile.TryReadVersion(path, out string missing));
            Assert.IsNull(missing, "缺失时不得返回内容");
        }

        // AC-10 / REQ-14：包哈希文件与版本记录文件相互独立。
        [Test]
        public void AC10_HashFile_IsIndependentFromVersionFile()
        {
            string versionPath = Path.Combine(m_Directory, "package.version");
            string hashPath = Path.Combine(m_Directory, "package.hash");
            PackageVersionFile.WriteVersion(versionPath, "1.0.0");
            PackageVersionFile.WriteHash(hashPath, "hash-abc");

            File.Delete(versionPath);

            Assert.AreEqual(EFileReadStatus.NotFound, PackageVersionFile.TryReadVersion(versionPath, out _));
            Assert.AreEqual(EFileReadStatus.Found, PackageVersionFile.TryReadHash(hashPath, out string hash));
            Assert.AreEqual("hash-abc", hash);
        }

        // T-07 DoD：空文件读取返回失败结论而不是空值。
        [Test]
        public void AC10_EmptyFile_ReportsEmpty()
        {
            string path = Path.Combine(m_Directory, "empty.version");
            File.WriteAllText(path, string.Empty);
            Assert.AreEqual(EFileReadStatus.Empty, PackageVersionFile.TryReadVersion(path, out string value));
            Assert.IsNull(value);

            string whitespacePath = Path.Combine(m_Directory, "blank.version");
            File.WriteAllText(whitespacePath, "  \n");
            Assert.AreEqual(EFileReadStatus.Empty, PackageVersionFile.TryReadVersion(whitespacePath, out _));
        }
    }
}
