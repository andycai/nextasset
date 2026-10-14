using System;
using System.Text;
using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;

namespace NextAsset.Manifest.Tests
{
    [TestFixture]
    public class ManifestRoundTripTests
    {
        private static PackageManifest BuildManifest()
        {
            var assets = new[]
            {
                new AssetEntry("assets/深层/目录/资源_01", 0, "main", new[] { 1 }),
                new AssetEntry("ui/按钮!@#$%^&*()", 1, "button", new int[0]),
            };
            var bundles = new[]
            {
                new BundleEntry("core", "hash-core", 1024L, new[] { "assets/深层/目录/资源_01" }, new[] { "base" }),
                new BundleEntry("ui", "hash-ui", 2048L, new[] { "ui/按钮!@#$%^&*()" }, new[] { "ui", "extra" }),
            };
            return new PackageManifest(PackageManifest.CurrentFormatVersion, "com.nextasset.sample", "1.2.3", assets, bundles);
        }

        // AC-1 / REQ-1 / REQ-2 / REQ-3：中文名、特殊字符与深层目录的资源往返后逐项相等。
        [Test]
        public void AC1_RoundTrip_PreservesAssetAndBundleFields()
        {
            PackageManifest source = BuildManifest();
            byte[] bytes = ManifestSerializer.ToBytes(source);
            Assert.IsTrue(ManifestDeserializer.TryRead(bytes, ManifestReadOptions.Default, out PackageManifest loaded, out string error), error);

            Assert.AreEqual(source.FormatVersion, loaded.FormatVersion);
            Assert.AreEqual(source.PackageName, loaded.PackageName);
            Assert.AreEqual(source.PackageVersion, loaded.PackageVersion);
            Assert.AreEqual(source.Assets.Length, loaded.Assets.Length);
            for (int i = 0; i < source.Assets.Length; i++)
            {
                AssetEntry expected = source.Assets[i];
                AssetEntry actual = loaded.Assets[i];
                Assert.AreEqual(expected.Address, actual.Address);
                Assert.AreEqual(expected.BundleIndex, actual.BundleIndex);
                Assert.AreEqual(expected.AssetName, actual.AssetName);
                CollectionAssert.AreEqual(expected.DependencyBundleIndices, actual.DependencyBundleIndices);
            }

            Assert.AreEqual(source.Bundles.Length, loaded.Bundles.Length);
            for (int i = 0; i < source.Bundles.Length; i++)
            {
                BundleEntry expected = source.Bundles[i];
                BundleEntry actual = loaded.Bundles[i];
                Assert.AreEqual(expected.BundleName, actual.BundleName);
                Assert.AreEqual(expected.FileHash, actual.FileHash);
                Assert.AreEqual(expected.FileSize, actual.FileSize);
                CollectionAssert.AreEqual(expected.AssetAddresses, actual.AssetAddresses);
                CollectionAssert.AreEqual(expected.Tags, actual.Tags);
            }
        }

        // T-02 DoD：同一对象重复写入得到字节相等的两次结果。
        [Test]
        public void RepeatSerialization_ProducesIdenticalBytes()
        {
            PackageManifest manifest = BuildManifest();
            CollectionAssert.AreEqual(ManifestSerializer.ToBytes(manifest), ManifestSerializer.ToBytes(manifest));
        }

        // AC-9 / REQ-13：真机清单原始字节不含资源工程路径与扩展名。
        [Test]
        public void AC9_RuntimeManifestBytes_DoNotContainAssetProjectPath()
        {
            const string sourcePath = "Assets/深层/Scenes/中文场景.prefab";
            var rules = new AddressRules();
            string address = rules.Evaluate(sourcePath);

            var assets = new[] { new AssetEntry(address, 0, "main", new int[0]) };
            var bundles = new[] { new BundleEntry("core", "hash", 10L, new[] { address }, new[] { "base" }) };
            var manifest = new PackageManifest(PackageManifest.CurrentFormatVersion, "pkg", "1.0.0", assets, bundles);
            byte[] bytes = ManifestSerializer.ToBytes(manifest);
            string text = Encoding.UTF8.GetString(bytes);

            StringAssert.Contains(address, text, "寻址键应出现在真机清单中");
            Assert.IsFalse(text.Contains(sourcePath), "真机清单不得包含资源工程路径");
            Assert.IsFalse(text.Contains(".prefab"), "真机清单不得包含资源扩展名");
            Assert.IsFalse(text.Contains("Assets/"), "真机清单不得包含工程路径前缀");
        }

        // AC-8 / REQ-12：通过寻址键、包名与包标识分别查询命中同一条目。
        [Test]
        public void AC8_RuntimeIndices_ResolveAssetAndBundle()
        {
            PackageManifest manifest = BuildManifest();

            Assert.IsTrue(manifest.TryGetAsset("UI/按钮!@#$%^&*()", out AssetEntry asset), "寻址查询应大小写归一后命中");
            Assert.AreEqual(1, asset.BundleIndex);

            Assert.IsTrue(manifest.TryGetBundle("core", out BundleEntry byName));
            Assert.IsTrue(manifest.TryGetBundleByIdentifier("core", out BundleEntry byIdentifier));
            Assert.AreSame(byName, byIdentifier, "包标识默认等于包名，两次查询应得到同一条目");
            Assert.AreEqual("hash-core", byName.FileHash);

            Assert.IsFalse(manifest.TryGetAsset("不存在的键", out AssetEntry missingAsset));
            Assert.IsNull(missingAsset);
            Assert.IsFalse(manifest.TryGetBundle("missing", out BundleEntry missingBundle));
            Assert.IsNull(missingBundle);
        }

        // AC-4 / REQ-4：读取到不支持的更高格式版本时明确失败。
        [Test]
        public void AC4_UnsupportedHigherFormatVersion_Fails()
        {
            var unsupported = new PackageManifest(
                PackageManifest.CurrentFormatVersion + 1, "pkg", "1.0.0",
                new[] { new AssetEntry("a", 0, "a", new int[0]) },
                new[] { new BundleEntry("core", "h", 1L, new[] { "a" }, new string[0]) });
            byte[] bytes = ManifestSerializer.ToBytes(unsupported);

            Assert.IsFalse(ManifestDeserializer.TryRead(bytes, ManifestReadOptions.Default, out PackageManifest manifest, out string error));
            Assert.IsNull(manifest);
            StringAssert.Contains("版本", error);
        }

        // AC-12：缺失必需字段或截断的字节序列读取失败，且不返回部分填充对象。
        [Test]
        public void AC12_MissingOrTruncatedFields_FailWithoutPartialManifest()
        {
            byte[] full = ManifestSerializer.ToBytes(BuildManifest());
            for (int length = 0; length < full.Length; length++)
            {
                var truncated = new byte[length];
                Array.Copy(full, truncated, length);
                bool ok = ManifestDeserializer.TryRead(truncated, ManifestReadOptions.Default, out PackageManifest manifest, out _);
                Assert.IsFalse(ok, "长度 " + length + " 的截断序列应读取失败");
                Assert.IsNull(manifest);
            }

            // 关闭校验后，缺字段的明文仍须失败，隔离出字段缺失路径。
            var options = new ManifestReadOptions { VerifyIntegrity = false };
            var writer = new BufferWriter();
            writer.WriteInt32(PackageManifest.CurrentFormatVersion);
            writer.WriteString("pkg");
            Assert.IsFalse(ManifestDeserializer.TryRead(writer.ToArray(), options, out PackageManifest partial, out string fieldError));
            Assert.IsNull(partial);
            Assert.IsNotEmpty(fieldError);
        }
    }
}
