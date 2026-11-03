using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NextAsset.Download;
using NextAsset.FileAccess;

namespace NextAsset.Download.Tests
{
    /// <summary>测试用内存文件来源替身：只实现下载任务需要的能力，不触碰文件系统。</summary>
    public sealed class MemoryFileAccess : IFileAccess
    {
        private readonly Dictionary<string, byte[]> m_Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        public void Seed(string path, byte[] data)
        {
            m_Files[path] = data == null ? Array.Empty<byte>() : (byte[])data.Clone();
        }

        public bool Exists(string path)
        {
            return m_Files.ContainsKey(path);
        }

        public FileAccessResult<byte[]> ReadAllBytes(string path)
        {
            return m_Files.TryGetValue(path, out byte[] data)
                ? FileAccessResult<byte[]>.Ok((byte[])data.Clone())
                : FileAccessResult<byte[]>.Fail("memory: not found: " + path);
        }

        public FileAccessResult<Stream> OpenRead(string path)
        {
            return m_Files.TryGetValue(path, out byte[] data)
                ? FileAccessResult<Stream>.Ok(new MemoryStream(data, writable: false))
                : FileAccessResult<Stream>.Fail("memory: not found: " + path);
        }

        public FileAccessResult WriteAllBytes(string path, byte[] data)
        {
            if (data == null)
            {
                return FileAccessResult.Fail("memory: data is null");
            }

            m_Files[path] = (byte[])data.Clone();
            return FileAccessResult.Ok;
        }

        public FileAccessResult Delete(string path)
        {
            return m_Files.Remove(path) ? FileAccessResult.Ok : FileAccessResult.Fail("memory: not found: " + path);
        }

        public IReadOnlyList<string> ListFiles(string path)
        {
            string prefix = string.IsNullOrEmpty(path) ? string.Empty : path.TrimEnd('/') + "/";
            return m_Files.Keys
                .Where(key => key.StartsWith(prefix, StringComparison.Ordinal) && key.IndexOf('/', prefix.Length) < 0)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToArray();
        }

        public FileAccessResult<long> GetSize(string path)
        {
            return m_Files.TryGetValue(path, out byte[] data)
                ? FileAccessResult<long>.Ok(data.Length)
                : FileAccessResult<long>.Fail("memory: not found: " + path);
        }
    }

    /// <summary>
    /// 测试用可控下载后端：按每次查询固定产出字节数，支持区间请求开关与在指定字节位置注入失败，
    /// 并记录每次请求的区间起点与地址供断言。
    /// </summary>
    public sealed class FakeDownloadBackend : IDownloadBackend
    {
        private sealed class Session
        {
            public byte[] Content;
            public long ServedFrom;
            public int Delivered;
            public bool Cancelled;
        }

        private readonly Func<string, byte[]> m_Resolver;
        private readonly int m_BytesPerStep;
        private readonly bool m_SupportsRange;
        private readonly Dictionary<string, Session> m_Sessions = new Dictionary<string, Session>(StringComparer.Ordinal);
        private int m_NextId;

        public FakeDownloadBackend(byte[] content, int bytesPerStep = int.MaxValue, bool supportsRange = true)
            : this(_ => content ?? Array.Empty<byte>(), bytesPerStep, supportsRange)
        {
        }

        public FakeDownloadBackend(Func<string, byte[]> resolver, int bytesPerStep = int.MaxValue, bool supportsRange = true)
        {
            m_Resolver = resolver ?? (_ => Array.Empty<byte>());
            m_BytesPerStep = bytesPerStep <= 0 ? int.MaxValue : bytesPerStep;
            m_SupportsRange = supportsRange;
        }

        public List<long> RequestedOffsets { get; } = new List<long>();

        public List<string> RequestedUrls { get; } = new List<string>();

        public int RequestCount => RequestedOffsets.Count;

        /// <summary>剩余可注入失败的请求次数；每次注入后递减。</summary>
        public int FailuresRemaining { get; set; }

        /// <summary>注入失败前允许收到的字节数；负数表示不注入。</summary>
        public long FailureAtBytes { get; set; } = -1;

        /// <summary>报告给任务的整文件长度；负数表示使用本地内容长度。</summary>
        public long ReportedTotalLength { get; set; } = -1;

        public bool TryStart(string url, long startOffset, out string requestId, out string error)
        {
            byte[] content = m_Resolver(url) ?? Array.Empty<byte>();
            if (startOffset < 0 || startOffset > content.Length)
            {
                requestId = null;
                error = "偏移越界";
                return false;
            }

            long servedFrom = m_SupportsRange ? startOffset : 0;
            m_NextId++;
            requestId = "req-" + m_NextId;
            m_Sessions[requestId] = new Session { Content = content, ServedFrom = servedFrom };
            RequestedOffsets.Add(startOffset);
            RequestedUrls.Add(url);
            error = string.Empty;
            return true;
        }

        public bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error)
        {
            error = string.Empty;
            if (!m_Sessions.TryGetValue(requestId, out Session session))
            {
                progress = default;
                error = "未知请求";
                return false;
            }

            long total = ReportedTotalLength >= 0 ? ReportedTotalLength : session.Content.Length;
            if (session.Cancelled)
            {
                progress = DownloadBackendProgress.Failed("已取消", session.ServedFrom, total, Slice(session, session.Delivered));
                return true;
            }

            int expected = (int)(session.Content.Length - session.ServedFrom);
            int remaining = expected - session.Delivered;
            if (remaining > 0)
            {
                session.Delivered += Math.Min(m_BytesPerStep, remaining);
            }

            byte[] data = Slice(session, session.Delivered);
            if (FailuresRemaining > 0 && FailureAtBytes >= 0 && session.Delivered >= FailureAtBytes && session.Delivered < expected)
            {
                FailuresRemaining--;
                progress = DownloadBackendProgress.Failed("注入的传输失败", session.ServedFrom, total, data);
                return true;
            }

            if (session.Delivered >= expected)
            {
                progress = DownloadBackendProgress.Completed(data, session.ServedFrom, total);
                return true;
            }

            progress = DownloadBackendProgress.Pending(session.ServedFrom, total, data);
            return true;
        }

        public bool TryCancel(string requestId, out string error)
        {
            if (m_Sessions.TryGetValue(requestId, out Session session))
            {
                session.Cancelled = true;
                error = string.Empty;
                return true;
            }

            error = "未知请求";
            return false;
        }

        private static byte[] Slice(Session session, int count)
        {
            int start = (int)session.ServedFrom;
            var result = new byte[count];
            Array.Copy(session.Content, start, result, 0, count);
            return result;
        }
    }
}
