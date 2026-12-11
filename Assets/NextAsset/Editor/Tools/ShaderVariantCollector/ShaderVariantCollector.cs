using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Tools
{
    /// <summary>变体收集结果：既有落盘路径，也有「这次到底照到多少」的计数，便于批处理断言。</summary>
    public sealed class ShaderVariantCollectResult
    {
        public bool Success;
        public string Error = string.Empty;
        public string SavePath = string.Empty;
        public int MaterialCount;
        public int ShaderCount;
        public int VariantCount;
        public List<string> Materials = new List<string>();
        public List<string> Shaders = new List<string>();
    }

    /// <summary>
    /// 着色器变体收集：把收集包里的材质摆进临时场景、真正渲染一遍，
    /// 再借 Unity 的「当前变体集合」把用到的变体写成 .shadervariants。
    ///
    /// 不切场景：临时相机与球体只存在于当前场景，结束时全部销毁。
    /// 因此它可以在 EditMode 测试与 -executeMethod 批处理里直接跑。
    /// </summary>
    public static class ShaderVariantCollector
    {
        /// <summary>单批渲染的球体数量；分批是为了让相机不必一次框住上千个物体。</summary>
        public const int DefaultBatchSize = 500;

        /// <summary>
        /// 收集并保存变体集合。
        /// </summary>
        /// <param name="config">收集配置；决定「收集包里有哪些材质」。</param>
        /// <param name="packageName">收集包名；为空时取首个收集包。</param>
        /// <param name="savePath">输出 .shadervariants 资产路径（必须位于 Assets 下）。</param>
        /// <param name="extraFolders">额外扫描的材质目录或资源路径；可为空。</param>
        public static ShaderVariantCollectResult Collect(
            CollectorConfig config,
            string packageName,
            string savePath,
            string[] extraFolders = null)
        {
            var result = new ShaderVariantCollectResult { SavePath = savePath };
            if (config == null)
            {
                result.Error = "缺少收集配置";
                return result;
            }

            if (!TryNormalizeSavePath(savePath, out savePath, out string pathError))
            {
                result.Error = pathError;
                return result;
            }

            result.SavePath = savePath;

            List<string> materials;
            try
            {
                materials = CollectMaterialPaths(config, packageName, extraFolders);
            }
            catch (Exception exception)
            {
                result.Error = "收集材质失败: " + exception.Message;
                return result;
            }

            result.Materials = materials;
            result.MaterialCount = materials.Count;
            if (materials.Count == 0)
            {
                result.Error = "收集包里没有材质，变体集合会为空";
                return result;
            }

            try
            {
                RenderAndSave(materials, savePath, result);
            }
            catch (Exception exception)
            {
                result.Error = "渲染或保存变体集合失败: " + exception.Message;
                return result;
            }

            result.Success = result.VariantCount > 0;
            if (!result.Success)
            {
                result.Error = "渲染完成后变体集合为空（着色器未编译或当前图形 API 不适用）";
            }

            return result;
        }

        /// <summary>
        /// 把变体集合资产纳入收集组：已有组直接复用，没有就新建只收集这一个文件的组。
        /// 收集路径支持精确文件路径，所以不需要为了一个资产建目录。
        /// </summary>
        public static CollectGroup AddToGroup(CollectorConfig config, string packageName, string assetPath)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            CollectorPackage package = string.IsNullOrEmpty(packageName)
                ? config.FirstPackage
                : config.FindPackage(packageName);
            if (package == null)
            {
                throw new ArgumentException("收集配置里没有名为 " + packageName + " 的收集包", nameof(packageName));
            }

            string normalized = assetPath?.Replace('\\', '/').TrimEnd('/') ?? string.Empty;
            if (string.IsNullOrEmpty(normalized))
            {
                throw new ArgumentException("变体集合路径不能为空", nameof(assetPath));
            }

            for (int i = 0; i < package.Groups.Count; i++)
            {
                if (string.Equals(package.Groups[i].CollectPath, normalized, StringComparison.Ordinal))
                {
                    return package.Groups[i];
                }
            }

            CollectGroup group = config.AddGroup(package, UniqueGroupName(package, "shader_variants"));
            group.CollectPath = normalized;
            group.AddressRule = EAddressRule.AddressByFileName;
            EditorUtility.SetDirty(config);
            return group;
        }

        /// <summary>收集包里所有材质：主资源与依赖都算，重复路径只留一份。</summary>
        public static List<string> CollectMaterialPaths(
            CollectorConfig config,
            string packageName,
            string[] extraFolders = null)
        {
            CollectorContext context = CollectorContextFactory.Create(
                enableAssetPathValidation: true,
                packSharedAssetsAlone: false);
            CollectResult collect = CollectorRunner.Run(config, context, packageName);
            if (!collect.Success)
            {
                throw new InvalidOperationException(collect.ErrorMessage);
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var materials = new List<string>();
            for (int i = 0; i < collect.Assets.Count; i++)
            {
                AddIfMaterial(collect.Assets[i], seen, materials);
            }

            foreach (KeyValuePair<string, string[]> pair in collect.DependenciesByPath)
            {
                for (int i = 0; i < pair.Value.Length; i++)
                {
                    AddIfMaterial(pair.Value[i], seen, materials);
                }
            }

            if (extraFolders != null)
            {
                for (int i = 0; i < extraFolders.Length; i++)
                {
                    string folder = extraFolders[i];
                    if (string.IsNullOrEmpty(folder))
                    {
                        continue;
                    }

                    string[] guids = AssetDatabase.FindAssets("t:Material", new[] { folder });
                    for (int g = 0; g < guids.Length; g++)
                    {
                        AddIfMaterial(AssetDatabase.GUIDToAssetPath(guids[g]), seen, materials);
                    }
                }
            }

            materials.Sort(StringComparer.Ordinal);
            return materials;
        }

        private static void AddIfMaterial(string path, HashSet<string> seen, List<string> materials)
        {
            if (string.IsNullOrEmpty(path) || !seen.Add(path))
            {
                return;
            }

            if (AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(Material))
            {
                materials.Add(path);
            }
        }

        private static void RenderAndSave(
            List<string> materials,
            string savePath,
            ShaderVariantCollectResult result)
        {
            EnsureFolder(Path.GetDirectoryName(savePath)?.Replace('\\', '/'));
            if (AssetDatabase.LoadMainAssetAtPath(savePath) != null)
            {
                // 旧文件先删：直接覆盖时 ShaderVariantCollection 的内容可能不刷新。
                AssetDatabase.DeleteAsset(savePath);
            }

            var root = new GameObject("NextAsset ShaderVariant Probe");
            var shaders = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                Camera camera = CreateProbeCamera(root.transform);
                ShaderVariantUtil.ClearCurrentShaderVariantCollection();

                int batchSize = Mathf.Max(1, DefaultBatchSize);
                for (int start = 0; start < materials.Count; start += batchSize)
                {
                    int count = Mathf.Min(batchSize, materials.Count - start);
                    var spheres = new Renderer[count];
                    try
                    {
                        for (int i = 0; i < count; i++)
                        {
                            string path = materials[start + i];
                            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                            if (material == null || material.shader == null)
                            {
                                continue;
                            }

                            shaders.Add(material.shader.name);
                            spheres[i] = CreateSphere(root.transform, material, i, count);
                        }

                        FrameCamera(camera, count);
                        camera.Render();
                    }
                    finally
                    {
                        for (int i = 0; i < spheres.Length; i++)
                        {
                            if (spheres[i] != null)
                            {
                                UnityEngine.Object.DestroyImmediate(spheres[i].gameObject);
                            }
                        }
                    }
                }

                ShaderVariantUtil.SaveCurrentShaderVariantCollection(savePath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            AssetDatabase.ImportAsset(savePath, ImportAssetOptions.ForceUpdate);
            var collection = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(savePath);
            result.ShaderCount = collection != null ? collection.shaderCount : 0;
            result.VariantCount = collection != null ? collection.variantCount : 0;
            result.Shaders = new List<string>(shaders);
            result.Shaders.Sort(StringComparer.Ordinal);
        }

        private static Camera CreateProbeCamera(Transform parent)
        {
            var go = new GameObject("ProbeCamera") { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(parent, false);
            var camera = go.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.orthographic = true;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 100f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            go.AddComponent<Light>().type = LightType.Directional;
            return camera;
        }

        private static Renderer CreateSphere(Transform parent, Material material, int index, int count)
        {
            int columns = Mathf.CeilToInt(Mathf.Sqrt(count));
            int x = index % columns;
            int y = index / columns;
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "Sphere_" + index + " | " + material.name;
            sphere.transform.SetParent(parent, false);
            sphere.transform.position = new Vector3(x, -y, 0f);
            var renderer = sphere.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        private static void FrameCamera(Camera camera, int count)
        {
            int columns = Mathf.CeilToInt(Mathf.Sqrt(count));
            int rows = Mathf.CeilToInt(count / (float)columns);
            camera.transform.position = new Vector3((columns - 1) * 0.5f, -(rows - 1) * 0.5f, -10f);
            camera.transform.rotation = Quaternion.identity;
            camera.orthographicSize = Mathf.Max(1f, Mathf.Max(rows, columns) * 0.5f + 1f);
        }

        private static bool TryNormalizeSavePath(string savePath, out string normalized, out string error)
        {
            normalized = savePath?.Replace('\\', '/').Trim() ?? string.Empty;
            error = string.Empty;
            if (string.IsNullOrEmpty(normalized))
            {
                error = "变体集合保存路径不能为空";
                return false;
            }

            if (!normalized.StartsWith("Assets/", StringComparison.Ordinal))
            {
                error = "变体集合必须保存在 Assets 下: " + normalized;
                return false;
            }

            if (!normalized.EndsWith(".shadervariants", StringComparison.OrdinalIgnoreCase))
            {
                normalized += ".shadervariants";
            }

            return true;
        }

        private static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            EnsureFolder(parent);
            string name = Path.GetFileName(folder);
            if (!string.IsNullOrEmpty(name))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }

        private static string UniqueGroupName(CollectorPackage package, string baseName)
        {
            string name = baseName;
            int suffix = 1;
            while (ContainsGroup(package, name))
            {
                name = baseName + "_" + suffix++;
            }

            return name;
        }

        private static bool ContainsGroup(CollectorPackage package, string name)
        {
            for (int i = 0; i < package.Groups.Count; i++)
            {
                if (string.Equals(package.Groups[i].Name, name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
