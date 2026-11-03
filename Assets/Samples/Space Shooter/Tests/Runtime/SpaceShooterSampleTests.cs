using System.Collections;
using System.Collections.Generic;
using NextAsset.Loading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SpaceShooter.Tests
{
    /// <summary>
    /// PlayMode verification for the ported sample: the editor-simulation package loads the prefabs the
    /// game scripts request, instantiates them, and loads both game scenes with the ported scene scripts.
    /// </summary>
    public sealed class SpaceShooterSampleTests
    {
        private const string PackageName = "DefaultPackage";

        private static IEnumerator PumpUntil(ResourcePackage package, AssetHandle handle)
        {
            float deadline = Time.realtimeSinceStartup + 120f;
            while (!handle.IsDone && Time.realtimeSinceStartup < deadline)
            {
                package.Tick();
                yield return null;
            }

            Assert.IsTrue(handle.IsDone, "加载在限定时间内未完成: " + handle.Address + " " + handle.Error);
        }

        private static IEnumerator CreatePackage()
        {
            ResourcePackage existing = NextAssetSystem.GetPackage(PackageName);
            if (existing != null)
            {
                NextAssetSystem.DestroyPackage(PackageName);
            }

            Assert.IsTrue(
                GamePackageBuilder.TryCreateEditorSimulationPackage(PackageName, out ResourcePackage package, out string error),
                "创建编辑器模拟包失败: " + error);
            yield return null;
            Assert.IsNotNull(package);
        }

        // AC-1：游戏脚本请求的全部寻址键都能加载成功。
        [UnityTest]
        public IEnumerator SampleAssetAddresses_LoadSuccessfully()
        {
            yield return CreatePackage();
            ResourcePackage package = NextAssetSystem.GetPackage(PackageName);
            var requests = new List<(string Address, System.Type Type)>
            {
                ("UIHome", typeof(GameObject)),
                ("UIBattle", typeof(GameObject)),
                ("UILoading", typeof(GameObject)),
                ("player_ship", typeof(GameObject)),
                ("enemy_ship", typeof(GameObject)),
                ("asteroid01", typeof(GameObject)),
                ("asteroid02", typeof(GameObject)),
                ("asteroid03", typeof(GameObject)),
                ("player_bullet", typeof(GameObject)),
                ("enemy_bullet", typeof(GameObject)),
                ("explosion_player", typeof(GameObject)),
                ("explosion_enemy", typeof(GameObject)),
                ("explosion_asteroid", typeof(GameObject)),
                ("music_background", typeof(AudioClip)),
                ("sound_weapon_player", typeof(AudioClip)),
            };

            for (int i = 0; i < requests.Count; i++)
            {
                AssetHandle handle = package.LoadAssetAsync(requests[i].Address, requests[i].Type, 100);
                yield return PumpUntil(package, handle);
                Assert.IsTrue(handle.IsSucceeded, requests[i].Address + ": " + handle.Error);
                Assert.IsNotNull(handle.Asset, requests[i].Address);
                handle.Release();
                package.Tick();
            }
        }

        // AC-2：UI 面板预制体可以实例化，且实例上的窗口脚本完整。
        [UnityTest]
        public IEnumerator UiPrefabs_Instantiate()
        {
            yield return CreatePackage();
            ResourcePackage package = NextAssetSystem.GetPackage(PackageName);
            AssetHandle handle = package.LoadAssetAsync("UIHome", typeof(GameObject), 100);
            yield return PumpUntil(package, handle);

            Object instance = handle.Instantiate(null, false);
            Assert.IsNotNull(instance, "UIHome 实例化为空");
            var go = instance as GameObject;
            Assert.IsNotNull(go);
            Assert.IsNotNull(go.GetComponent<UIHomeWindow>(), "UIHome 缺少 UIHomeWindow");
            Object.Destroy(go);

            handle.Release();
            yield return null;
        }

        // AC-3 / AC-4：两个场景都能按寻址键加载，且场景内的移植脚本存在；卸载后句柄失效。
        [UnityTest]
        public IEnumerator GameScenes_LoadAndContainPortedScripts()
        {
            yield return CreatePackage();
            ResourcePackage package = NextAssetSystem.GetPackage(PackageName);

            // Scene scripts run as soon as the scene activates; the patch workflow normally performs this wiring.
            GameManager.Instance.SetGamePackage(package);

            yield return CheckScene(package, "scene_home", "SceneHome");
            yield return CheckScene(package, "scene_battle", "SceneBattle");
        }

        // AC-5：完整流程 —— Boot 拉起补丁状态机，编辑器模拟下走到主场景并拉起主界面。
        [UnityTest]
        public IEnumerator FullFlow_BootDrivesPatchToHomeScene()
        {
            NextAssetSystem.DestroyAll();

            var bootObject = new GameObject("BootTest");
            bootObject.AddComponent<Boot>();

            float deadline = Time.realtimeSinceStartup + 120f;
            bool arrived = false;
            while (Time.realtimeSinceStartup < deadline && !arrived)
            {
                if (GameManager.Instance.HasGamePackage)
                {
                    Scene active = SceneManager.GetActiveScene();
                    if (active.name == "scene_home")
                    {
                        GameObject[] roots = active.GetRootGameObjects();
                        for (int i = 0; i < roots.Length; i++)
                        {
                            if (roots[i].GetComponentInChildren<UIHomeWindow>(true) != null)
                            {
                                arrived = true;
                                break;
                            }
                        }
                    }
                }

                if (!arrived)
                {
                    yield return null;
                }
            }

            Assert.IsTrue(arrived, "Boot 未能把流程推进到 scene_home 并拉起 UIHomeWindow");
            Assert.IsNotNull(NextAssetSystem.GetPackage(PackageName), "默认包应已注册");
            Assert.IsTrue(GameManager.Instance.HasGamePackage, "默认包应已交给 GameManager");
        }

        private static IEnumerator CheckScene(ResourcePackage package, string address, string scriptName)
        {
            SceneHandle handle = package.LoadSceneAsync(address, LoadSceneMode.Additive, true, 100);
            float deadline = Time.realtimeSinceStartup + 120f;
            while (!handle.IsDone && Time.realtimeSinceStartup < deadline)
            {
                package.Tick();
                yield return null;
            }

            Assert.IsTrue(handle.IsSucceeded, address + ": " + handle.Error);
            Assert.IsTrue(handle.TryGetScene(out Scene scene), address + " 场景无效");
            Assert.Greater(scene.GetRootGameObjects().Length, 0, address + " 没有根对象");

            bool found = false;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length && !found; i++)
            {
                Component[] components = roots[i].GetComponentsInChildren<Component>(true);
                for (int c = 0; c < components.Length; c++)
                {
                    if (components[c] != null && components[c].GetType().Name == scriptName)
                    {
                        found = true;
                        break;
                    }
                }
            }

            Assert.IsTrue(found, address + " 缺少脚本 " + scriptName);
            handle.Unload();
            Assert.IsFalse(handle.IsValid, address + " 卸载后句柄仍有效");
            yield return null;
        }
    }
}
