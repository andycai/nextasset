using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Simulate;
using NextAsset.FileAccess;
using NextAsset.Manifest;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 构建目录解析与删除安全边界。
    /// 目录结构对齐 YooAsset：`Bundles/&lt;平台&gt;/&lt;包名&gt;` 是包根，其下 `OutputCache` 放引擎中间产物、
    /// `&lt;版本&gt;` 放交付产物；内置只读根是 `Assets/StreamingAssets/NextAsset/&lt;包名&gt;`。
    /// 所有删除与覆盖写入都必须先通过 <see cref="IsSafeToClean"/>，避免误删工程目录。
    /// </summary>
    public static class BuildPaths
    {
        public const string OutputRootName = "Bundles";

        /// <summary>引擎构建中间产物目录名；增量构建复用其中的缓存。</summary>
        public const string PipelineOutputFolderName = "OutputCache";

        private const string StreamingAssetsRoot = "Assets/StreamingAssets/NextAsset";

        private static readonly string[] ProtectedTopLevelDirectories =
        {
            "Assets", "Packages", "ProjectSettings", "Library", "Temp", "Logs", "Obj", "UserSettings", "Tools", ".git", ".mozi",
        };

        /// <summary>工程根目录（Assets 的父目录）。</summary>
        public static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

        /// <summary>包根目录：工程根下 `Bundles/&lt;平台&gt;/&lt;包名&gt;`。</summary>
        public static string GetDefaultOutputDirectory(BuildTarget target, string packageName)
        {
            string package = string.IsNullOrEmpty(packageName) ? "core" : packageName;
            return Path.Combine(ProjectRoot, OutputRootName, target.ToString(), package);
        }

        /// <summary>引擎构建中间产物目录：`&lt;包根&gt;/OutputCache`，只放引擎写出、随后被移动或改名之前的文件。</summary>
        public static string GetPipelineOutputDirectory(string packageRootDirectory)
        {
            return Path.Combine(packageRootDirectory, PipelineOutputFolderName);
        }

        /// <summary>交付目录：`&lt;包根&gt;/&lt;版本&gt;`，交付的包体、清单、版本记录、包哈希与报告都在这里。</summary>
        public static string GetPackageOutputDirectory(string packageRootDirectory, string packageVersion)
        {
            if (string.IsNullOrEmpty(packageVersion))
            {
                throw new ArgumentException("包版本不得为空", nameof(packageVersion));
            }

            return Path.Combine(packageRootDirectory, packageVersion);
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

        /// <summary>资源依赖缓存库路径：`Library/NextAsset/AssetDependencyDB.bin`，属于可丢弃的加速数据。</summary>
        public static string GetDependencyDatabasePath()
        {
            return Path.Combine(ProjectRoot, "Library", "NextAsset", "AssetDependencyDB.bin");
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
        /// 把运行期产物拍平拷贝到内置只读根：清单二进制、包哈希、版本记录与指定的包体。
        /// 可读 JSON 清单、构建报告与两份可读报告不拷贝——它们只用于排查，不应进入玩家构建。
        /// 构建报告在管线之后才由 BuildRunner 写出，这里拷贝必然缺失。
        /// </summary>
        public static IReadOnlyList<string> CopyRuntimeArtifacts(
            string sourceDirectory,
            string targetDirectory,
            string packageName,
            string packageVersion,
            IReadOnlyList<string> bundleFileNames,
            bool clearTarget = true)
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

            if (clearTarget && Directory.Exists(targetDirectory))
            {
                Directory.Delete(targetDirectory, true);
            }

            Directory.CreateDirectory(targetDirectory);
            var copied = new List<string>();
            CopyFile(
                Path.Combine(sourceDirectory, PackageFileNaming.GetManifestBinaryFileName(packageName, packageVersion)),
                targetDirectory,
                copied);
            CopyFile(
                Path.Combine(sourceDirectory, PackageFileNaming.GetPackageHashFileName(packageName, packageVersion)),
                targetDirectory,
                copied);
            CopyFile(
                Path.Combine(sourceDirectory, PackageFileNaming.GetPackageVersionFileName(packageName)),
                targetDirectory,
                copied);
            if (bundleFileNames != null)
            {
                for (int i = 0; i < bundleFileNames.Count; i++)
                {
                    string fileName = bundleFileNames[i];
                    if (!string.IsNullOrEmpty(fileName))
                    {
                        CopyFile(Path.Combine(sourceDirectory, fileName), targetDirectory, copied);
                    }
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
