using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NextAsset.Loading;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SpaceShooter.Editor
{
    /// <summary>
    /// Headless verification for the ported sample: builds the editor-simulation package through the
    /// NextAsset collector and loads every address the game scripts request.
    /// </summary>
    public static class SpaceShooterSmoke
    {
        private sealed class Request
        {
            public string Address;

            public Type AssetType;
        }

        public static void Run()
        {
            var report = new StringBuilder();
            var failures = new List<string>();
            try
            {
                NextAssetSystem.DestroyAll();
                if (!GamePackageBuilder.TryCreateEditorSimulationPackage("DefaultPackage", out ResourcePackage package, out string error))
                {
                    Fail(report, failures, "创建包失败: " + error);
                }
                else
                {
                    report.AppendLine("manifest assets=" + package.Manifest.Assets.Length
                        + " bundles=" + package.Manifest.Bundles.Length);

                    VerifyManifest(report, failures, package);
                    LoadAll(report, failures, package);
                    NextAssetSystem.DestroyAll();
                }
            }
            catch (Exception exception)
            {
                Fail(report, failures, "异常: " + exception);
            }

            report.AppendLine();
            report.AppendLine("failures=" + failures.Count);
            for (int i = 0; i < failures.Count; i++)
            {
                report.AppendLine("  FAIL " + failures[i]);
            }

            WriteReport(report);
            Debug.Log("[SpaceShooterSmoke] failures=" + failures.Count);
            EditorApplication.Exit(failures.Count == 0 ? 0 : 1);
        }

        private static void VerifyManifest(StringBuilder report, List<string> failures, ResourcePackage package)
        {
            string[] sceneAddresses = { "scene_home", "scene_battle" };
            for (int i = 0; i < sceneAddresses.Length; i++)
            {
                if (!package.Manifest.TryGetAsset(sceneAddresses[i], out NextAsset.Manifest.AssetEntry entry))
                {
                    Fail(report, failures, "场景寻址键缺失: " + sceneAddresses[i]);
                    continue;
                }

                // The native scene interface needs the project path, not a bundle file name.
                if (string.IsNullOrEmpty(entry.AssetName) || !entry.AssetName.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                {
                    Fail(report, failures, "场景路径不正确: " + sceneAddresses[i] + " -> " + entry.AssetName);
                }
                else
                {
                    report.AppendLine("scene " + sceneAddresses[i] + " -> " + entry.AssetName);
                }
            }
        }

        private static void LoadAll(StringBuilder report, List<string> failures, ResourcePackage package)
        {
            var requests = new List<Request>
            {
                new Request { Address = "UIHome", AssetType = typeof(GameObject) },
                new Request { Address = "UIBattle", AssetType = typeof(GameObject) },
                new Request { Address = "UILoading", AssetType = typeof(GameObject) },
                new Request { Address = "player_ship", AssetType = typeof(GameObject) },
                new Request { Address = "enemy_ship", AssetType = typeof(GameObject) },
                new Request { Address = "asteroid01", AssetType = typeof(GameObject) },
                new Request { Address = "asteroid02", AssetType = typeof(GameObject) },
                new Request { Address = "asteroid03", AssetType = typeof(GameObject) },
                new Request { Address = "player_bullet", AssetType = typeof(GameObject) },
                new Request { Address = "enemy_bullet", AssetType = typeof(GameObject) },
                new Request { Address = "explosion_player", AssetType = typeof(GameObject) },
                new Request { Address = "explosion_enemy", AssetType = typeof(GameObject) },
                new Request { Address = "explosion_asteroid", AssetType = typeof(GameObject) },
                new Request { Address = "music_background", AssetType = typeof(AudioClip) },
                new Request { Address = "sound_weapon_player", AssetType = typeof(AudioClip) },
            };

            for (int i = 0; i < requests.Count; i++)
            {
                Request request = requests[i];
                AssetHandle handle = package.LoadAssetAsync(request.Address, request.AssetType, 100);
                for (int frame = 0; frame < 60 && !handle.IsDone; frame++)
                {
                    package.Tick();
                }

                if (!handle.IsSucceeded || handle.Asset == null)
                {
                    Fail(report, failures, "加载失败: " + request.Address + " (" + handle.Error + ")");
                    handle.Release();
                    continue;
                }

                report.AppendLine("ok " + request.Address + " type=" + handle.Asset.GetType().Name);
                handle.Release();
                package.Tick();
            }
        }

        /// <summary>Loads both game scenes through the package and checks the ported scene script is present.</summary>
        private static void LoadScenes(StringBuilder report, List<string> failures, ResourcePackage package)
        {
            CheckScene(report, failures, package, "scene_home", "SceneHome");
            CheckScene(report, failures, package, "scene_battle", "SceneBattle");
        }

        private static void CheckScene(
            StringBuilder report, List<string> failures, ResourcePackage package, string address, string scriptName)
        {
            SceneHandle handle = package.LoadSceneAsync(address, LoadSceneMode.Single, true, 100);
            for (int frame = 0; frame < 600 && !handle.IsDone; frame++)
            {
                package.Tick();
            }

            if (!handle.IsSucceeded || !handle.TryGetScene(out Scene scene))
            {
                Fail(report, failures, "场景加载失败: " + address + " (" + handle.Error + ")");
                handle.Release();
                return;
            }

            GameObject[] roots = scene.GetRootGameObjects();
            if (roots.Length == 0)
            {
                Fail(report, failures, "场景没有根对象: " + address);
            }

            bool found = false;
            for (int i = 0; i < roots.Length && !found; i++)
            {
                Component[] components = roots[i].GetComponentsInChildren<Component>(true);
                for (int c = 0; c < components.Length; c++)
                {
                    if (components[c] != null && string.Equals(components[c].GetType().Name, scriptName, StringComparison.Ordinal))
                    {
                        found = true;
                        break;
                    }
                }
            }

            if (!found)
            {
                Fail(report, failures, "场景缺少脚本 " + scriptName + ": " + address);
            }
            else
            {
                report.AppendLine("scene ok " + address + " roots=" + roots.Length + " script=" + scriptName);
            }

            handle.Unload();
            package.Tick();
        }

        private static void Fail(StringBuilder report, List<string> failures, string message)
        {
            failures.Add(message);
            report.AppendLine("FAIL " + message);
        }

        private static void WriteReport(StringBuilder report)
        {
            string reportPath = Path.Combine(
                Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs", "space-shooter-smoke-report.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath) ?? ".");
            File.WriteAllText(reportPath, report.ToString());
        }
    }
}
