using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using NextAsset.Utility;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 单资源即时构建：只为选中的资源（含其依赖闭包）出一个可加载的包。
    /// 整包构建动辄几分钟，改一张贴图就要等一轮，真机验证循环因此变得很长；
    /// 这条路径复用同一套收集/打包/清单代码，只把收集范围缩到一个资源，产物结构与正式构建一致。
    /// 它不写构建设置资产、不动正式输出目录，产物落在 `Bundles/Instant/&lt;平台&gt;/&lt;包名&gt;`。
    /// </summary>
    public static class InstantAssetBuild
    {
        public const string PackageNamePrefix = "instant_";

        [MenuItem("Assets/NextAsset/即时构建选中资源", false, 2000)]
        private static void BuildFromSelection()
        {
            string[] selected = Selection.assetGUIDs == null
                ? null
                : System.Array.ConvertAll(Selection.assetGUIDs, AssetDatabase.GUIDToAssetPath);
            if (selected == null || selected.Length == 0)
            {
                return;
            }

            for (int i = 0; i < selected.Length; i++)
            {
                BuildResult result = Build(selected[i]);
                if (!result.Success)
                {
                    Debug.LogError("[NextAsset] 即时构建失败 " + selected[i] + ": " + result.ErrorMessage);
                    return;
                }

                Debug.Log(
                    "[NextAsset] 即时构建完成 " + selected[i]
                    + " → " + result.OutputDirectory
                    + "（" + result.Bundles.Count + " 个包体，"
                    + result.TotalSeconds.ToString("0.00") + "s）");
            }
        }

        [MenuItem("Assets/NextAsset/即时构建选中资源", true)]
        private static bool BuildFromSelectionValidate()
        {
            if (Selection.assetGUIDs == null || Selection.assetGUIDs.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < Selection.assetGUIDs.Length; i++)
            {
                if (!CollectorAssetFilter.IsPackableAsset(AssetDatabase.GUIDToAssetPath(Selection.assetGUIDs[i])))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>为单个资源构造一次构建参数；资源不可打包或不存在时返回 null 并给出原因。</summary>
        public static BuildParameters CreateParameters(string assetPath, out string error)
        {
            error = null;
            string normalized = PathUtility.Normalize(assetPath);
            if (string.IsNullOrEmpty(normalized) || !normalized.StartsWith("Assets/", System.StringComparison.Ordinal))
            {
                error = "只能即时构建工程内资源: " + assetPath;
                return null;
            }

            if (!File.Exists(BuildPaths.ResolveProjectPath(normalized)))
            {
                error = "资源不存在: " + normalized;
                return null;
            }

            if (!CollectorAssetFilter.IsPackableAsset(normalized))
            {
                error = "该资源类型不进包（脚本/程序集/文件夹等）: " + normalized;
                return null;
            }

            // 用一次性的内存配置代替资产：即时构建不该要求工程里先有一份 CollectorConfig，
            // 也不该把"只含一个资源"的临时规则写进用户的正式配置。
            CollectorConfig config = ScriptableObject.CreateInstance<CollectorConfig>();
            CollectorPackage package = config.AddPackage(PackageNameFor(normalized));
            CollectGroup group = config.AddGroup(package, "instant");
            group.CollectPath = normalized;
            group.PackStrategy = EBundlePackStrategy.PerAsset;
            group.AddressRule = EAddressRule.PathWithoutExtension;

            BuildSettings settings = ScriptableObject.CreateInstance<BuildSettings>();
            settings.CollectorConfig = config;
            settings.PackageName = package.Name;
            settings.PackageVersion = "1.0.0";
            settings.OutputDirectory = InstantOutputDirectory(package.Name);
            settings.CleanOutput = true;
            settings.ClearBuildCache = false;
            settings.BundledCopyOption = EBundledCopyOption.None;
            settings.VerifyBuildResult = true;

            BuildParameters parameters = settings.CreateParameters();
            parameters.Config = config;
            return parameters;
        }

        /// <summary>即时构建一个资源；失败时返回带原因的失败结论，不抛异常到编辑器。</summary>
        public static BuildResult Build(string assetPath, IBuildProgress progress = null)
        {
            BuildParameters parameters = CreateParameters(assetPath, out string error);
            if (parameters == null)
            {
                return BuildResult.Fail(error);
            }

            return BuildRunner.Run(parameters, BuildPipelineCatalog.AssetBundleName, progress);
        }

        /// <summary>即时产物包名：`instant_&lt;资源名去扩展名&gt;`，保证是安全单段名。</summary>
        public static string PackageNameFor(string assetPath)
        {
            string name = Path.GetFileNameWithoutExtension(assetPath ?? string.Empty);
            var builder = new System.Text.StringBuilder(PackageNamePrefix.Length + name.Length);
            builder.Append(PackageNamePrefix);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                builder.Append(char.IsLetterOrDigit(c) ? c : '_');
            }

            return builder.ToString().ToLowerInvariant();
        }

        /// <summary>即时构建输出根：与正式产物分开，避免被当成可发布的包。</summary>
        public static string InstantOutputDirectory(string packageName)
        {
            return Path.Combine(
                BuildPaths.ProjectRoot, BuildPaths.OutputRootName, "Instant",
                EditorUserBuildSettings.activeBuildTarget.ToString(), packageName);
        }

        /// <summary>批量构建一组资源（供批处理或多选调用）。</summary>
        public static List<BuildResult> BuildAll(IReadOnlyList<string> assetPaths)
        {
            var results = new List<BuildResult>();
            if (assetPaths == null)
            {
                return results;
            }

            for (int i = 0; i < assetPaths.Count; i++)
            {
                results.Add(Build(assetPaths[i]));
            }

            return results;
        }
    }
}
