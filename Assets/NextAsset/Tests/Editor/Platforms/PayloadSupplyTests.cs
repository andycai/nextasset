using System;
using NextAsset.FileAccess;
using NextAsset.Loading;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Platforms.Tests
{
    /// <summary>
    /// 平台包体供给的可判定部分：异步供给端口与「可写来源优先、内置兜底」的顺序。
    /// WebGL / 小游戏的浏览器与真机行为仍需人工验收，这里只钉住能在编辑器中判定的契约。
    /// </summary>
    [TestFixture]
    public class PayloadSupplyTests
    {
        // 本地来源：第一次轮询就完成，且可写来源优先于内置来源。
        [Test]
        public void FileProvider_PrefersWritableOverBuiltin()
        {
            var builtin = new MemoryAccess();
            builtin.Seed("bundle-a", new byte[] { 1 });
            var writable = new MemoryAccess();
            writable.Seed("bundle-a", new byte[] { 2 });

            var provider = new FileAccessPayloadProvider(builtin, writable);
            object handle = provider.BeginFetch("bundle-a");
            EPayloadFetchStatus status = provider.TryTake(handle, out byte[] payload, out string error);

            Assert.AreEqual(EPayloadFetchStatus.Succeeded, status, error);
            CollectionAssert.AreEqual(new byte[] { 2 }, payload, "已下载的包体应覆盖内置旧包");
        }

        // 可写来源没有时回落到内置来源。
        [Test]
        public void FileProvider_FallsBackToBuiltin()
        {
            var builtin = new MemoryAccess();
            builtin.Seed("bundle-a", new byte[] { 7 });
            var writable = new MemoryAccess();

            var provider = new FileAccessPayloadProvider(builtin, writable);
            EPayloadFetchStatus status = provider.TryTake(provider.BeginFetch("bundle-a"), out byte[] payload, out string error);

            Assert.AreEqual(EPayloadFetchStatus.Succeeded, status, error);
            CollectionAssert.AreEqual(new byte[] { 7 }, payload);
        }

        // 两处都没有：失败并说明文件名，而不是静默返回空字节。
        [Test]
        public void FileProvider_MissingPayload_FailsWithFileName()
        {
            var builtin = new MemoryAccess();
            var provider = new FileAccessPayloadProvider(builtin, null);

            EPayloadFetchStatus status = provider.TryTake(provider.BeginFetch("missing.bundle"), out byte[] payload, out string error);

            Assert.AreEqual(EPayloadFetchStatus.Failed, status);
            Assert.IsNull(payload);
            StringAssert.Contains("missing.bundle", error);
        }

        // 已经是 URL 形态的内置目录才需要异步网络供给；普通目录仍走同步读取。
        [Test]
        public void PayloadProviders_ChoosesUrlFetchOnlyForUrlRoots()
        {
            // 编辑器下 streamingAssetsPath 是普通目录，因此必须选择本地同步供给。
            IBundlePayloadProvider provider = PayloadProviders.CreateFor(
                EPackageMode.Offline, "core", null,
                new FileAccessSet(new MemoryAccess(), null));

            Assert.IsInstanceOf<FileAccessPayloadProvider>(provider,
                "普通目录不得走网络供给，否则编辑器与真机会走出两条不同路径");
        }

        /// <summary>只实现读取能力的内存来源。</summary>
        private sealed class MemoryAccess : IFileAccess
        {
            private readonly System.Collections.Generic.Dictionary<string, byte[]> m_Files =
                new System.Collections.Generic.Dictionary<string, byte[]>(StringComparer.Ordinal);

            public void Seed(string path, byte[] data)
            {
                m_Files[path] = data;
            }

            public bool Exists(string path)
            {
                return m_Files.ContainsKey(path);
            }

            public FileAccessResult<byte[]> ReadAllBytes(string path)
            {
                return m_Files.TryGetValue(path, out byte[] data)
                    ? FileAccessResult<byte[]>.Ok(data)
                    : FileAccessResult<byte[]>.Fail("not found");
            }

            public FileAccessResult<System.IO.Stream> OpenRead(string path)
            {
                return FileAccessResult<System.IO.Stream>.Fail("unsupported");
            }

            public FileAccessResult WriteAllBytes(string path, byte[] data)
            {
                return FileAccessResult.Fail("read only");
            }

            public FileAccessResult Delete(string path)
            {
                return FileAccessResult.Fail("read only");
            }

            public System.Collections.Generic.IReadOnlyList<string> ListFiles(string path)
            {
                return Array.Empty<string>();
            }

            public FileAccessResult<long> GetSize(string path)
            {
                return m_Files.TryGetValue(path, out byte[] data)
                    ? FileAccessResult<long>.Ok(data.Length)
                    : FileAccessResult<long>.Fail("not found");
            }
        }
    }
}
