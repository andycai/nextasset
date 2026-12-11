using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace NextAsset.DiagnosticsPlayer.Editor
{
    /// <summary>
    /// 诊断与变体集合的真机冒烟驱动器：造变体集合 → 生成场景 → 构建播放器 → 跑起来读结果。
    /// 场景与播放器都是生成物，不进版本控制；失败以非零退出码收场，CI 与手工都能复跑。
    /// </summary>
    public static class DiagnosticSmokeBuilder
    {
        private const string PlayerRoot = "Builds/DiagnosticsSmoke";
        private const string PlayerPath = PlayerRoot + "/DiagnosticsSmoke.app";
        private const string GeneratedDir = "Assets/NextAsset/Tests/DiagnosticsPlayer/Generated";
        private const string ScenePath = GeneratedDir + "/DiagnosticsSmoke.unity";
        private const string ResourcesDir = "Assets/NextAsset/Tests/DiagnosticsPlayer/Resources";
        private const string VariantsAsset = ResourcesDir + "/SmokeVariants.shadervariants";
        private const string ShaderName = "Unlit/Color";

        [MenuItem("Tools/NextAsset/冒烟/诊断与变体集合（真机）")]
        public static void BuildAndRun()
        {
            bool ok = TryRun(out string detail);
            Debug.Log(detail);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>构建并运行播放器，结果以布尔返回；测试与 CI 共用这条路。</summary>
        public static bool TryRun(out string detail)
        {
            var steps = new System.Text.StringBuilder();
            var settings = UrpQualitySettingsSnapshot.Capture();
            bool ok;
            try
            {
                ok = Run(steps);
            }
            finally
            {
                settings.Restore();
            }

            detail = steps.ToString();
            return ok;
        }

        private static bool Run(System.Text.StringBuilder steps)
        {
            string outputPath = Path.GetFullPath(Path.Combine(PlayerRoot, "smoke-result.json"));
            string logPath = Path.GetFullPath(Path.Combine(PlayerRoot, "smoke-player.log"));
            Directory.CreateDirectory(PlayerRoot);

            if (!EnsureVariantsAsset())
            {
                steps.Append("[diagnostics-smoke] 变体集合生成失败");
                return false;
            }

            if (!BuildPlayer())
            {
                steps.Append("[diagnostics-smoke] 播放器构建失败");
                return false;
            }

            string executable = FindExecutable();
            if (executable == null)
            {
                steps.Append("[diagnostics-smoke] 找不到播放器可执行文件，目录: ")
                    .Append(Path.Combine(PlayerPath, "Contents/MacOS"));
                return false;
            }

            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }

            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                Arguments = "-batchmode -smokeOut " + Quote(outputPath) + " -logFile " + Quote(logPath),
            };

            using (Process process = Process.Start(startInfo))
            {
                if (process == null)
                {
                    steps.Append("[diagnostics-smoke] 播放器启动失败");
                    return false;
                }

                if (!process.WaitForExit(180000))
                {
                    process.Kill();
                    steps.Append("[diagnostics-smoke] 播放器 180 秒未结束，已强制终止");
                    return false;
                }

                if (!File.Exists(outputPath))
                {
                    steps.Append("[diagnostics-smoke] 播放器没写出结果文件，退出码 ")
                        .Append(process.ExitCode).Append("，日志 ").Append(logPath);
                    return false;
                }

                string json = File.ReadAllText(outputPath);
                steps.Append("[diagnostics-smoke] 播放器结果: ").Append(json);
                return json.Contains("\"ok\": true");
            }
        }

        private static string FindExecutable()
        {
            // 可执行文件名跟工程 ProductName 走，不能假设等于 app 名。
            string macosDir = Path.Combine(PlayerPath, "Contents/MacOS");
            if (!Directory.Exists(macosDir))
            {
                return null;
            }

            string[] executables = Directory.GetFiles(macosDir);
            return executables.Length == 1 ? executables[0] : null;
        }

        private static bool EnsureVariantsAsset()
        {
            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogError("[diagnostics-smoke] 找不到着色器 " + ShaderName);
                return false;
            }

            if (!AssetDatabase.IsValidFolder(ResourcesDir))
            {
                Directory.CreateDirectory(ResourcesDir);
                AssetDatabase.Refresh();
            }

            AssetDatabase.DeleteAsset(VariantsAsset);
            var collection = new ShaderVariantCollection();
            collection.Add(new ShaderVariantCollection.ShaderVariant(shader, PassType.Normal, System.Array.Empty<string>()));
            collection.name = "SmokeVariants";
            AssetDatabase.CreateAsset(collection, VariantsAsset);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(VariantsAsset) != null;
        }

        private static bool BuildPlayer()
        {
            if (!AssetDatabase.IsValidFolder(GeneratedDir))
            {
                Directory.CreateDirectory(GeneratedDir);
                AssetDatabase.Refresh();
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("SmokeRunner").AddComponent<DiagnosticSmokeRunner>();
            new GameObject("Camera").AddComponent<Camera>();
            EditorSceneManager.SaveScene(scene, ScenePath);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = PlayerPath,
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log("[diagnostics-smoke] 构建 " + report.summary.result + " 用时 " + report.summary.totalTime);
            return report.summary.result == BuildResult.Succeeded;
        }

        private static string Quote(string value)
        {
            return "\"" + value + "\"";
        }

        /// <summary>
        /// 批处理模式下真实构建会重写 URP 画质资产里的预过滤档位，与仓库既有值不一致；
        /// 冒烟前后快照并还原，避免“跑一次就脏工作树”。
        /// </summary>
        private sealed class UrpQualitySettingsSnapshot
        {
            private static readonly string[] Paths = Directory.GetFiles("Assets/Settings", "URP-*.asset");

            private readonly string[] contents;

            private UrpQualitySettingsSnapshot(string[] contents)
            {
                this.contents = contents;
            }

            public static UrpQualitySettingsSnapshot Capture()
            {
                var snapshot = new string[Paths.Length];
                for (int i = 0; i < Paths.Length; i++)
                {
                    snapshot[i] = File.ReadAllText(Paths[i]);
                }

                return new UrpQualitySettingsSnapshot(snapshot);
            }

            public void Restore()
            {
                bool changed = false;
                for (int i = 0; i < Paths.Length; i++)
                {
                    if (File.ReadAllText(Paths[i]) == contents[i])
                    {
                        continue;
                    }

                    File.WriteAllText(Paths[i], contents[i]);
                    changed = true;
                }

                if (changed)
                {
                    AssetDatabase.Refresh();
                }
            }
        }
    }
}
