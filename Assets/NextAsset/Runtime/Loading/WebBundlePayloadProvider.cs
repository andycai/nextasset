using System;
using System.Collections.Generic;
using UnityEngine.Networking;

namespace NextAsset.Loading
{
    /// <summary>
    /// WebGL 与小游戏平台的包体供给：`StreamingAssets` 在浏览器里是 URL，只能异步取。
    /// <para>
    /// 读取顺序仍然是「可写来源优先、内置兜底」：下载并校验过的包体先写进平台可写目录
    /// （小游戏用平台文件接口；WebGL 用内存缓存），这里先试可写、再走内置 URL。
    /// 取到的字节会被引擎用 `AssetBundle.LoadFromMemoryAsync` 直接装进内存——
    /// 这两类平台本来就没有可用的本地包体文件，落盘下载路径对它们不适用。
    /// </para>
    /// </summary>
    public sealed class WebBundlePayloadProvider : IBundlePayloadProvider
    {
        private readonly string m_BuiltinBaseUrl;
        private readonly Func<string, bool> m_TryReadWritable;
        private readonly Func<string, byte[]> m_ReadWritable;
        private readonly Dictionary<string, Fetch> m_Active = new Dictionary<string, Fetch>(StringComparer.Ordinal);

        /// <param name="builtinBaseUrl">内置包体目录的 URL（通常是 `Application.streamingAssetsPath`）。</param>
        /// <param name="tryReadWritable">可写来源是否已有该文件（下载过的包体优先用它）。</param>
        /// <param name="readWritable">从可写来源读取字节。</param>
        public WebBundlePayloadProvider(
            string builtinBaseUrl,
            Func<string, bool> tryReadWritable = null,
            Func<string, byte[]> readWritable = null)
        {
            m_BuiltinBaseUrl = (builtinBaseUrl ?? string.Empty).TrimEnd('/');
            m_TryReadWritable = tryReadWritable;
            m_ReadWritable = readWritable;
        }

        public object BeginFetch(string fileName)
        {
            var fetch = new Fetch { FileName = fileName };

            // 先试可写来源：已经下载好的包体不该再从网络取一遍。
            if (m_TryReadWritable != null && m_ReadWritable != null && m_TryReadWritable(fileName))
            {
                fetch.Cached = m_ReadWritable(fileName);
                fetch.Status = fetch.Cached != null
                    ? EPayloadFetchStatus.Succeeded
                    : EPayloadFetchStatus.Failed;
                if (fetch.Cached == null)
                {
                    fetch.Error = "可写来源读取失败: " + fileName;
                }

                return fetch;
            }

            string url = m_BuiltinBaseUrl + "/" + fileName;
            var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET)
            {
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 30,
            };

            // 平台包体不做区间请求：整包一次性取回，引擎随后接管内存。
            fetch.Request = request;
            request.SendWebRequest();
            m_Active[fileName] = fetch;
            return fetch;
        }

        public EPayloadFetchStatus TryTake(object handle, out byte[] payload, out string error)
        {
            payload = null;
            error = string.Empty;
            if (!(handle is Fetch fetch))
            {
                error = "无效的读取句柄";
                return EPayloadFetchStatus.Failed;
            }

            if (fetch.Status != EPayloadFetchStatus.Pending)
            {
                payload = fetch.Cached;
                error = fetch.Error;
                return fetch.Status;
            }

            UnityWebRequest request = fetch.Request;
            if (request == null || request.result == UnityWebRequest.Result.InProgress)
            {
                return EPayloadFetchStatus.Pending;
            }

            if (request.result != UnityWebRequest.Result.Success)
            {
                fetch.Status = EPayloadFetchStatus.Failed;
                fetch.Error = "内置包体请求失败（HTTP " + request.responseCode + "）："
                    + (request.error ?? string.Empty);
                error = fetch.Error;
                Dispose(fetch);
                return EPayloadFetchStatus.Failed;
            }

            fetch.Cached = request.downloadHandler != null
                ? request.downloadHandler.data ?? Array.Empty<byte>()
                : Array.Empty<byte>();
            fetch.Status = EPayloadFetchStatus.Succeeded;
            payload = fetch.Cached;
            Dispose(fetch);
            return EPayloadFetchStatus.Succeeded;
        }

        public void Abandon(object handle)
        {
            if (handle is Fetch fetch)
            {
                Dispose(fetch);
            }
        }

        private void Dispose(Fetch fetch)
        {
            m_Active.Remove(fetch.FileName);
            if (fetch.Request != null)
            {
                fetch.Request.Abort();
                fetch.Request.Dispose();
                fetch.Request = null;
            }
        }

        private sealed class Fetch
        {
            public string FileName;
            public UnityWebRequest Request;
            public byte[] Cached;
            public EPayloadFetchStatus Status = EPayloadFetchStatus.Pending;
            public string Error = string.Empty;
        }
    }
}
