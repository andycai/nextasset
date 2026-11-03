using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace NextAsset.FileAccess.Tests
{
    [TestFixture]
    public class FileAccessContractTests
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

        [Test]
        public void PlatformFactory_IsolatesPackagesAcrossAllFileOperations()
        {
            var bridge = new StubPlatformBridge();
            var a = FileAccessFactory.Create(EFileAccessMode.Online, "a", bridge).Writable;
            var b = FileAccessFactory.Create(EFileAccessMode.Online, "b", bridge).Writable;
            Assert.IsTrue(a.WriteAllBytes("same", new byte[] { 1 }).Success);
            Assert.IsFalse(b.Exists("same"));
            Assert.IsTrue(b.WriteAllBytes("same", new byte[] { 2, 3 }).Success);
            CollectionAssert.AreEqual(new byte[] { 1 }, a.ReadAllBytes("same").Value);
            Assert.AreEqual(1, a.GetSize("same").Value);
            CollectionAssert.AreEqual(new[] { "same" }, a.ListFiles(""));
            Assert.IsTrue(a.Delete("same").Success);
            Assert.IsTrue(b.Exists("same"));
            Assert.IsFalse(a.WriteAllBytes("../b/escape", new byte[] { 9 }).Success);
            Assert.IsFalse(a.ReadAllBytes("/b/same").Success);
        }

        // AC-1 / REQ-4：写入后整体读取，逐字节相等。
        [Test]
        public void Sandbox_WriteThenRead_RoundTripsBytesExactly()
        {
            var sandbox = NewSandbox();
            byte[] payload = { 0, 1, 2, 0x7F, 0x80, 0xFF, 42 };

            var write = sandbox.WriteAllBytes("pkg/data.bin", payload);
            Assert.IsTrue(write.Success, write.Error);

            var read = sandbox.ReadAllBytes("pkg/data.bin");
            Assert.IsTrue(read.Success, read.Error);
            Assert.AreEqual(payload, read.Value);
        }

        // AC-2 / T-02：整体读取与流式分块读取内容逐字节相等。
        [Test]
        public void Builtin_ReadAllAndStream_ProduceIdenticalBytes()
        {
            string builtinRoot = Path.Combine(m_TempRoot, "builtin");
            Directory.CreateDirectory(builtinRoot);
            byte[] payload = new byte[64];
            for (int i = 0; i < payload.Length; i++)
            {
                payload[i] = (byte)((i * 7) + 3);
            }

            File.WriteAllBytes(Path.Combine(builtinRoot, "payload.bin"), payload);

            var builtin = new BuiltinFileAccess(builtinRoot);
            var all = builtin.ReadAllBytes("payload.bin");
            Assert.IsTrue(all.Success, all.Error);
            Assert.AreEqual(payload, all.Value);

            var streamResult = builtin.OpenRead("payload.bin");
            Assert.IsTrue(streamResult.Success, streamResult.Error);
            var chunked = new List<byte>();
            byte[] buffer = new byte[7];
            using (Stream stream = streamResult.Value)
            {
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    for (int i = 0; i < read; i++)
                    {
                        chunked.Add(buffer[i]);
                    }
                }
            }

            Assert.AreEqual(all.Value, chunked.ToArray());
        }

        // AC-3 / REQ-2：读取不存在的文件返回失败结论，且不产生未捕获异常。
        [Test]
        public void ReadMissing_ReturnsFailureWithoutThrowing()
        {
            var sandbox = NewSandbox();
            Assert.DoesNotThrow(() =>
            {
                var read = sandbox.ReadAllBytes("missing.bin");
                Assert.IsFalse(read.Success);
                Assert.IsNotEmpty(read.Error);

                var stream = sandbox.OpenRead("missing.bin");
                Assert.IsFalse(stream.Success);
                Assert.IsNotEmpty(stream.Error);

                var size = sandbox.GetSize("missing.bin");
                Assert.IsFalse(size.Success);
            });
        }

        // AC-4 / REQ-8：只读来源拒绝写入与删除，目标目录不产生任何新文件。
        [Test]
        public void Builtin_RejectsWriteAndDelete_WithoutSideEffects()
        {
            string builtinRoot = Path.Combine(m_TempRoot, "builtin");
            Directory.CreateDirectory(builtinRoot);
            File.WriteAllBytes(Path.Combine(builtinRoot, "existing.bin"), new byte[] { 9, 9 });

            var builtin = new BuiltinFileAccess(builtinRoot);
            string[] before = Directory.GetFileSystemEntries(builtinRoot);

            var write = builtin.WriteAllBytes("new.bin", new byte[] { 1 });
            var delete = builtin.Delete("existing.bin");
            Assert.IsFalse(write.Success);
            Assert.IsFalse(delete.Success);

            CollectionAssert.AreEquivalent(before, Directory.GetFileSystemEntries(builtinRoot));
            Assert.IsTrue(builtin.Exists("existing.bin"), "只读来源不得删除既有文件");
        }

        // AC-5 / REQ-4：写入不存在的多层子目录路径成功，随后可被读取。
        [Test]
        public void Sandbox_WriteCreatesMissingNestedDirectories()
        {
            var sandbox = NewSandbox();
            byte[] payload = { 5, 4, 3, 2, 1 };

            var write = sandbox.WriteAllBytes("a/b/c/deep.bin", payload);
            Assert.IsTrue(write.Success, write.Error);

            var read = sandbox.ReadAllBytes("a/b/c/deep.bin");
            Assert.IsTrue(read.Success, read.Error);
            Assert.AreEqual(payload, read.Value);
        }

        // AC-6 / REQ-5：删除不存在目标返回失败且不抛异常；连续删除同一文件两次同样如此。
        [Test]
        public void DeleteMissing_FailsAndRepeatedDeleteDoesNotThrow()
        {
            var sandbox = NewSandbox();
            Assert.DoesNotThrow(() =>
            {
                var first = sandbox.Delete("never-created.bin");
                Assert.IsFalse(first.Success);

                var second = sandbox.Delete("never-created.bin");
                Assert.IsFalse(second.Success);
            });

            Assert.IsTrue(sandbox.WriteAllBytes("once.bin", new byte[] { 1 }).Success);
            Assert.IsTrue(sandbox.Delete("once.bin").Success);
            Assert.DoesNotThrow(() =>
            {
                var again = sandbox.Delete("once.bin");
                Assert.IsFalse(again.Success);
            });
        }

        // AC-7 / REQ-6：列目录一个不存在的目录返回空结果而不是失败。
        [Test]
        public void ListMissingDirectory_ReturnsEmpty()
        {
            var sandbox = NewSandbox();
            IReadOnlyList<string> entries = null;
            Assert.DoesNotThrow(() => entries = sandbox.ListFiles("no/such/dir"));
            Assert.IsNotNull(entries);
            Assert.AreEqual(0, entries.Count);
        }

        // AC-8 / REQ-6：列目录条目与实际文件集合一致，且不含子目录中的文件。
        [Test]
        public void ListFiles_MatchesActualFiles_ExcludingSubdirectories()
        {
            var sandbox = NewSandbox();
            Assert.IsTrue(sandbox.WriteAllBytes("list/a.txt", new byte[] { 1 }).Success);
            Assert.IsTrue(sandbox.WriteAllBytes("list/b.txt", new byte[] { 2 }).Success);
            Assert.IsTrue(sandbox.WriteAllBytes("list/sub/c.txt", new byte[] { 3 }).Success);

            var names = sandbox.ListFiles("list").Select(Path.GetFileName).OrderBy(name => name).ToArray();
            var actual = Directory.GetFiles(Path.Combine(m_TempRoot, "list")).Select(Path.GetFileName).OrderBy(name => name).ToArray();

            CollectionAssert.AreEqual(new[] { "a.txt", "b.txt" }, names);
            CollectionAssert.AreEqual(actual, names);
        }

        // AC-9：编辑器工程目录来源按工程相对路径读取，内容与磁盘一致。
        [Test]
        public void EditorSource_ReadsProjectRelativeFile_ContentMatchesDisk()
        {
            string projectRoot = Path.Combine(m_TempRoot, "project");
            const string relative = "Packages/manifest.json";
            string physical = Path.Combine(projectRoot, "Packages", "manifest.json");
            Directory.CreateDirectory(Path.GetDirectoryName(physical));
            byte[] expected = System.Text.Encoding.UTF8.GetBytes("{\"dependencies\":{}}");
            File.WriteAllBytes(physical, expected);

            var editor = new EditorFileAccess(projectRoot);
            var read = editor.ReadAllBytes(relative);
            Assert.IsTrue(read.Success, read.Error);
            Assert.AreEqual(expected, read.Value);
            Assert.AreEqual(File.ReadAllBytes(physical), read.Value);

            Assert.IsFalse(editor.WriteAllBytes(relative, new byte[] { 1 }).Success, "编辑器来源只读");
        }

        // REQ-7 / T-06：三种运行模式分别装配来源，组合符合定义。
        [Test]
        public void Factory_AssemblesSourcesPerMode()
        {
            var editor = FileAccessFactory.Create(EFileAccessMode.EditorSimulation, "com.nextasset.test");
            Assert.IsNotNull(editor.ReadOnly);
            Assert.IsInstanceOf<EditorFileAccess>(editor.ReadOnly);
            Assert.IsNotNull(editor.Writable);

            var offline = FileAccessFactory.Create(EFileAccessMode.Offline, "com.nextasset.test");
            Assert.IsNotNull(offline.ReadOnly);
            Assert.IsInstanceOf<BuiltinFileAccess>(offline.ReadOnly);
            Assert.IsNull(offline.Writable, "离线模式无下载能力，不应装配可写来源");

            var onlineSandbox = FileAccessFactory.Create(EFileAccessMode.Online, "com.nextasset.test");
            Assert.IsNotNull(onlineSandbox.Writable);
            Assert.IsInstanceOf<SandboxFileAccess>(onlineSandbox.Writable);

            var onlinePlatform = FileAccessFactory.Create(EFileAccessMode.Online, "com.nextasset.test", new StubPlatformBridge());
            Assert.IsNotNull(onlinePlatform.ReadOnly);
            Assert.IsInstanceOf<PlatformFileAccess>(onlinePlatform.Writable, "在线模式在平台运行时用平台来源替换沙盒来源");
        }

        // REQ-11 / T-06：两个根路径均含包名子目录且互不相同。
        [Test]
        public void RootResolver_ProducesDistinctPackageScopedRoots()
        {
            const string packageName = "com.nextasset.test";
            string builtin = FileRootResolver.ResolveBuiltinRoot(packageName);
            string sandbox = FileRootResolver.ResolveSandboxRoot(packageName);

            Assert.IsNotNull(builtin);
            Assert.IsNotNull(sandbox);
            StringAssert.Contains(packageName, builtin);
            StringAssert.Contains(packageName, sandbox);
            Assert.AreNotEqual(builtin, sandbox);

            string separator = Path.DirectorySeparatorChar == '/' ? "/" : "\\";
            Assert.IsTrue(builtin.EndsWith(packageName) || builtin.EndsWith(packageName.Replace("/", separator)));
            Assert.IsTrue(sandbox.EndsWith(packageName) || sandbox.EndsWith(packageName.Replace("/", separator)));
        }

        // REQ-10 / T-04：测试替身桥接下七方法语义与其它来源一致。
        [Test]
        public void PlatformSource_TranslatesSevenMethodsThroughBridge()
        {
            var platform = new PlatformFileAccess(new StubPlatformBridge());

            Assert.IsTrue(platform.WriteAllBytes("p/x.bin", new byte[] { 1, 2, 3 }).Success);
            Assert.IsTrue(platform.Exists("p/x.bin"));

            var read = platform.ReadAllBytes("p/x.bin");
            Assert.IsTrue(read.Success, read.Error);
            Assert.AreEqual(new byte[] { 1, 2, 3 }, read.Value);

            var size = platform.GetSize("p/x.bin");
            Assert.IsTrue(size.Success, size.Error);
            Assert.AreEqual(3, size.Value);

            var listed = platform.ListFiles("p");
            Assert.AreEqual(1, listed.Count);
            Assert.AreEqual("x.bin", Path.GetFileName(listed[0]));

            var stream = platform.OpenRead("p/x.bin");
            Assert.IsTrue(stream.Success, stream.Error);
            using (var memory = new MemoryStream())
            {
                stream.Value.CopyTo(memory);
                Assert.AreEqual(new byte[] { 1, 2, 3 }, memory.ToArray());
            }

            Assert.IsTrue(platform.Delete("p/x.bin").Success);
            Assert.IsFalse(platform.Exists("p/x.bin"));

            var missing = platform.ReadAllBytes("p/none.bin");
            Assert.IsFalse(missing.Success);
            Assert.IsNotEmpty(missing.Error);
        }

        // REQ-10：默认桥接的全部能力返回不可用结论且不抛异常。
        [Test]
        public void UnavailablePlatformBridge_ReportsFailuresWithoutThrowing()
        {
            var platform = new PlatformFileAccess(new UnavailablePlatformBridge());
            Assert.DoesNotThrow(() =>
            {
                Assert.IsFalse(platform.Exists("x"));
                Assert.IsFalse(platform.ReadAllBytes("x").Success);
                Assert.IsFalse(platform.OpenRead("x").Success);
                Assert.IsFalse(platform.WriteAllBytes("x", new byte[] { 1 }).Success);
                Assert.IsFalse(platform.Delete("x").Success);
                Assert.IsFalse(platform.GetSize("x").Success);
                Assert.AreEqual(0, platform.ListFiles("x").Count);
            });
        }

        // REQ-1：接口可被内存替身实现，七方法契约语义一致。
        [Test]
        public void StubSource_ImplementsSevenMethodContract()
        {
            IFileAccess stub = new StubFileAccess();

            Assert.IsFalse(stub.Exists("a"));
            Assert.IsTrue(stub.WriteAllBytes("a", new byte[] { 7 }).Success);
            Assert.IsTrue(stub.Exists("a"));

            var size = stub.GetSize("a");
            Assert.IsTrue(size.Success, size.Error);
            Assert.AreEqual(1, size.Value);

            var read = stub.ReadAllBytes("a");
            Assert.IsTrue(read.Success, read.Error);
            Assert.AreEqual(new byte[] { 7 }, read.Value);

            var stream = stub.OpenRead("a");
            Assert.IsTrue(stream.Success, stream.Error);
            using (Stream value = stream.Value)
            {
                Assert.AreEqual(7, value.ReadByte());
            }

            Assert.AreEqual(1, stub.ListFiles(string.Empty).Count);
            Assert.IsTrue(stub.Delete("a").Success);
            Assert.IsFalse(stub.Exists("a"));
        }

        private sealed class StubPlatformBridge : IPlatformBridge
        {
            private readonly Dictionary<string, byte[]> m_Files = new Dictionary<string, byte[]>();
            private readonly Dictionary<string, float> m_Requests = new Dictionary<string, float>();

            public bool Exists(string path)
            {
                return m_Files.ContainsKey(path);
            }

            public bool TryReadAllBytes(string path, out byte[] data, out string error)
            {
                if (m_Files.TryGetValue(path, out byte[] stored))
                {
                    data = (byte[])stored.Clone();
                    error = string.Empty;
                    return true;
                }

                data = null;
                error = "bridge: not found: " + path;
                return false;
            }

            public bool TryWriteAllBytes(string path, byte[] data, out string error)
            {
                m_Files[path] = data == null ? new byte[0] : (byte[])data.Clone();
                error = string.Empty;
                return true;
            }

            public bool TryDelete(string path, out string error)
            {
                if (m_Files.Remove(path))
                {
                    error = string.Empty;
                    return true;
                }

                error = "bridge: not found: " + path;
                return false;
            }

            public bool TryListFiles(string path, out string[] files, out string error)
            {
                string prefix = path + "/";
                files = m_Files.Keys
                    .Where(key => key.StartsWith(prefix) && key.IndexOf('/', prefix.Length) < 0)
                    .OrderBy(key => key)
                    .ToArray();
                error = string.Empty;
                return true;
            }

            public bool TryGetSize(string path, out long size, out string error)
            {
                if (m_Files.TryGetValue(path, out byte[] stored))
                {
                    size = stored.Length;
                    error = string.Empty;
                    return true;
                }

                size = 0;
                error = "bridge: not found: " + path;
                return false;
            }

            public bool TryStartRequest(string url, out string requestId, out string error)
            {
                requestId = "req-" + m_Requests.Count;
                m_Requests[requestId] = 0.5f;
                error = string.Empty;
                return true;
            }

            public bool TryGetRequestProgress(string requestId, out float progress, out string error)
            {
                if (m_Requests.TryGetValue(requestId, out progress))
                {
                    error = string.Empty;
                    return true;
                }

                progress = 0f;
                error = "bridge: unknown request";
                return false;
            }

            public bool TryCancelRequest(string requestId, out string error)
            {
                m_Requests.Remove(requestId);
                error = string.Empty;
                return true;
            }
        }
    }
}
