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
        [Test]
        public void DirectManifest_RejectsDuplicateAddress()
        {
            Assert.Throws<ArgumentException>(() => new PackageManifest(4, "pkg", "1",
                new[] { new AssetEntry("A", 0, "a", null), new AssetEntry("a", 0, "b", null) },
                new[] { new BundleEntry("core", "h", 1, null, null) }));
        }

        [Test]
        public void ManifestArrays_CannotMutateStoredFactsOrIndices()
        {
            var dependencies = new[] { 1 };
            var asset = new AssetEntry("a", 0, "a", dependencies);
            var assets = new[] { asset };
            var manifest = new PackageManifest(4, "pkg", "1", assets,
                new[] { new BundleEntry("core", "h", 1, new[] { "a" }, new string[0]),
                    new BundleEntry("dep", "h2", 1, new string[0], new string[0]) });
            assets[0] = null;
            dependencies[0] = 99;
            Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.IList<AssetEntry>)manifest.Assets)[0] = null);
            Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.IList<int>)asset.DependencyBundleIndices)[0] = 88);
            Assert.AreSame(asset, manifest.Assets[0]);
            Assert.AreEqual(1, asset.DependencyBundleIndices[0]);
            Assert.IsTrue(manifest.TryGetAsset("a", out var found));
            Assert.AreSame(asset, found);
        }

        [TestCase("duplicate-asset")]
        [TestCase("duplicate-bundle")]
        [TestCase("negative-size")]
        [TestCase("unsafe-file")]
        [TestCase("trailing")]
        [TestCase("unsafe-header")]
        [TestCase("metadata-collision")]
        public void InvalidManifestBytes_ReturnFailureWithoutThrowing(string kind)
        {
            var writer = new BufferWriter();
            writer.WriteInt32(4);
            writer.WriteString(kind == "unsafe-header" ? "../outside" : "pkg");
            writer.WriteString("1");
            writer.WriteInt32((int)EFileNameStyle.BundleName);
            int assetCount = kind == "duplicate-asset" ? 2 : 0;
            writer.WriteInt32(assetCount);
            for (int i = 0; i < assetCount; i++)
            {
                writer.WriteString("a"); writer.WriteInt32(0); writer.WriteString("a");
                writer.WriteString("a"); writer.WriteInt32Array(new int[0]);
            }
            int bundleCount = kind == "duplicate-bundle" ? 2 : 1;
            writer.WriteInt32(bundleCount);
            for (int i = 0; i < bundleCount; i++)
            {
                writer.WriteString(kind == "unsafe-file" ? "../escape" : kind == "metadata-collision" ? "pkg_1.bytes" : "core");
                writer.WriteString("h"); writer.WriteUInt32(0);
                writer.WriteInt64(kind == "negative-size" ? -1 : 1);
                writer.WriteInt32(0); writer.WriteInt32(0);
            }
            writer.WriteInt32(0);
            if (kind == "trailing") writer.WriteInt32(123);
            Assert.DoesNotThrow(() =>
            {
                Assert.IsFalse(ManifestDeserializer.TryRead(writer.ToArray(),
                    new ManifestReadOptions { VerifyIntegrity = false }, out var result, out var error));
                Assert.IsNull(result);
                Assert.IsNotEmpty(error);
            });
        }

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
            Assert.AreEqual(source.Assets.Count, loaded.Assets.Count);
            for (int i = 0; i < source.Assets.Count; i++)
            {
                AssetEntry expected = source.Assets[i];
                AssetEntry actual = loaded.Assets[i];
                Assert.AreEqual(expected.Address, actual.Address);
                Assert.AreEqual(expected.BundleIndex, actual.BundleIndex);
                Assert.AreEqual(expected.AssetName, actual.AssetName);
                CollectionAssert.AreEqual(expected.DependencyBundleIndices, actual.DependencyBundleIndices);
            }

            Assert.AreEqual(source.Bundles.Count, loaded.Bundles.Count);
            for (int i = 0; i < source.Bundles.Count; i++)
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

        // v4 末尾的原生文件段（含条目）仍能读入，条目丢弃，资源与包不受影响。
        // 判定点是「丢弃而不报错」：撑掉读取端的丢弃块，这条会以「清单含多余尾部字节」变红。
        // 历史产物里真有这种条目（v4 引入到原生文件能力移除之间），同版本号下不能判成损坏。
        [Test]
        public void V4_LegacyRawSection_IsReadAndDropped()
        {
            var writer = new BufferWriter();
            writer.WriteInt32(PackageManifest.CurrentFormatVersion);
            writer.WriteString("pkg");
            writer.WriteString("1.0.0");
            writer.WriteInt32((int)EFileNameStyle.BundleName);
            writer.WriteInt32(1);
            writer.WriteString("hotfixdll");
            writer.WriteInt32(0);
            writer.WriteString("hotfixdll");
            writer.WriteString("Assets/Game.Res/HotUpdate/hotfix.dll.bytes");
            writer.WriteInt32(0);
            writer.WriteInt32(1);
            writer.WriteString("core");
            writer.WriteString("h");
            writer.WriteUInt32(0u);
            writer.WriteInt64(4L);
            writer.WriteInt32(1);
            writer.WriteString("hotfixdll");
            writer.WriteInt32(0);

            // 旧产物：末尾带两个原生文件条目（该能力已移除，条目已无读路径）。
            writer.WriteInt32(2);
            for (int i = 0; i < 2; i++)
            {
                writer.WriteString("raw" + i);
                writer.WriteString("raw" + i + ".bytes");
                writer.WriteInt64(4L);
                writer.WriteUInt32(0u);
            }

            Assert.IsTrue(ManifestDeserializer.TryRead(
                writer.ToArray(),
                new ManifestReadOptions { VerifyIntegrity = false },
                out PackageManifest manifest,
                out string error), error);
            Assert.AreEqual(1, manifest.Assets.Count);
            Assert.AreEqual(1, manifest.Bundles.Count);
            Assert.AreEqual("core", manifest.Bundles[0].BundleName);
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

        // 查询快路径（原样命中）与旧路径（ToLowerInvariant 归一）必须等价：
        // 大小写折叠规则一点没改，改的只是「小写地址不必再造一个副本」。
        [TestCase("ui/按钮!@#$%^&*()", TestName = "已是小写")]
        [TestCase("UI/按钮!@#$%^&*()", TestName = "混合大小写")]
        [TestCase("Ui/按钮!@#$%^&*()", TestName = "首字母大写")]
        [TestCase("ASSETS/深层/目录/资源_01", TestName = "全大写路径")]
        public void AC8_RuntimeIndices_CaseFoldingUnchanged(string address)
        {
            PackageManifest manifest = BuildManifest();

            Assert.IsTrue(manifest.TryGetAsset(address, out AssetEntry asset), "大小写不应影响命中: " + address);
            Assert.IsNotNull(asset);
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

        // AC-4 / REQ-4：版本号不是 CurrentFormatVersion 时明确失败，构造与读取两侧都拦。
        [Test]
        public void AC4_UnsupportedFormatVersion_Fails()
        {
            Assert.Throws<ArgumentException>(() => new PackageManifest(
                PackageManifest.CurrentFormatVersion + 1, "pkg", "1.0.0",
                new[] { new AssetEntry("a", 0, "a", new int[0]) },
                new[] { new BundleEntry("core", "h", 1L, new[] { "a" }, new string[0]) }));

            byte[] bytes = ManifestSerializer.ToBytes(BuildManifest());
            // 直接把首字段改成未来版本：库完整性校验会先拦，故关闭校验只看版本判定。
            byte[] future = (byte[])bytes.Clone();
            for (int i = 0; i < 4; i++) future[i] = (byte)((PackageManifest.CurrentFormatVersion + 1) >> (8 * i));

            Assert.IsFalse(ManifestDeserializer.TryRead(
                future, new ManifestReadOptions { VerifyIntegrity = false }, out PackageManifest manifest, out string error));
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
