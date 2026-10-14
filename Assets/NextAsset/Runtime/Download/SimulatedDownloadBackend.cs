using System;
using System.Collections.Generic;

namespace NextAsset.Download
{
    /// <summary>
    /// 编辑器下载模拟后端：按配置速率从本地字节序列产出数据，支持区间请求与在指定字节位置注入一次失败。
    /// 速率以「经过时间 × 字节每秒」为上限逐次推进，因此传输速率受配置约束。
    /// </summary>
    public sealed class SimulatedDownloadBackend : IDownloadBackend
    {
        private sealed class Session
        {
            public byte[] Content;
            public long ServedFrom;
            public int Delivered;
            public double StartTime;
            public bool Cancelled;
        }

        private readonly Func<string, byte[]> m_Source;
        private readonly double m_BytesPerSecond;
        private readonly Func<double> m_TimeProvider;
        private readonly bool m_SupportsRange;
        private readonly long m_FailureInjectOffset;
        private readonly Dictionary<string, Session> m_Sessions = new Dictionary<string, Session>(StringComparer.Ordinal);
        private int m_NextId;
        private bool m_FailureInjected;

        public SimulatedDownloadBackend(
            Func<string, byte[]> source,
            double bytesPerSecond,
            Func<double> timeProvider = null,
            bool supportsRange = true,
            long failureInjectOffset = -1)
        {
            m_Source = source ?? throw new ArgumentNullException(nameof(source));
            m_BytesPerSecond = bytesPerSecond > 0 ? bytesPerSecond : double.MaxValue;
            m_TimeProvider = timeProvider ?? DefaultTime;
            m_SupportsRange = supportsRange;
            m_FailureInjectOffset = failureInjectOffset;
        }

        /// <summary>已注入失败的次数，供测试断言。</summary>
        public int InjectedFailureCount { get; private set; }

        public bool TryStart(string url, long startOffset, out string requestId, out string error)
        {
            requestId = null;
            if (startOffset < 0)
            {
                error = "偏移不得为负";
                return false;
            }

            byte[] content = m_Source(url);
            if (content == null)
            {
                error = "模拟源不存在：" + url;
                return false;
            }

            if (startOffset > content.Length)
            {
                error = "偏移越界：" + startOffset;
                return false;
            }

            m_NextId++;
            requestId = "sim-" + m_NextId;
            m_Sessions[requestId] = new Session
            {
                Content = content,
                ServedFrom = m_SupportsRange ? startOffset : 0L,
                StartTime = m_TimeProvider(),
            };
            error = string.Empty;
            return true;
        }

        public bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error)
        {
            error = string.Empty;
            if (requestId == null || !m_Sessions.TryGetValue(requestId, out Session session))
            {
                progress = default;
                error = "未知请求：" + requestId;
                return false;
            }

            long total = session.Content.Length;
            if (session.Cancelled)
            {
                progress = DownloadBackendProgress.Failed("已取消", session.ServedFrom, total, Slice(session, session.Delivered));
                return true;
            }

            int expected = (int)(total - session.ServedFrom);
            double elapsed = m_TimeProvider() - session.StartTime;
            if (elapsed < 0)
            {
                elapsed = 0;
            }

            int allowed = m_BytesPerSecond >= double.MaxValue
                ? expected
                : (int)Math.Floor(elapsed * m_BytesPerSecond);
            int target = Math.Min(expected, Math.Max(0, allowed));

            if (!m_FailureInjected && m_FailureInjectOffset >= 0 && m_FailureInjectOffset < total)
            {
                long failureAt = m_FailureInjectOffset - session.ServedFrom;
                if (failureAt <= target)
                {
                    m_FailureInjected = true;
                    InjectedFailureCount++;
                    session.Delivered = (int)Math.Max(0, Math.Min(failureAt, expected));
                    progress = DownloadBackendProgress.Failed(
                        "模拟传输在字节 " + m_FailureInjectOffset + " 处失败",
                        session.ServedFrom,
                        total,
                        Slice(session, session.Delivered));
                    return true;
                }
            }

            session.Delivered = target;
            byte[] data = Slice(session, session.Delivered);
            progress = session.Delivered >= expected
                ? DownloadBackendProgress.Completed(data, session.ServedFrom, total)
                : DownloadBackendProgress.Pending(session.ServedFrom, total, data);
            return true;
        }

        public bool TryCancel(string requestId, out string error)
        {
            if (requestId != null && m_Sessions.TryGetValue(requestId, out Session session))
            {
                session.Cancelled = true;
                error = string.Empty;
                return true;
            }

            error = "未知请求：" + requestId;
            return false;
        }

        private static byte[] Slice(Session session, int count)
        {
            int start = (int)session.ServedFrom;
            var result = new byte[count];
            Array.Copy(session.Content, start, result, 0, count);
            return result;
        }

        private static double DefaultTime()
        {
            return UnityEngine.Time.realtimeSinceStartupAsDouble;
        }
    }
}
