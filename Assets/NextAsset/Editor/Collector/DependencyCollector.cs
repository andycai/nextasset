using System;
using System.Collections.Generic;
using NextAsset.Utility;

namespace NextAsset.Editor.Collector
{
    /// <summary>收集器的资源来源抽象：枚举、依赖、存在性与时间戳由实现提供。</summary>
    public interface ICollectorAssetSource
    {
        IReadOnlyList<string> FindAssets(string folderOrPattern);

        IReadOnlyList<string> GetDependencies(string assetPath);

        bool Exists(string assetPath);

        long GetFileSize(string assetPath);

        long GetLastWriteTimeUtcTicks(string assetPath);
    }

    /// <summary>依赖闭包结果：含收集范围外资源与检测到的环。</summary>
    public sealed class DependencyClosure
    {
        public List<string> Assets { get; } = new List<string>();

        public List<string> OutOfScopeAssets { get; } = new List<string>();

        public List<string> Cycle { get; } = new List<string>();

        public bool Success => Cycle.Count == 0;
    }

    /// <summary>依赖闭包展开与循环依赖检测。</summary>
    public static class DependencyCollector
    {
        /// <summary>对根资源集合递归展开直接依赖；范围外资源计入结果，遇到环时返回参与环的资源路径。</summary>
        public static DependencyClosure Expand(ICollectorAssetSource source, IReadOnlyList<string> roots)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            var closure = new DependencyClosure();
            var rootSet = new HashSet<string>(StringComparer.Ordinal);
            if (roots != null)
            {
                for (int i = 0; i < roots.Count; i++)
                {
                    if (!string.IsNullOrEmpty(roots[i]))
                    {
                        rootSet.Add(PathUtility.Normalize(roots[i]));
                    }
                }
            }

            var visited = new HashSet<string>(StringComparer.Ordinal);
            var onStack = new List<string>();
            foreach (string root in rootSet)
            {
                Visit(source, root, visited, onStack, closure);
            }

            foreach (string asset in visited)
            {
                closure.Assets.Add(asset);
                if (!rootSet.Contains(asset))
                {
                    closure.OutOfScopeAssets.Add(asset);
                }
            }

            closure.Assets.Sort(StringComparer.Ordinal);
            closure.OutOfScopeAssets.Sort(StringComparer.Ordinal);
            return closure;
        }

        private static void Visit(
            ICollectorAssetSource source,
            string assetPath,
            HashSet<string> visited,
            List<string> onStack,
            DependencyClosure closure)
        {
            if (closure.Cycle.Count > 0)
            {
                return;
            }

            string normalized = PathUtility.Normalize(assetPath);
            int cycleStart = onStack.IndexOf(normalized);
            if (cycleStart >= 0)
            {
                for (int i = cycleStart; i < onStack.Count; i++)
                {
                    closure.Cycle.Add(onStack[i]);
                }

                return;
            }

            if (!visited.Add(normalized))
            {
                return;
            }

            onStack.Add(normalized);
            IReadOnlyList<string> dependencies = source.GetDependencies(normalized);
            if (dependencies != null)
            {
                for (int i = 0; i < dependencies.Count && closure.Cycle.Count == 0; i++)
                {
                    string dependency = PathUtility.Normalize(dependencies[i]);
                    if (string.IsNullOrEmpty(dependency))
                    {
                        continue;
                    }

                    if (source.Exists(dependency) || visited.Contains(dependency) || onStack.Contains(dependency))
                    {
                        Visit(source, dependency, visited, onStack, closure);
                    }
                }
            }

            onStack.RemoveAt(onStack.Count - 1);
        }
    }
}
