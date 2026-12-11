using System;
using System.Collections.Generic;
using NextAsset.Editor.Collector;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Tools
{
    /// <summary>
    /// 变体收集的批处理入口：
    /// Unity -batchmode -projectPath &lt;工程&gt; -executeMethod NextAsset.Editor.Tools.ShaderVariantCollectorBatch.Run
    ///
    /// 可选参数：
    /// -nextAssetConfig &lt;CollectorConfig 资产路径&gt;（缺省取工程内第一个收集配置）
    /// -nextAssetPackage &lt;包名|all&gt;（缺省 all）
    /// -nextAssetSvcOutput &lt;输出目录&gt;（缺省 Assets/NextAssetGenerated/ShaderVariants）
    /// 任一包收集失败时以非零退出码结束。
    /// </summary>
    public static class ShaderVariantCollectorBatch
    {
        private const string DefaultOutputDirectory = "Assets/NextAssetGenerated/ShaderVariants";

        public static void Run()
        {
            string[] args = Environment.GetCommandLineArgs();
            string configPath = ReadArgument(args, "-nextAssetConfig");
            string packageArgument = ReadArgument(args, "-nextAssetPackage") ?? "all";
            string outputDirectory = ReadArgument(args, "-nextAssetSvcOutput") ?? DefaultOutputDirectory;

            CollectorConfig config = LoadConfig(configPath);
            if (config == null)
            {
                Fail("没有可用的收集配置: " + (configPath ?? "（未指定且工程内未找到）"));
                return;
            }

            List<string> packages = ResolvePackages(config, packageArgument);
            if (packages == null)
            {
                Fail("收集配置里没有可收集的包: " + packageArgument);
                return;
            }

            for (int i = 0; i < packages.Count; i++)
            {
                string savePath = outputDirectory.TrimEnd('/') + "/" + packages[i] + ".shadervariants";
                ShaderVariantCollectResult result = ShaderVariantCollector.Collect(config, packages[i], savePath);
                if (!result.Success)
                {
                    Fail("包 " + packages[i] + " 变体收集失败: " + result.Error);
                    return;
                }

                // 一行可被 CI 直接 grep 的结论：包名、材质数、着色器数、变体数、路径。
                Debug.Log("[nextasset] svc package=" + packages[i]
                    + " materials=" + result.MaterialCount
                    + " shaders=" + result.ShaderCount
                    + " variants=" + result.VariantCount
                    + " path=" + result.SavePath);
            }

            AssetDatabase.SaveAssets();
            EditorApplication.Exit(0);
        }

        private static CollectorConfig LoadConfig(string configPath)
        {
            if (!string.IsNullOrEmpty(configPath))
            {
                return AssetDatabase.LoadAssetAtPath<CollectorConfig>(configPath);
            }

            string[] guids = AssetDatabase.FindAssets("t:CollectorConfig");
            for (int i = 0; i < guids.Length; i++)
            {
                var config = AssetDatabase.LoadAssetAtPath<CollectorConfig>(AssetDatabase.GUIDToAssetPath(guids[i]));
                if (config != null)
                {
                    return config;
                }
            }

            return null;
        }

        private static List<string> ResolvePackages(CollectorConfig config, string packageArgument)
        {
            var packages = new List<string>();
            if (string.Equals(packageArgument, "all", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < config.Packages.Count; i++)
                {
                    if (config.Packages[i].Enabled)
                    {
                        packages.Add(config.Packages[i].Name);
                    }
                }

                return packages.Count > 0 ? packages : null;
            }

            return config.FindPackage(packageArgument) != null ? new List<string> { packageArgument } : null;
        }

        private static string ReadArgument(string[] args, string name)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.Ordinal))
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        private static void Fail(string message)
        {
            Debug.LogError("[nextasset] svc failed: " + message);
            EditorApplication.Exit(1);
        }
    }
}
