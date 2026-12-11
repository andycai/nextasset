using System;
using System.IO;
using System.Text;
using NextAsset.Diagnostics;
using UnityEditor;
using UnityEditor.Networking.PlayerConnection;
using UnityEngine.Networking.PlayerConnection;
using UnityEngine;

namespace NextAsset.Editor
{
    /// <summary>
    /// 调试窗口的远端采样面板：向已连接的 Player 发一次采样请求，收到 <see cref="DiagnosticReport"/> 后
    /// 按字段展示并可导出 JSON。没有 Player 连接时按钮禁用并说明原因，而不是发出去等超时。
    /// </summary>
    internal sealed class DebuggerRemotePanel
    {
        private bool m_Registered;
        private int m_Samples;
        private string m_LastJson = string.Empty;
        private DiagnosticReport m_Report;
        private string m_Error = string.Empty;

        public bool HasSample => m_Report != null;

        public void Draw()
        {
            EnsureRegistered();
            int connectedPlayers = CountConnectedPlayers();

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label("真机采样", EditorStyles.boldLabel, GUILayout.Width(64));
            GUILayout.Label(
                connectedPlayers > 0 ? "已连接 " + connectedPlayers + " 台" : "未连接 Player",
                EditorStyles.miniLabel,
                GUILayout.Width(120));

            using (new EditorGUI.DisabledScope(connectedPlayers == 0))
            {
                if (GUILayout.Button("采样", EditorStyles.toolbarButton, GUILayout.Width(56)))
                {
                    RequestSample();
                }
            }

            using (new EditorGUI.DisabledScope(m_Report == null))
            {
                if (GUILayout.Button("导出 JSON", EditorStyles.toolbarButton, GUILayout.Width(72)))
                {
                    Export();
                }
            }

            GUILayout.FlexibleSpace();
            if (!string.IsNullOrEmpty(m_Error))
            {
                GUILayout.Label(m_Error, EditorStyles.miniLabel);
            }
            else if (m_Report != null)
            {
                GUILayout.Label(
                    "样本 " + m_Samples + "：" + m_Report.Packages.Count + " 包 / "
                    + m_Report.BundleCount + " 包体 / " + m_Report.FailedBundleCount + " 失败",
                    EditorStyles.miniLabel);
            }

            EditorGUILayout.EndHorizontal();
        }

        /// <summary>响应回调注册一次即可；重复注册会在窗口重开时重入。</summary>
        private void EnsureRegistered()
        {
            if (m_Registered)
            {
                return;
            }

            EditorConnection.instance.Register(DiagnosticRelay.SampleResponseId, OnSampleResponse);
            m_Registered = true;
        }

        /// <summary>连接数直接问通道，不用自己维护计数——断线回调没有对称的注册机会。</summary>
        private static int CountConnectedPlayers()
        {
            int count = 0;
            foreach (ConnectedPlayer _ in EditorConnection.instance.ConnectedPlayers)
            {
                count++;
            }

            return count;
        }

        private void OnSampleResponse(MessageEventArgs args)
        {
            string json = Encoding.UTF8.GetString(args.data);
            if (!DiagnosticReport.TryParse(json, out DiagnosticReport report, out string error))
            {
                m_Error = error;
                m_Report = null;
                return;
            }

            m_Report = report;
            m_LastJson = json;
            m_Error = string.Empty;
            m_Samples++;
        }

        private void RequestSample()
        {
            var request = new SampleRequest { ProtocolVersion = DiagnosticReport.CurrentProtocolVersion };
            EditorConnection.instance.Send(
                DiagnosticRelay.SampleRequestId, Encoding.UTF8.GetBytes(JsonUtility.ToJson(request)));
        }

        /// <summary>请求体与真机回执点的私有格式保持一致；协议版本写进去，版本不合的请求真机按默认值处理。</summary>
        [Serializable]
        private sealed class SampleRequest
        {
            public int ProtocolVersion;
            public bool FailuresOnly;
        }

        private void Export()
        {
            string path = EditorUtility.SaveFilePanel(
                "导出诊断快照", string.Empty, "nextasset-diagnostic.json", "json");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            File.WriteAllText(path, m_LastJson);
            EditorUtility.RevealInFinder(path);
        }
    }
}
