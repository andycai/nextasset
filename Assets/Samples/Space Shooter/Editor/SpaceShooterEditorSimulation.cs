using System;
using System.Collections.Generic;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Loading;
using NextAsset.Manifest;
using UnityEditor;

namespace SpaceShooter.Editor
{
    /// <summary>
    /// Editor-only editor-simulation bootstrap: runs the NextAsset collector over the sample folders,
    /// builds the simulation manifest and registers the builder with the runtime host.
    /// 清单构造统一走构建侧的 ManifestWriter，样例不再自留一份等价实现。
    /// </summary>
    public static class SpaceShooterEditorSimulation
    {
        private const string ConfigAssetName = "SpaceShooterCollectorConfig";

        [InitializeOnLoadMethod]
        private static void Register()
        {
            GamePackageBuilder.EditorSimulationFactory = Build;
        }

        private static GamePackageBuilder.EditorSimulationBuildResult Build(string packageName)
        {
            var result = new GamePackageBuilder.EditorSimulationBuildResult();
            CollectorConfig config = FindCollectorConfig();
            if (config == null)
            {
                result.Error = "未找到 " + ConfigAssetName + " 资产";
                return result;
            }

            var context = new CollectorContext
            {
                Source = new AssetDatabaseCollectorSource(System.IO.Directory.GetCurrentDirectory()),
            };
            CollectResult collect = CollectorRunner.Run(config, context, packageName);
            if (!collect.Success)
            {
                result.Error = "收集失败: " + collect.ErrorMessage;
                return result;
            }

            PackageManifest manifest = ManifestWriter.BuildEditorSimulationManifest(
                collect, packageName, GamePackageBuilder.PackageVersion);
            var engine = new EditorAssetEngine();
            engine.SetAddressPathMap(BuildAddressPathMap(collect));
            result.Package = NextAssetSystem.CreatePackage(
                packageName, EPackageMode.EditorSimulation, manifest, null, null, engine, LoadingSettings.Default);
            return result;
        }

        private static CollectorConfig FindCollectorConfig()
        {
            string[] guids = AssetDatabase.FindAssets("t:CollectorConfig");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var config = AssetDatabase.LoadAssetAtPath<CollectorConfig>(path);
                if (config != null && string.Equals(config.name, ConfigAssetName, StringComparison.Ordinal))
                {
                    return config;
                }
            }

            return null;
        }

        private static Dictionary<string, string> BuildAddressPathMap(CollectResult collect)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in collect.AddressByPath)
            {
                map[pair.Value] = pair.Key;
            }

            return map;
        }
    }
}
