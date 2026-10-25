#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using NextAsset.FileAccess;
using NextAsset.Utility;
using UnityEngine;
using UnityEngine.Networking;

namespace NextAsset.Platforms
{
    /// <summary>
    /// WebGL 桥接：网络请求可用，读取来自浏览器内存缓存，写入与删除不可用——包体不落盘。
    /// 本文件整体处于 WebGL 条件编译内，且在编辑器下不参与编译，工程仍可编译。
    /// </summary>
    internal sealed class WebGLPlatformBridge : IPlatformBridge
    {
        private sealed class Session
        {
            public UnityWebRequest Request;
            public string Url;
        }

        private readonly Dictionary<string, byte[]> m_Cache = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private readonly Dictionary<string, Session> m_Requests = new Dictionary<string, Session>(StringComparer.Ordinal);
        private int m_NextRequestId;

        public bool Exists(string path)
        {
            string normalized = PathUtility.Normalize(path);
            return !string.IsNullOrEmpty(normalized) && m_Cache.ContainsKey(normalized);
        }

        public bool TryReadAllBytes(string path, out byte[] data, out string error)
        {
            data = null;
            string normalized = PathUtility.Normalize(path);
            if (string.IsNullOrEmpty(normalized) || !m_Cache.TryGetValue(normalized, out byte[] cached))
            {
                error = "包体不在浏览器缓存中，且 WebGL 不提供本地持久化读取";
                return false;
            }

            data = (byte[])cached.Clone();
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// 写入进入浏览器内存缓存，不落盘（WebGL 没有可写的本地文件系统）。
        /// 下载校验通过的包体因此可以在本次会话内被加载，刷新页面后需要重新下载——
        /// 这是平台约束，不是实现缺陷；要跨会话保留只能靠 IndexedDB，属于平台侧扩展。
        /// </summary>
        public bool TryWriteAllBytes(string path, byte[] data, out string error)
        {
            string normalized = PathUtility.Normalize(path);
            if (string.IsNullOrEmpty(normalized))
            {
                error = "路径不得为空";
                return false;
            }

            if (data == null)
            {
                error = "写入数据为空";
                return false;
            }

            m_Cache[normalized] = (byte[])data.Clone();
            error = string.Empty;
            return true;
        }

        public bool TryDelete(string path, out string error)
        {
            string normalized = PathUtility.Normalize(path);
            if (string.IsNullOrEmpty(normalized))
            {
                error = "路径不得为空";
                return false;
            }

            if (!m_Cache.Remove(normalized))
            {
                error = "文件不存在: " + normalized;
                return false;
            }

            error = string.Empty;
            return true;
        }

        public bool TryListFiles(string path, out string[] files, out string error)
        {
            string prefix = PathUtility.Normalize(path);
            var matches = new List<string>();
            foreach (string key in m_Cache.Keys)
            {
                if (string.IsNullOrEmpty(prefix) || key == prefix || key.StartsWith(prefix + "/", StringComparison.Ordinal))
                {
                    matches.Add(key);
                }
            }

            files = matches.ToArray();
            error = string.Empty;
            return true;
        }

        public bool TryGetSize(string path, out long size, out string error)
        {
            size = 0L;
            string normalized = PathUtility.Normalize(path);
            if (string.IsNullOrEmpty(normalized) || !m_Cache.TryGetValue(normalized, out byte[] cached))
            {
                error = "包体不在浏览器缓存中，且 WebGL 不提供本地持久化读取";
                return false;
            }

            size = cached.Length;
            error = string.Empty;
            return true;
        }

        public bool TryStartRequest(string url, out string requestId, out string error)
        {
            requestId = null;
            if (string.IsNullOrEmpty(url))
            {
                error = "地址不得为空";
                return false;
            }

            try
            {
                var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET)
                {
                    downloadHandler = new DownloadHandlerBuffer(),
                    timeout = 0,
                };
                request.SendWebRequest();
                m_NextRequestId++;
                requestId = "webgl-" + m_NextRequestId;
                m_Requests[requestId] = new Session { Request = request, Url = url };
                error = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        public bool TryGetRequestProgress(string requestId, out float progress, out string error)
        {
            progress = 0f;
            if (requestId == null || !m_Requests.TryGetValue(requestId, out Session session))
            {
                error = "未知请求：" + requestId;
                return false;
            }

            UnityWebRequest request = session.Request;
            if (request.result == UnityWebRequest.Result.InProgress)
            {
                progress = request.downloadProgress;
                error = string.Empty;
                return true;
            }

            if (request.result == UnityWebRequest.Result.Success)
            {
                byte[] payload = request.downloadHandler != null ? request.downloadHandler.data : null;
                if (payload != null)
                {
                    m_Cache[PathUtility.Normalize(session.Url)] = (byte[])payload.Clone();
                }

                progress = 1f;
                error = string.Empty;
                DisposeRequest(requestId, request);
                return true;
            }

            error = "HTTP " + request.responseCode + "：" + (request.error ?? string.Empty);
            DisposeRequest(requestId, request);
            return false;
        }

        public bool TryCancelRequest(string requestId, out string error)
        {
            if (requestId == null || !m_Requests.TryGetValue(requestId, out Session session))
            {
                error = "未知请求：" + requestId;
                return false;
            }

            try
            {
                session.Request.Abort();
                error = string.Empty;
            }
            catch (Exception exception)
            {
                error = exception.Message;
            }

            DisposeRequest(requestId, session.Request);
            return string.IsNullOrEmpty(error);
        }

        private void DisposeRequest(string requestId, UnityWebRequest request)
        {
            m_Requests.Remove(requestId);
            request.Dispose();
        }
    }
}
#endif
