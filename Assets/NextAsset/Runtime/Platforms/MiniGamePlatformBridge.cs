#if (UNITY_WECHAT_MINI_GAME || WEIXINMINIGAME || UNITY_DOUYIN_MINIGAME || DOUYINMINIGAME) && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.FileAccess;
using NextAsset.Utility;
using UnityEngine;
using UnityEngine.Networking;

namespace NextAsset.Platforms
{
    /// <summary>
    /// 小游戏桥接实现：把平台可写目录映射为文件读写，把远端请求映射为可查询进度、可取消的请求。
    /// 微信与抖音的平台文件接口与远端请求语义逐项相同，因此共用本实现；
    /// 两者只在平台条件编译与请求标识前缀上不同，由各自的薄子类提供。
    /// 本文件整体处于小游戏平台条件编译内，无平台定义时不参与编译，工程仍可编译。
    /// </summary>
    internal class MiniGamePlatformBridge : IPlatformBridge
    {
        private readonly string m_Root = PathUtility.Normalize(Application.persistentDataPath);
        private readonly Dictionary<string, UnityWebRequest> m_Requests = new Dictionary<string, UnityWebRequest>(StringComparer.Ordinal);
        private readonly string m_RequestPrefix;
        private int m_NextRequestId;

        protected MiniGamePlatformBridge(string requestPrefix)
        {
            m_RequestPrefix = requestPrefix ?? string.Empty;
        }

        public bool Exists(string path)
        {
            return TryResolve(path, out string resolved, out _) && File.Exists(resolved);
        }

        public bool TryReadAllBytes(string path, out byte[] data, out string error)
        {
            data = null;
            if (!TryResolve(path, out string resolved, out error))
            {
                return false;
            }

            try
            {
                data = File.ReadAllBytes(resolved);
                error = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        public bool TryWriteAllBytes(string path, byte[] data, out string error)
        {
            if (data == null)
            {
                error = "写入数据为空";
                return false;
            }

            if (!TryResolve(path, out string resolved, out error))
            {
                return false;
            }

            try
            {
                string directory = Path.GetDirectoryName(resolved);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllBytes(resolved, data);
                error = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        public bool TryDelete(string path, out string error)
        {
            if (!TryResolve(path, out string resolved, out error))
            {
                return false;
            }

            try
            {
                if (!File.Exists(resolved))
                {
                    error = "文件不存在: " + PathUtility.Normalize(path);
                    return false;
                }

                File.Delete(resolved);
                error = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        public bool TryListFiles(string path, out string[] files, out string error)
        {
            files = null;
            if (!TryResolve(path, out string resolved, out error))
            {
                return false;
            }

            try
            {
                files = Directory.Exists(resolved) ? Directory.GetFiles(resolved) : Array.Empty<string>();
                error = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        public bool TryGetSize(string path, out long size, out string error)
        {
            size = 0L;
            if (!TryResolve(path, out string resolved, out error))
            {
                return false;
            }

            try
            {
                if (!File.Exists(resolved))
                {
                    error = "文件不存在: " + PathUtility.Normalize(path);
                    return false;
                }

                size = new FileInfo(resolved).Length;
                error = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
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
                requestId = m_RequestPrefix + "-" + m_NextRequestId;
                m_Requests[requestId] = request;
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
            if (requestId == null || !m_Requests.TryGetValue(requestId, out UnityWebRequest request))
            {
                error = "未知请求：" + requestId;
                return false;
            }

            if (request.result == UnityWebRequest.Result.InProgress)
            {
                progress = request.downloadProgress;
                error = string.Empty;
                return true;
            }

            if (request.result == UnityWebRequest.Result.Success)
            {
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
            if (requestId == null || !m_Requests.TryGetValue(requestId, out UnityWebRequest request))
            {
                error = "未知请求：" + requestId;
                return false;
            }

            try
            {
                request.Abort();
                error = string.Empty;
            }
            catch (Exception exception)
            {
                error = exception.Message;
            }

            DisposeRequest(requestId, request);
            return string.IsNullOrEmpty(error);
        }

        private void DisposeRequest(string requestId, UnityWebRequest request)
        {
            m_Requests.Remove(requestId);
            request.Dispose();
        }

        /// <summary>把桥接路径解析到平台可写目录内，拒绝越出根目录的路径。</summary>
        private bool TryResolve(string path, out string resolved, out string error)
        {
            resolved = null;
            string normalized = PathUtility.Normalize(path);
            if (string.IsNullOrEmpty(normalized))
            {
                error = "路径不得为空";
                return false;
            }

            string candidate = PathUtility.Normalize(Path.Combine(m_Root, normalized));
            if (candidate != m_Root && !candidate.StartsWith(m_Root + "/", StringComparison.Ordinal))
            {
                error = "路径越出平台可写目录: " + normalized;
                return false;
            }

            resolved = candidate;
            error = string.Empty;
            return true;
        }
    }
}
#endif
