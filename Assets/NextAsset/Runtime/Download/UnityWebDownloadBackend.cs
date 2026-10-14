using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine.Networking;

namespace NextAsset.Download
{
    /// <summary>
    /// 基于标准网络请求的下载后端：发起带可选区间请求头的 GET，查询进度与已收字节，取消时中止请求。
    /// 服务端忽略区间请求头时返回整文件内容并把服务起点报告为 0，由任务识别并回落整文件重下。
    /// </summary>
    public sealed class UnityWebDownloadBackend : IDownloadBackend
    {
        private sealed class Session
        {
            public UnityWebRequest Request;
            public long RequestedOffset;
            public bool Cancelled;
        }

        private readonly Dictionary<string, Session> m_Sessions = new Dictionary<string, Session>(StringComparer.Ordinal);
        private int m_NextId;

        public bool TryStart(string url, long startOffset, out string requestId, out string error)
        {
            requestId = null;
            if (string.IsNullOrEmpty(url))
            {
                error = "地址不得为空";
                return false;
            }

            if (startOffset < 0)
            {
                error = "偏移不得为负";
                return false;
            }

            try
            {
                var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET)
                {
                    downloadHandler = new DownloadHandlerBuffer(),
                    timeout = 0,
                };
                if (startOffset > 0)
                {
                    request.SetRequestHeader("Range", "bytes=" + startOffset.ToString(CultureInfo.InvariantCulture) + "-");
                }

                request.SendWebRequest();
                m_NextId++;
                requestId = "web-" + m_NextId;
                m_Sessions[requestId] = new Session { Request = request, RequestedOffset = startOffset };
                error = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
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

            UnityWebRequest request = session.Request;
            if (session.Cancelled)
            {
                progress = DownloadBackendProgress.Failed("已取消", session.RequestedOffset, -1L, Array.Empty<byte>());
                return true;
            }

            if (request.result == UnityWebRequest.Result.InProgress)
            {
                long received = request.downloadHandler != null ? request.downloadHandler.data?.Length ?? 0 : 0;
                progress = DownloadBackendProgress.Pending(session.RequestedOffset, -1L, new byte[received]);
                return true;
            }

            byte[] data = request.downloadHandler != null ? request.downloadHandler.data ?? Array.Empty<byte>() : Array.Empty<byte>();
            if (request.result != UnityWebRequest.Result.Success)
            {
                string failure = "HTTP " + request.responseCode + "：" + (request.error ?? string.Empty);
                m_Sessions.Remove(requestId);
                request.Dispose();
                progress = DownloadBackendProgress.Failed(failure, session.RequestedOffset, -1L, data);
                return true;
            }

            long servedFrom = request.responseCode == 206 ? session.RequestedOffset : 0L;
            long totalLength = ParseTotalLength(request.GetResponseHeader("Content-Range"));
            if (totalLength < 0)
            {
                totalLength = servedFrom + data.Length;
            }

            m_Sessions.Remove(requestId);
            request.Dispose();
            progress = DownloadBackendProgress.Completed(data, servedFrom, totalLength);
            return true;
        }

        public bool TryCancel(string requestId, out string error)
        {
            if (requestId == null || !m_Sessions.TryGetValue(requestId, out Session session))
            {
                error = "未知请求：" + requestId;
                return false;
            }

            session.Cancelled = true;
            try
            {
                session.Request.Abort();
                session.Request.Dispose();
            }
            catch (Exception exception)
            {
                error = exception.Message;
                m_Sessions.Remove(requestId);
                return false;
            }

            m_Sessions.Remove(requestId);
            error = string.Empty;
            return true;
        }

        /// <summary>解析 Content-Range 的「bytes start-end/total」；缺失或不可解析时返回 -1。</summary>
        private static long ParseTotalLength(string contentRange)
        {
            if (string.IsNullOrEmpty(contentRange))
            {
                return -1L;
            }

            int slash = contentRange.LastIndexOf('/');
            if (slash < 0 || slash == contentRange.Length - 1)
            {
                return -1L;
            }

            return long.TryParse(contentRange.Substring(slash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long total)
                ? total
                : -1L;
        }
    }
}
