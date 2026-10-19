using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Simulate;
using NextAsset.FileAccess;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 构建目录解析与删除安全边界：工程根、默认输出目录、内置只读根与模拟清单缓存目录。
    /// 所有删除与覆盖写入都必须先通过 <see cref="IsSafeToClean"/>，避免误删工程目录。
    /// </summary>
    public static class BuildPaths
    {
        public const string OutputRootName = "Bundles";

        private const string StreamingAssetsRoot = "Assets/StreamingAssets/NextAsset";

        private static readonly string[] ProtectedTopLevelDirectories =
        {
            "Assets", "Packages", "ProjectSettings", "Library", "Temp", "Logs", "Obj", "UserSettings", "Tools", ".git", ".mozi",
        };

        /// <summary>工程根目录（Assets 的父目录）。</summary>
        public static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

        /// <summary>默认输出目录：工程根下 Bundles/&lt;平台&gt;/&lt;包名&gt;。</summary>
        public static string GetDefaultOutputDirectory(BuildTarget target, string packageName)
        {
            string package = string.IsNullOrEmpty(packageName) ? "core" : packageName;
            return Path.Combine(ProjectRoot, OutputRootName, target.ToString(), package);
        }

        /// <summary>把工程相对路径解析为绝对路径；已是绝对路径时原样规范化。</summary>
        public static string ResolveProjectPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return ProjectRoot;
            }

            return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(ProjectRoot, path));
        }

        /// <summary>内置只读根：运行期离线模式读取包体的目录，随包目录下的框架子目录。</summary>
        public static string GetStreamingAssetsDirectory(string packageName)
        {
            return FileRootResolver.ResolveBuiltinRoot(packageName);
        }

        /// <summary>编辑器模拟清单缓存目录。</summary>
        public static string GetSimulateCacheDirectory()
        {
            return SimulateManifestCache.GetCacheDirectory(ProjectRoot);
        }

        /// <summary>把绝对路径转为工程相对路径（正斜杠）；不在工程内时返回空串。</summary>
        public static string ToProjectRelative(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            string root = Path.GetFullPath(ProjectRoot).TrimEnd(Path.DirectorySeparatorChar);
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            if (string.Equals(full, root, StringComparison.Ordinal))
            {
                return string.Empty;
            }

            string prefix = root + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.Ordinal))
            {
                return string.Empty;
            }

            return full.Substring(prefix.Length).Replace('\\', '/');
        }

        /// <summary>
        /// 是否允许删除或覆盖该目录：必须严格位于工程内，且不是工程根或受保护顶层目录；
        /// 唯一例外是内置只读根 Assets/StreamingAssets/NextAsset/&lt;包名&gt;，构建拷贝需要清理旧包。
        /// </summary>
        public static bool IsSafeToClean(string path)
        {
            string relative = ToProjectRelative(path);
            if (relative.Length == 0)
            {
                return false;
            }

            if (string.Equals(relative, StreamingAssetsRoot, StringComparison.Ordinal))
            {
                return false;
            }

            if (relative.StartsWith(StreamingAssetsRoot + "/", StringComparison.Ordinal))
            {
                return true;
            }

            string topLevel = relative.Split('/')[0];
            for (int i = 0; i < ProtectedTopLevelDirectories.Length; i++)
            {
                if (string.Equals(topLevel, ProtectedTopLevelDirectories[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>删除目录；目标不在安全边界内时抛出，拒绝执行。</summary>
        public static void DeleteDirectory(string directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return;
            }

            if (!IsSafeToClean(directory))
            {
                throw new InvalidOperationException("拒绝删除工程目录之外的路径: " + directory);
            }

            Directory.Delete(directory, true);
        }

        /// <summary>
        /// 把运行期产物拷贝到内置只读根：清单、版本记录、包体与包哈希。
        /// 模拟清单不拷贝——它含资源工程路径，不得进入玩家构建。
        /// </summary>
        public static IReadOnlyList<string> CopyRuntimeArtifacts(
            string sourceDirectory,
            string targetDirectory,
            IReadOnlyList<string> bundleNames)
        {
            if (string.IsNullOrEmpty(sourceDirectory) || !Directory.Exists(sourceDirectory))
            {
                throw new InvalidOperationException("构建输出目录不存在: " + sourceDirectory);
            }

            if (string.IsNullOrEmpty(targetDirectory))
            {
                throw new ArgumentException("目标目录不得为空", nameof(targetDirectory));
            }

            if (!IsSafeToClean(targetDirectory))
            {
                throw new InvalidOperationException("拒绝写入非构建目录: " + targetDirectory);
            }

            if (Directory.Exists(targetDirectory))
            {
                Directory.Delete(targetDirectory, true);
            }

            Directory.CreateDirectory(targetDirectory);
            var copied = new List<string>();
            CopyFile(Path.Combine(sourceDirectory, ManifestWriter.ManifestFileName), targetDirectory, copied);
            CopyFile(Path.Combine(sourceDirectory, ManifestWriter.VersionFileName), targetDirectory, copied);
            if (bundleNames != null)
            {
                for (int i = 0; i < bundleNames.Count; i++)
                {
                    string bundleName = bundleNames[i];
                    if (string.IsNullOrEmpty(bundleName))
                    {
                        continue;
                    }

                    CopyFile(Path.Combine(sourceDirectory, bundleName), targetDirectory, copied);
                    CopyFile(
                        Path.Combine(sourceDirectory, ManifestWriter.SanitizeFileName(bundleName) + ManifestWriter.HashExtension),
                        targetDirectory,
                        copied);
                }
            }

            return copied;
        }

        private static void CopyFile(string sourcePath, string targetDirectory, List<string> copied)
        {
            if (!File.Exists(sourcePath))
            {
                throw new FileNotFoundException("构建产物缺失: " + sourcePath, sourcePath);
            }

            string destination = Path.Combine(targetDirectory, Path.GetFileName(sourcePath));
            File.Copy(sourcePath, destination, true);
            copied.Add(destination);
        }
    }
}
