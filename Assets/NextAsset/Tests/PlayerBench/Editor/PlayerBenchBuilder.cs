using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace NextAsset.PlayerBench.Editor
{
    /// <summary>
    /// 构建播放器基准包：场景是生成物（只含一个挂着 <see cref="BenchRunner"/> 的空对象），所以不纳入版本控制。
    /// </summary>
    public static class PlayerBenchBuilder
    {
        private const string GeneratedDir = "Assets/NextAsset/Tests/PlayerBench/Generated";
        private const string ScenePath = GeneratedDir + "/PlayerBench.unity";
        private const string PlayerPath = "Builds/PlayerBench/PlayerBench.app";

        public static void Build()
        {
            Directory.CreateDirectory(GeneratedDir);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("PlayerBench").AddComponent<BenchRunner>();
            EditorSceneManager.SaveScene(scene, ScenePath);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = PlayerPath,
                target = BuildTarget.StandaloneOSX,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log("[player-bench] build " + report.summary.result + " size=" + report.summary.totalSize
                + " time=" + report.summary.totalTime);
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
