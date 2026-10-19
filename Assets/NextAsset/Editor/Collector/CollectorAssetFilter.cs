using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Collector
{
    /// <summary>
    /// 可打包资源判定：脚本、程序集、着色器片段、无扩展名文件、文件夹与 Unity 无法识别的资源不得进入 AssetBundle。
    /// 脚本与其依赖由程序集承载，把 .cs 写进 AssetBundle 会让 Unity 直接拒绝整批构建；
    /// 判定放在资源来源一侧，收集核心与打包策略保持与资源类型无关。
    /// </summary>
    public static class CollectorAssetFilter
    {
        /// <summary>不允许打进包体的扩展名；空串代表无扩展名文件（含 .meta 之类的点文件在下方单独处理）。</summary>
        public static readonly HashSet<string> IgnoredExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            string.Empty,
            ".cs",
            ".js",
            ".boo",
            ".dll",
            ".so",
            ".a",
            ".meta",
            ".cginc",
            ".hlsl",
            ".asmdef",
            ".asmref",
            ".rsp",
        };

        /// <summary>按扩展名判定；文件名以 . 开头（隐藏文件）同样视为不可打包。</summary>
        public static bool IsIgnoredExtension(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return true;
            }

            string extension = System.IO.Path.GetExtension(path);
            if (IgnoredExtensions.Contains(extension))
            {
                return true;
            }

            // 文件名以点开头（隐藏文件）：整段不可打包。
            int slash = path.LastIndexOf('/');
            return path.LastIndexOf('.') == slash + 1;
        }

        /// <summary>是否为工程内可打包资源；文件夹、工程外路径与 Unity 无法识别的资源一律返回假。</summary>
        public static bool IsPackableAsset(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath) || IsIgnoredExtension(assetPath))
            {
                return false;
            }

            if (!assetPath.StartsWith("Assets/", StringComparison.Ordinal)
                && !assetPath.StartsWith("Packages/", StringComparison.Ordinal))
            {
                return false;
            }

            if (AssetDatabase.IsValidFolder(assetPath))
            {
                return false;
            }

            return IsPackableMainAsset(assetPath);
        }

        /// <summary>主资源类型判定：DefaultAsset（Unity 无法识别）与光照数据不能进包。</summary>
        public static bool IsPackableMainAsset(string assetPath)
        {
            Type type = AssetDatabase.GetMainAssetTypeAtPath(assetPath);
            if (type == null || type == typeof(DefaultAsset))
            {
                return false;
            }

            string typeName = type.Name;
            return !string.Equals(typeName, "LightingDataAsset", StringComparison.Ordinal)
                && !string.Equals(typeName, "LightmapParameters", StringComparison.Ordinal);
        }
    }
}
