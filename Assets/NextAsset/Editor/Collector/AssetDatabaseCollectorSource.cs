using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Build;
using NextAsset.Utility;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Collector
{
    /// <summary>
    /// 基于 AssetDatabase 的收集资源来源：工程内实际资源与依赖。
    /// 枚举与依赖都先过 <see cref="CollectorAssetFilter"/>：脚本、程序集与文件夹不是可打包资源，
    /// 漏掉这层过滤会让整批 AssetBundle 构建被 Unity 拒绝。
    /// </summary>
    public sealed class AssetDatabaseCollectorSource : ICollectorAssetSource
    {
        private readonly string m_ProjectRoot;
        private readonly AssetDependencyDatabase m_DependencyDatabase;

        /// <summary>不传依赖库时每次实时查询 AssetDatabase，行为与旧实现完全一致。</summary>
        public AssetDatabaseCollectorSource(string projectRoot, AssetDependencyDatabase dependencyDatabase = null)
        {
            m_ProjectRoot = projectRoot ?? string.Empty;
            m_DependencyDatabase = dependencyDatabase;
        }

        public IReadOnlyList<string> FindAssets(string folderOrPattern)
        {
            var result = new List<string>();
            // 收集路径允许是单个资源文件：AssetDatabase.FindAssets 的目录参数传文件时返回空，
            // 必须先文件命中再回退到目录/通配路径，否则「一个变体集合一个收集组」永远收集不到资源。
            string singleAsset = PathUtility.Normalize(folderOrPattern);
            if (!string.IsNullOrEmpty(singleAsset)
                && CollectorAssetFilter.IsPackableAsset(singleAsset)
                && File.Exists(Path.Combine(m_ProjectRoot, singleAsset)))
            {
                result.Add(singleAsset);
                return result;
            }

            string root = CollectorRule.GetCollectRoot(folderOrPattern);
            if (string.IsNullOrEmpty(root) || !root.StartsWith("Assets", StringComparison.Ordinal))
            {
                root = "Assets";
            }

            string[] guids = AssetDatabase.FindAssets(string.Empty, new[] { root });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path) || !CollectorAssetFilter.IsPackableAsset(path))
                {
                    continue;
                }

                string normalized = PathUtility.Normalize(path);
                bool matches = string.Equals(normalized, folderOrPattern, StringComparison.Ordinal)
                    || normalized.StartsWith(root + "/", StringComparison.Ordinal)
                    || CollectorRule.MatchesPattern(normalized, folderOrPattern);
                if (matches)
                {
                    result.Add(normalized);
                }
            }

            result.Sort(StringComparer.Ordinal);
            return result;
        }

        public IReadOnlyList<string> GetDependencies(string assetPath)
        {
            if (m_DependencyDatabase == null)
            {
                return QueryDependencies(assetPath);
            }

            return m_DependencyDatabase.GetDependencies(
                assetPath,
                path => AssetDependencyDatabase.ComputeKey(
                    ResolvePath(path), EditorUserBuildSettings.activeBuildTarget.ToString(), Application.unityVersion),
                QueryDependencies);
        }

        private IReadOnlyList<string> QueryDependencies(string assetPath)
        {
            var result = new List<string>();
            // 只取直接依赖：闭包展开由 DependencyCollector 递归完成，避免把传递依赖误记为直接依赖。
            string[] dependencies = AssetDatabase.GetDependencies(assetPath, false);
            for (int i = 0; i < dependencies.Length; i++)
            {
                string dependency = PathUtility.Normalize(dependencies[i]);
                if (!string.IsNullOrEmpty(dependency)
                    && !string.Equals(dependency, assetPath, StringComparison.Ordinal)
                    && CollectorAssetFilter.IsPackableAsset(dependency))
                {
                    result.Add(dependency);
                }
            }

            return result;
        }

        public bool Exists(string assetPath)
        {
            return File.Exists(ResolvePath(assetPath));
        }

        public long GetFileSize(string assetPath)
        {
            var info = new FileInfo(ResolvePath(assetPath));
            return info.Exists ? info.Length : 0L;
        }

        public long GetLastWriteTimeUtcTicks(string assetPath)
        {
            var info = new FileInfo(ResolvePath(assetPath));
            return info.Exists ? info.LastWriteTimeUtc.Ticks : 0L;
        }

        private string ResolvePath(string assetPath)
        {
            return Path.Combine(m_ProjectRoot, PathUtility.Normalize(assetPath));
        }
    }
}
