using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Download;
using NextAsset.FileAccess;
using NextAsset.Utility;
using NUnit.Framework;

namespace NextAsset.Download.Tests
{
    /// <summary>
    /// 落盘下载路径：可写来源能给出物理路径且后端支持流式写入时，任务不再把整包留在内存里。
    /// 这里用真实临时目录与一个「只写文件、不返回字节」的后端验证装配与校验逻辑。
    /// </summary>
    [TestFixture]
    public class DownloadStreamingTests
    {
        private string m_Root;

        [SetUp]
        public void SetUp()
        {
            m_Root = Path.Combine(Path.GetTempPath(), "NextAssetStreaming", Guid.NewGuid().ToString("N"));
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

        private static byte[] Content(int length)
        {
            var data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = (byte)((i * 17) % 253);
            }

            return data;
        }

        private static DownloadSettings Settings(int maxRetries = 0)
        {
            return new DownloadSettings(
                totalConcurrency: 1,
                vipReservedSlots: 0,
                maxStartsPerFrame: 1,
                maxRetries: maxRetries,
                backoffSeconds: new double[] { 0 });
        }

        // 流式路径下：任务不保留内存副本，校验通过后临时文件被换名成目标文件。
        [Test]
        public void StreamingBackend_WritesToDiskAndMovesIntoTarget()
        {
            byte[] content = Content(4096);
            var writable = new SandboxFileAccess(m_Root, "pkg");
            var backend = new FileWritingBackend(content);
            var request = new DownloadRequest(
                "bundle-stream", "bundle-stream", "http://test/bundle-stream",
                DownloadHash.Compute(content), CRC32.Compute(content), content.Length);
            var task = new DownloadTask(request, Settings(), backend, writable);

            Assert.IsTrue(task.StreamsToFile, "沙盒来源 + 流式后端应选择落盘路径");

            task.StartTransfer();
            for (int i = 0; i < 20 && !task.IsTerminal; i++)
            {
                task.Step();
            }

            Assert.AreEqual(EDownloadTaskState.Succeeded, task.State, task.Error);
            Assert.IsTrue(File.Exists(Path.Combine(m_Root, "bundle-stream")), "目标文件应存在");
            CollectionAssert.AreEqual(content, File.ReadAllBytes(Path.Combine(m_Root, "bundle-stream")));
            Assert.IsFalse(File.Exists(Path.Combine(m_Root, "bundle-stream.downloading")), "临时文件应被换名而不是残留");
        }

        // CRC 不符时不得覆盖目标文件，且临时文件被清理。
        [Test]
        public void StreamingBackend_CrcMismatch_FailsWithoutTouchingTarget()
        {
            byte[] content = Content(1024);
            var writable = new SandboxFileAccess(m_Root, "pkg");
            var backend = new FileWritingBackend(content);
            var request = new DownloadRequest(
                "bundle-bad", "bundle-bad", "http://test/bundle-bad",
                DownloadHash.Compute(content), CRC32.Compute(content) ^ 0xFFFFu, content.Length);
            var task = new DownloadTask(request, Settings(), backend, writable);

            task.StartTransfer();
            for (int i = 0; i < 20 && !task.IsTerminal; i++)
            {
                task.Step();
            }

            Assert.AreEqual(EDownloadTaskState.Failed, task.State);
            StringAssert.Contains("CRC32", task.Error);
            Assert.IsFalse(File.Exists(Path.Combine(m_Root, "bundle-bad")), "校验失败不得落盘到目标位置");
        }

        // NA-1：源站忽略区间请求（返回 200 全量）时，续传不得把整份响应追加在已落盘的半成品之后。
        // 真机表现是大小校验失败后直接 Failed——Fail 不走重试，任何暂停或停滞后的续传在这类源站上必然失败。
        [Test]
        public void StreamingBackend_ServerIgnoresRange_RestartsFromZeroAndSucceeds()
        {
            byte[] content = Content(2048);
            var writable = new SandboxFileAccess(m_Root, "pkg");
            var backend = new RangeIgnoringBackend(content);
            var request = new DownloadRequest(
                "bundle-range", "bundle-range", "http://test/bundle-range",
                DownloadHash.Compute(content), CRC32.Compute(content), content.Length);
            var task = new DownloadTask(request, Settings(maxRetries: 1), backend, writable, () => 0.0);

            Assert.IsTrue(task.StreamsToFile, "沙盒来源 + 流式后端应选择落盘路径");

            task.StartTransfer();
            for (int i = 0; i < 20 && !task.IsTerminal; i++)
            {
                task.Step();
                if (task.CanStart(0.0))
                {
                    task.StartTransfer();
                }
            }

            Assert.AreEqual(EDownloadTaskState.Succeeded, task.State, task.Error);
            CollectionAssert.AreEqual(
                content,
                File.ReadAllBytes(Path.Combine(m_Root, "bundle-range")),
                "落盘字节必须等于完整包体，不得把整份响应追加在半成品之后");
            CollectionAssert.AreEqual(
                new long[] { 0L, content.Length / 2, 0L },
                backend.RequestedOffsets,
                "区间被忽略后必须丢弃半成品、从零重下，且只重来一次");
            CollectionAssert.AreEqual(
                new bool[] { false, true, false },
                backend.DestinationExisted,
                "归零重下前必须由任务自己删掉半成品，不能靠后端覆盖");
        }

        // 非流式后端（如平台来源）保持旧路径：任务标记为非流式。
        [Test]
        public void BufferedBackend_DoesNotUseStreamingPath()
        {
            byte[] content = Content(64);
            var writable = new SandboxFileAccess(m_Root, "pkg");
            var backend = new FakeDownloadBackend(content);
            var request = new DownloadRequest(
                "bundle-buf", "bundle-buf", "http://test/bundle-buf",
                DownloadHash.Compute(content), CRC32.Compute(content), content.Length);
            var task = new DownloadTask(request, Settings(), backend, writable);

            Assert.IsFalse(task.StreamsToFile, "不支持流式的后端应回落到内存路径");
        }

        /// <summary>
        /// 源站忽略区间请求的流式替身：第一次请求只写半份后断线，其余请求都收到整份响应并被追加到文件末尾
        /// （DownloadHandlerFile 的追加语义），并像真实后端一样报告「服务端从 0 开始服务」。
        /// </summary>
        private sealed class RangeIgnoringBackend : IStreamingDownloadBackend
        {
            private readonly byte[] m_Content;
            private string m_Destination;
            private int m_RequestIndex;

            public RangeIgnoringBackend(byte[] content)
            {
                m_Content = content;
            }

            /// <summary>每次落盘请求的起始偏移，按调用顺序记录。</summary>
            public readonly List<long> RequestedOffsets = new List<long>();

            /// <summary>每次落盘请求开始时目标文件是否还存在：续传要追加，从零重下则要求任务已清掉半成品。</summary>
            public readonly List<bool> DestinationExisted = new List<bool>();

            public bool TryStart(string url, long startOffset, out string requestId, out string error)
            {
                requestId = null;
                error = "该替身只支持落盘写入";
                return false;
            }

            public bool TryStartToFile(string url, long startOffset, string destinationPath, out string requestId, out string error)
            {
                m_RequestIndex++;
                m_Destination = destinationPath;
                RequestedOffsets.Add(startOffset);
                DestinationExisted.Add(File.Exists(destinationPath));

                requestId = "range-" + m_RequestIndex;
                error = string.Empty;
                return true;
            }

            public bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error)
            {
                error = string.Empty;
                long requested = RequestedOffsets[RequestedOffsets.Count - 1];
                if (requested == 0 && m_RequestIndex == 1)
                {
                    // 首次请求：写完半份后连接中断。
                    int half = m_Content.Length / 2;
                    Append(half);
                    progress = DownloadBackendProgress.Failed(
                        "模拟连接中断", 0L, m_Content.Length, Array.Empty<byte>(), half);
                    return true;
                }

                // 其余请求一律收到整份响应：源站忽略 Range 头，把全量内容追加到文件末尾。
                Append(m_Content.Length);
                long length = new FileInfo(m_Destination).Length;
                progress = requested > 0
                    ? DownloadBackendProgress.Failed(
                        "服务端忽略区间请求：HTTP 200，请求偏移 " + requested, 0L, m_Content.Length, Array.Empty<byte>(), length)
                    : DownloadBackendProgress.Completed(Array.Empty<byte>(), 0L, m_Content.Length, length);
                return true;
            }

            public bool TryCancel(string requestId, out string error)
            {
                error = string.Empty;
                return true;
            }

            private void Append(int count)
            {
                using (var stream = new FileStream(m_Destination, FileMode.Append, System.IO.FileAccess.Write))
                {
                    stream.Write(m_Content, 0, count);
                }
            }
        }

        /// <summary>
        /// 只往文件里写、从不返回字节的后端：模拟 DownloadHandlerFile 的行为。
        /// 进度只通过 ReceivedBytes 报告，任务必须据此推进并从磁盘完成校验。
        /// </summary>
        private sealed class FileWritingBackend : IStreamingDownloadBackend
        {
            private readonly byte[] m_Content;
            private string m_Session;
            private int m_Written;

            public FileWritingBackend(byte[] content)
            {
                m_Content = content;
            }

            public bool TryStart(string url, long startOffset, out string requestId, out string error)
            {
                // 非流式入口不应被调用；调到了说明装配判断错了。
                requestId = null;
                error = "该替身只支持落盘写入";
                return false;
            }

            public bool TryStartToFile(string url, long startOffset, string destinationPath, out string requestId, out string error)
            {
                if (startOffset > 0)
                {
                    requestId = null;
                    error = "该替身不支持区间续传";
                    return false;
                }

                m_Written = 0;
                m_Session = destinationPath;
                File.WriteAllBytes(destinationPath, Array.Empty<byte>());
                requestId = "file-1";
                error = string.Empty;
                return true;
            }

            public bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error)
            {
                error = string.Empty;
                int step = Math.Min(1024, m_Content.Length - m_Written);
                using (var stream = new FileStream(m_Session, FileMode.Append, System.IO.FileAccess.Write))
                {
                    stream.Write(m_Content, m_Written, step);
                }

                m_Written += step;
                if (m_Written >= m_Content.Length)
                {
                    progress = DownloadBackendProgress.Completed(Array.Empty<byte>(), 0L, m_Content.Length, m_Written);
                    return true;
                }

                progress = DownloadBackendProgress.Pending(0L, -1L, Array.Empty<byte>(), m_Written);
                return true;
            }

            public bool TryCancel(string requestId, out string error)
            {
                error = string.Empty;
                return true;
            }
        }
    }
}
