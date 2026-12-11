using System;
using System.IO;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.Editor.Tools.Tests
{
    public class PackageComparatorTests
    {
        private string m_Root;

        [SetUp]
        public void SetUp()
        {
            m_Root = Path.Combine(Path.GetTempPath(), "nextasset-compare-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(m_Root))
            {
                Directory.Delete(m_Root, true);
            }
        }

        [Test]
        public void Compare_DetectsAddedChangedAndRemoved()
        {
            PackageManifest older = BuildManifest("Demo", "1.0.0",
                Bundle("core", "h1", 11u, 100, "Assets/core.prefab"),
                Bundle("level", "h2", 22u, 200, "Assets/level.unity"),
                Bundle("audio", "h3", 33u, 300, "Assets/audio.wav"));
            PackageManifest newer = BuildManifest("Demo", "1.1.0",
                Bundle("core", "h1", 11u, 100, "Assets/core.prefab"),
                Bundle("level", "h9", 99u, 260, "Assets/level.unity"),
                Bundle("ui", "h4", 44u, 50, "Assets/ui.uxml"));

            PackageComparisonResult result = PackageComparator.Compare(older, newer);

            Assert.IsTrue(result.Success, result.Error);
            Assert.AreEqual("1.0.0", result.OldVersion);
            Assert.AreEqual("1.1.0", result.NewVersion);
            Assert.AreEqual(600, result.OldTotalBytes);
            Assert.AreEqual(410, result.NewTotalBytes);
            Assert.AreEqual(1, result.AddedCount);
            Assert.AreEqual(1, result.ChangedCount);
            Assert.AreEqual(1, result.RemovedCount);
            // 只有新增与变更的包体需要下载；内容未变的 core 不计入。
            Assert.AreEqual(310, result.DownloadBytes);
        }

        [Test]
        public void Compare_TreatsSameSizeAndCrcAsUnchangedEvenWhenHashDiffers()
        {
            PackageManifest older = BuildManifest("Demo", "1.0.0", Bundle("core", "h1", 11u, 100, "Assets/core.prefab"));
            PackageManifest newer = BuildManifest("Demo", "1.1.0", Bundle("core", "h2", 11u, 100, "Assets/core.prefab"));

            PackageComparisonResult result = PackageComparator.Compare(older, newer);

            Assert.AreEqual(0, result.ChangedCount);
            Assert.AreEqual(0, result.DownloadBytes);
        }

        [Test]
        public void CompareDirectories_FindsManifestsViaVersionFile()
        {
            string oldDirectory = Path.Combine(m_Root, "old");
            string newDirectory = Path.Combine(m_Root, "new");
            WritePackage(oldDirectory, BuildManifest("Demo", "1.0.0", Bundle("core", "h1", 11u, 100, "Assets/core.prefab")));
            WritePackage(newDirectory, BuildManifest("Demo", "1.1.0",
                Bundle("core", "h2", 22u, 120, "Assets/core.prefab")));

            PackageComparisonResult result = PackageComparator.CompareDirectories(oldDirectory, newDirectory, "Demo");

            Assert.IsTrue(result.Success, result.Error);
            Assert.AreEqual(1, result.ChangedCount);
            Assert.AreEqual(120, result.DownloadBytes);
        }

        [Test]
        public void CompareDirectories_ReportsErrorWhenManifestMissing()
        {
            string emptyDirectory = Path.Combine(m_Root, "empty");
            Directory.CreateDirectory(emptyDirectory);

            PackageComparisonResult result = PackageComparator.CompareDirectories(emptyDirectory, emptyDirectory, "Demo");

            Assert.IsFalse(result.Success);
            StringAssert.Contains("清单", result.Error);
        }

        [Test]
        public void FormatBytes_IsHumanReadable()
        {
            Assert.AreEqual("0 B", PackageComparisonResult.FormatBytes(0));
            Assert.AreEqual("1.00 KB", PackageComparisonResult.FormatBytes(1024));
            Assert.AreEqual("1.50 MB", PackageComparisonResult.FormatBytes(1024L * 1024L * 3L / 2L));
        }

        private static BundleEntry Bundle(string name, string hash, uint crc, long size, params string[] addresses)
        {
            return new BundleEntry(name, hash, crc, size, addresses, Array.Empty<string>());
        }

        private static PackageManifest BuildManifest(string packageName, string version, params BundleEntry[] bundles)
        {
            return new PackageManifest(
                PackageManifest.CurrentFormatVersion,
                packageName,
                version,
                Array.Empty<AssetEntry>(),
                bundles);
        }

        private static void WritePackage(string directory, PackageManifest manifest)
        {
            Directory.CreateDirectory(directory);
            string versionPath = Path.Combine(directory, PackageFileNaming.GetPackageVersionFileName(manifest.PackageName));
            PackageVersionFile.WriteVersion(versionPath, manifest.PackageVersion);
            string manifestPath = Path.Combine(directory,
                PackageFileNaming.GetManifestBinaryFileName(manifest.PackageName, manifest.PackageVersion));
            File.WriteAllBytes(manifestPath, ManifestSerializer.ToBytes(manifest));
        }
    }
}
