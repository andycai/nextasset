using System;
using System.IO;
using System.Text;
using NextAsset.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace NextAsset.DiagnosticsPlayer
{
    /// <summary>
    /// 在**构建出来的播放器**里验证两件编辑器测不出来的事：诊断快照在真机上的采集与 JSON 往返，
    /// 以及变体集合随包发布后着色器是否仍能被解析、被支持。
    /// 结果写 <c>-smokeOut</c> 指定的文件，失败以非零码退出，构建脚本据此断言。
    /// </summary>
    public sealed class DiagnosticSmokeRunner : MonoBehaviour
    {
        private const string VariantsResource = "SmokeVariants";

        private void Start()
        {
            var lines = new StringBuilder();
            bool ok = true;

            ok &= CheckDiagnostics(lines);
            ok &= CheckVariants(lines);
            ok &= CheckRelay(lines);

            string outPath = Argument("-smokeOut");
            string json = "{\"ok\": " + (ok ? "true" : "false") + ", \"checks\": [" + lines + "]}";
            if (!string.IsNullOrEmpty(outPath))
            {
                File.WriteAllText(outPath, json);
            }

            Debug.Log("[diagnostics-smoke] " + json);
            Application.Quit(ok ? 0 : 1);
        }

        private static bool CheckDiagnostics(StringBuilder lines)
        {
            return Check("诊断快照可在播放器里采集并往返 JSON", () =>
            {
                DiagnosticReport report = DiagnosticReport.Capture();
                string json = DiagnosticReport.ToJson(report);
                if (!DiagnosticReport.TryParse(json, out DiagnosticReport parsed, out string error))
                {
                    throw new InvalidOperationException("JSON 解析失败: " + error);
                }

                if (parsed.ProtocolVersion != DiagnosticReport.CurrentProtocolVersion)
                {
                    throw new InvalidOperationException("协议版本不一致: " + parsed.ProtocolVersion);
                }

                if (string.IsNullOrEmpty(parsed.Platform))
                {
                    throw new InvalidOperationException("平台名为空");
                }

                return "platform=" + parsed.Platform + " editor=" + parsed.IsEditor + " bytes=" + json.Length;
            }, lines);
        }

        private static bool CheckVariants(StringBuilder lines)
        {
            return Check("变体集合随包发布且着色器可解析", () =>
            {
                var collection = Resources.Load<ShaderVariantCollection>(VariantsResource);
                if (collection == null)
                {
                    throw new InvalidOperationException("Resources/" + VariantsResource + " 未打进播放器");
                }

                if (collection.variantCount == 0)
                {
                    throw new InvalidOperationException("变体集合为空");
                }

                Shader shader = Shader.Find("Unlit/Color");
                if (shader == null)
                {
                    throw new InvalidOperationException("Unlit/Color 未进入播放器");
                }

                if (!shader.isSupported)
                {
                    throw new InvalidOperationException("Unlit/Color 在当前图形 API 上不受支持");
                }

                var material = new Material(shader);
                if (material.shader == null || material.shader.name != shader.name)
                {
                    throw new InvalidOperationException("材质拿不到着色器");
                }

                string api = SystemInfo.graphicsDeviceType.ToString();
                return "variants=" + collection.variantCount + " api=" + api;
            }, lines);
        }

        private static bool CheckRelay(StringBuilder lines)
        {
            return Check("诊断回执点在播放器里可安装", () =>
            {
                DiagnosticRelay.Install();
                if (!DiagnosticRelay.CanServe)
                {
                    throw new InvalidOperationException("PlayerConnection 通道不可用");
                }

                return "served=" + DiagnosticRelay.ServedRequestCount;
            }, lines);
        }

        private static bool Check(string name, Func<string> body, StringBuilder lines)
        {
            if (lines.Length > 0)
            {
                lines.Append(", ");
            }

            try
            {
                string detail = body();
                lines.Append("{\"name\": \"").Append(name).Append("\", \"ok\": true, \"detail\": \"")
                    .Append(detail.Replace("\"", "'")).Append("\"}");
                return true;
            }
            catch (Exception exception)
            {
                lines.Append("{\"name\": \"").Append(name).Append("\", \"ok\": false, \"detail\": \"")
                    .Append(exception.Message.Replace("\"", "'")).Append("\"}");
                Debug.LogError("[diagnostics-smoke] " + name + " 失败: " + exception);
                return false;
            }
        }

        private static string Argument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == name)
                {
                    return args[i + 1];
                }
            }

            return null;
        }
    }
}
