using System.IO;
using UnityEngine;

namespace NextAsset.FileAccess
{
    /// <summary>内置根、沙盒根与包子目录解析；编辑器与真机语义一致。</summary>
    public static class FileRootResolver
    {
        public const string FrameworkDirectoryName = "NextAsset";

        private const string EditorCacheDirectoryName = "NextAssetCache";

        /// <summary>内置根：随包目录下的框架子目录，编辑器下取工程内对应目录。</summary>
        public static string ResolveBuiltinRoot(string packageName)
        {
            string baseDirectory;
#if UNITY_EDITOR
            baseDirectory = Path.Combine(Application.dataPath, "StreamingAssets");
#else
            baseDirectory = Application.streamingAssetsPath;
#endif
            return CombinePackageDirectory(baseDirectory, packageName);
        }

        /// <summary>沙盒根：可写数据目录下的框架子目录，编辑器下取工程本地缓存目录。</summary>
        public static string ResolveSandboxRoot(string packageName)
        {
            string baseDirectory;
#if UNITY_EDITOR
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            baseDirectory = Path.Combine(projectRoot, "Library", EditorCacheDirectoryName);
#else
            baseDirectory = Application.persistentDataPath;
#endif
            return CombinePackageDirectory(baseDirectory, packageName);
        }

        private static string CombinePackageDirectory(string baseDirectory, string packageName)
        {
            return Path.Combine(baseDirectory, FrameworkDirectoryName, packageName);
        }
    }
}
