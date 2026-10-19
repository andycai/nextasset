using System;
using System.Collections.Generic;
using NextAsset.Editor.Collector;
using NextAsset.Loading;
using NextAsset.Manifest;
using UnityEditor;

namespace SpaceShooter.Editor
{
    /// <summary>
    /// Editor-only editor-simulation bootstrap: runs the NextAsset collector over the sample folders,
    /// builds the simulation manifest and registers the builder with the runtime host.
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
            CollectResult collect = CollectorRunner.Run(config, context);
            if (!collect.Success)
            {
                result.Error = "收集失败: " + collect.ErrorMessage;
                return result;
            }

            PackageManifest manifest = BuildManifest(collect, packageName);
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

        /// <summary>
        /// Builds the editor simulation manifest: bundle layout and dependencies match a real build,
        /// but scene entries keep the project path because the native scene loading interface needs a path,
        /// not a bundle file name.
        /// </summary>
        private static PackageManifest BuildManifest(CollectResult collect, string packageName)
        {
            var bundleIndexByPath = new Dictionary<string, int>(StringComparer.Ordinal);
            var bundles = new List<BundleEntry>();
            for (int i = 0; i < collect.Bundles.Count; i++)
            {
                CollectedBundle bundle = collect.Bundles[i];
                var addresses = new List<string>();
                for (int a = 0; a < bundle.AssetPaths.Count; a++)
                {
                    string path = bundle.AssetPaths[a];
                    bundleIndexByPath[path] = bundles.Count;
                    if (collect.AddressByPath.TryGetValue(path, out string address) && !addresses.Contains(address))
                    {
                        addresses.Add(address);
                    }
                }

                addresses.Sort(StringComparer.Ordinal);
                bundles.Add(new BundleEntry(bundle.BundleName, string.Empty, 0L, addresses.ToArray(), bundle.Tags));
            }

            var assets = new List<AssetEntry>();
            for (int i = 0; i < collect.Assets.Count; i++)
            {
                string path = collect.Assets[i];
                if (!collect.AddressByPath.TryGetValue(path, out string address)
                    || !bundleIndexByPath.TryGetValue(path, out int bundleIndex))
                {
                    continue;
                }

                assets.Add(new AssetEntry(
                    address,
                    bundleIndex,
                    IsScene(path) ? path : GetFileName(path),
                    DependencyBundleIndices(collect, path, bundleIndexByPath)));
            }

            var manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion, packageName, GamePackageBuilder.PackageVersion,
                assets.ToArray(), bundles.ToArray());
            manifest.BuildIndices();
            return manifest;
        }

        private static int[] DependencyBundleIndices(
            CollectResult collect,
            string assetPath,
            Dictionary<string, int> bundleIndexByPath)
        {
            if (!collect.DependenciesByPath.TryGetValue(assetPath, out string[] dependencies) || dependencies == null)
            {
                return Array.Empty<int>();
            }

            var indices = new List<int>();
            for (int i = 0; i < dependencies.Length; i++)
            {
                if (bundleIndexByPath.TryGetValue(dependencies[i], out int index) && !indices.Contains(index))
                {
                    indices.Add(index);
                }
            }

            indices.Sort();
            return indices.ToArray();
        }

        private static bool IsScene(string path)
        {
            return path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetFileName(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash >= 0 ? path.Substring(slash + 1) : path;
        }
    }
}
