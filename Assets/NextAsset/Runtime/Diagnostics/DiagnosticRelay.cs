using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Networking.PlayerConnection;

namespace NextAsset.Diagnostics
{
    /// <summary>
    /// 采样通道：真机与编辑器之间只传字节。抽成接口是为了让往返协议能在 EditMode 里用
    /// 严格替身验证，而不是靠真开一个 Player。
    /// </summary>
    public interface IDiagnosticTransport
    {
        void Register(Guid messageId, Action<byte[]> handler);

        void Unregister(Guid messageId);

        void Send(Guid messageId, byte[] payload);
    }

    /// <summary>默认通道：Unity 的 PlayerConnection（编辑器侧对应 EditorConnection）。</summary>
    public sealed class PlayerConnectionDiagnosticTransport : IDiagnosticTransport
    {
        // PlayerConnection 按委托实例注销：注销时现造的 lambda 一旦与注册时的不是同一个，注销就是空操作。
        private readonly Dictionary<Guid, UnityAction<MessageEventArgs>> m_Registered =
            new Dictionary<Guid, UnityAction<MessageEventArgs>>();

        public void Register(Guid messageId, Action<byte[]> handler)
        {
            UnityAction<MessageEventArgs> forward = args => handler(args.data);
            m_Registered[messageId] = forward;
            PlayerConnection.instance.Register(messageId, forward);
        }

        public void Unregister(Guid messageId)
        {
            if (!m_Registered.TryGetValue(messageId, out UnityAction<MessageEventArgs> forward))
            {
                return;
            }

            m_Registered.Remove(messageId);
            PlayerConnection.instance.Unregister(messageId, forward);
        }

        public void Send(Guid messageId, byte[] payload)
        {
            PlayerConnection.instance.Send(messageId, payload);
        }
    }

    /// <summary>
    /// 远端诊断回执点：编辑器发「采样」请求，真机采集 <see cref="DiagnosticReport"/> 并原路返回。
    /// <para>
    /// 只在运行期（Play 模式或真机）自动安装；编辑模式没有 PlayerConnection 可连，装了只会噪音。
    /// 安装失败（平台 SDK 没有这条通道）记一次警告后不再重试——诊断不是主流程，不能拖垮游戏。
    /// </para>
    /// </summary>
    public static class DiagnosticRelay
    {
        /// <summary>编辑器 → 真机的采样请求。</summary>
        public static readonly Guid SampleRequestId = new Guid("24c1c9d7-3f5e-4c4f-9e0d-2f0c9a67b3a1");

        /// <summary>真机 → 编辑器的采样结果。</summary>
        public static readonly Guid SampleResponseId = new Guid("8f0a3e51-6c2b-4d1e-b7a5-0d4e2b9c6f31");

        [Serializable]
        private sealed class SampleRequest
        {
            public int ProtocolVersion = DiagnosticReport.CurrentProtocolVersion;
            public bool FailuresOnly;
        }

        private static IDiagnosticTransport s_Transport;
        private static Func<bool, DiagnosticReport> s_Capture = DiagnosticReport.Capture;
        private static bool s_Installed;
        private static bool s_InstallFailed;

        public static bool IsInstalled => s_Installed;

        /// <summary>已经在本进程应答过的采样次数；编辑器窗口用它判断「真机在线」。</summary>
        public static int ServedRequestCount { get; private set; }

        /// <summary>已安装且没有安装失败过，才算通道可用。</summary>
        public static bool CanServe => s_Installed;

        /// <summary>安装默认通道；已安装时什么也不做。</summary>
        public static void Install()
        {
            if (s_Installed)
            {
                return;
            }

            Install(new PlayerConnectionDiagnosticTransport(), DiagnosticReport.Capture);
        }

        /// <summary>用给定通道与采集函数安装（测试与自定义宿主用）。</summary>
        public static void Install(IDiagnosticTransport transport, Func<bool, DiagnosticReport> capture)
        {
            if (transport == null)
            {
                throw new ArgumentNullException(nameof(transport));
            }

            if (s_Installed)
            {
                return;
            }

            s_Transport = transport;
            s_Capture = capture ?? DiagnosticReport.Capture;
            s_Transport.Register(SampleRequestId, OnSampleRequest);
            s_Installed = true;
        }

        /// <summary>卸下通道；下次 Install 会重新注册。测试与「进入编辑模式」时使用。</summary>
        public static void Uninstall()
        {
            if (s_Installed && s_Transport != null)
            {
                s_Transport.Unregister(SampleRequestId);
            }

            s_Transport = null;
            s_Capture = DiagnosticReport.Capture;
            s_Installed = false;
            s_InstallFailed = false;
            ServedRequestCount = 0;
        }

        /// <summary>运行期懒安装：每帧调用的成本是两次布尔判断。</summary>
        public static void EnsureInstalled()
        {
            if (s_Installed || s_InstallFailed || !Application.isPlaying)
            {
                return;
            }

            try
            {
                Install();
            }
            catch (Exception exception)
            {
                s_InstallFailed = true;
                Debug.LogWarning("[NextAsset] 诊断采样通道不可用：" + exception.Message);
            }
        }

        private static void OnSampleRequest(byte[] payload)
        {
            DiagnosticReport report = s_Capture(SampleRequestFrom(payload).FailuresOnly);
            byte[] response = Encoding.UTF8.GetBytes(DiagnosticReport.ToJson(report));
            s_Transport.Send(SampleResponseId, response);
            ServedRequestCount++;
        }

        /// <summary>请求体容错：空内容按「全部包体」采样，坏内容也只退回默认值，不抛给传输层。</summary>
        private static SampleRequest SampleRequestFrom(byte[] payload)
        {
            var request = new SampleRequest();
            if (payload == null || payload.Length == 0)
            {
                return request;
            }

            try
            {
                string json = Encoding.UTF8.GetString(payload);
                if (!string.IsNullOrEmpty(json))
                {
                    request = JsonUtility.FromJson<SampleRequest>(json) ?? request;
                }
            }
            catch (Exception)
            {
                request = new SampleRequest();
            }

            if (request.ProtocolVersion != DiagnosticReport.CurrentProtocolVersion)
            {
                request = new SampleRequest();
            }

            return request;
        }
    }
}
