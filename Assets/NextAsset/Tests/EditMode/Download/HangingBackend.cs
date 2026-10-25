using System;
using System.Collections.Generic;
using NextAsset.Download;

namespace NextAsset.Download.Tests
{
    /// <summary>
    /// 半开连接替身：请求能被发起、也能被取消，但永远只报「进行中」且不收任何字节。
    /// 用来复现「连接卡死导致更新界面永久转圈」这一真实弱网故障，而不是靠缩短超时碰运气。
    /// </summary>
    public sealed class HangingDownloadBackend : IDownloadBackend
    {
        private readonly HashSet<string> m_Sessions = new HashSet<string>(StringComparer.Ordinal);
        private int m_NextId;

        /// <summary>失败前的响应体：设为非空时可模拟「卡死之后又收到坏数据」。</summary>
        public byte[] Payload { get; set; } = Array.Empty<byte>();

        public int StartCount { get; private set; }

        public int CancelCount { get; private set; }

        public bool TryStart(string url, long startOffset, out string requestId, out string error)
        {
            m_NextId++;
            requestId = "hang-" + m_NextId;
            m_Sessions.Add(requestId);
            StartCount++;
            error = string.Empty;
            return true;
        }

        public bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error)
        {
            error = string.Empty;
            if (!m_Sessions.Contains(requestId))
            {
                progress = default;
                error = "未知请求";
                return false;
            }

            // 永远停在「进行中」，从不推进任何字节。
            progress = DownloadBackendProgress.Pending(0L, -1L, Payload);
            return true;
        }

        public bool TryCancel(string requestId, out string error)
        {
            m_Sessions.Remove(requestId);
            CancelCount++;
            error = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// 前 N 次发起直接失败的替身：验证传输层失败的重试与退避，而不牵扯字节流。
    /// </summary>
    public sealed class FlakyStartBackend : IDownloadBackend
    {
        private readonly byte[] m_Content;
        private readonly List<double> m_StartTimes;
        private readonly Func<double> m_Clock;
        private int m_RemainingFailures;
        private int m_NextId;

        public FlakyStartBackend(byte[] content, int failures, Func<double> clock, List<double> startTimes = null)
        {
            m_Content = content ?? Array.Empty<byte>();
            m_RemainingFailures = failures;
            m_Clock = clock ?? (() => 0);
            m_StartTimes = startTimes;
        }

        public int StartCount { get; private set; }

        public bool TryStart(string url, long startOffset, out string requestId, out string error)
        {
            StartCount++;
            m_StartTimes?.Add(m_Clock());
            if (m_RemainingFailures > 0)
            {
                m_RemainingFailures--;
                requestId = null;
                error = "注入的发起失败";
                return false;
            }

            m_NextId++;
            requestId = "flaky-" + m_NextId;
            error = string.Empty;
            return true;
        }

        public bool TryQuery(string requestId, out DownloadBackendProgress progress, out string error)
        {
            error = string.Empty;
            progress = DownloadBackendProgress.Completed(m_Content, 0L, m_Content.Length);
            return true;
        }

        public bool TryCancel(string requestId, out string error)
        {
            error = string.Empty;
            return true;
        }
    }
}
