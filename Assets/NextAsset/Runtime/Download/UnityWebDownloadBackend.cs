using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine.Networking;

namespace NextAsset.Download
{
    /// <summary>
    /// 基于标准网络请求的下载后端：发起带可选区间请求头的 GET，查询进度与已收字节，取消时中止请求。
    /// 服务端忽略区间请求头时返回整文件内容并把服务起点报告为 0，由任务识别并回落整文件重下。
    /// <para>
    /// 同时实现 <see cref="IStreamingDownloadBackend"/>：包体直接写进目标文件，内存里不留整包副本。
    /// 任务在可写来源支持物理路径时优先走这条路径，否则回落到原来的驻留内存语义。
    /// </para>
    /// </summary>
    public sealed class UnityWebDownloadBackend : IStreamingDownloadBackend
    {
        private sealed class Session
        {
            public UnityWebRequest Request;
            public long RequestedOffset;
            public bool Cancelled;
            public bool ToFile;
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

        /// <summary>
        /// 直接把响应体写进目标文件：开始时按 startOffset 决定是否追加。
        /// 内存占用与包体大小无关，这是大包在移动端的默认路径。
        /// </summary>
        public bool TryStartToFile(
            string url,
            long startOffset,
            string destinationPath,
            out string requestId,
            out string error)
        {
            requestId = null;
            if (string.IsNullOrEmpty(url))
            {
                error = "地址不得为空";
                return false;
            }

            if (string.IsNullOrEmpty(destinationPath))
            {
                error = "目标路径不得为空";
                return false;
            }

            if (startOffset < 0)
            {
                error = "偏移不得为负";
                return false;
            }

            try
            {
                // 追加语义依赖目标文件已有的字节数：调用方必须先保证它等于 startOffset。
                var handler = new DownloadHandlerFile(destinationPath, startOffset > 0);
                var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET)
                {
                    downloadHandler = handler,
                    timeout = 0,
                };
                if (startOffset > 0)
                {
                    request.SetRequestHeader("Range", "bytes=" + startOffset.ToString(CultureInfo.InvariantCulture) + "-");
                }

                request.SendWebRequest();
                m_NextId++;
                requestId = "web-file-" + m_NextId;
                m_Sessions[requestId] = new Session
                {
                    Request = request,
                    RequestedOffset = startOffset,
                    ToFile = true,
                };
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
                if (session.ToFile)
                {
                    // 流式会话没有内存副本：以已下载字节数报告进度，不构造中间数组。
                    long written = session.RequestedOffset + (long)request.downloadedBytes;
                    progress = DownloadBackendProgress.Pending(session.RequestedOffset, -1L, Array.Empty<byte>(), written);
                    return true;
                }

                long received = request.downloadHandler != null ? request.downloadHandler.data?.Length ?? 0 : 0;
                progress = DownloadBackendProgress.Pending(session.RequestedOffset, -1L, new byte[received]);
                return true;
            }

            byte[] data = session.ToFile
                ? Array.Empty<byte>()
                : request.downloadHandler != null ? request.downloadHandler.data ?? Array.Empty<byte>() : Array.Empty<byte>();
            long receivedBytes = session.ToFile ? session.RequestedOffset + (long)request.downloadedBytes : 0L;
            if (request.result != UnityWebRequest.Result.Success)
            {
                string failure = "HTTP " + request.responseCode + "：" + (request.error ?? string.Empty);
                m_Sessions.Remove(requestId);
                request.Dispose();
                progress = DownloadBackendProgress.Failed(failure, session.RequestedOffset, -1L, data, receivedBytes);
                return true;
            }

            if (session.ToFile)
            {
                // 追加语义只在服务端真的返回区间（206）时成立：忽略区间请求的源站返回 200 整文件，
                // 而 DownloadHandlerFile 已经把它追加在已落盘偏移之后，这份临时文件不可信。
                long responseCode = request.responseCode;
                long downloaded = (long)request.downloadedBytes;
                m_Sessions.Remove(requestId);
                request.Dispose();
                if (session.RequestedOffset > 0 && responseCode != 206)
                {
                    // 按「服务端从 0 开始服务」报失败：任务据此丢弃半成品并从零重下。
                    progress = DownloadBackendProgress.Failed(
                        "服务端忽略区间请求：HTTP " + responseCode + "，请求偏移 " + session.RequestedOffset,
                        0L,
                        downloaded,
                        Array.Empty<byte>(),
                        receivedBytes);
                    return true;
                }

                progress = DownloadBackendProgress.Completed(
                    Array.Empty<byte>(), session.RequestedOffset, receivedBytes, receivedBytes);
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
