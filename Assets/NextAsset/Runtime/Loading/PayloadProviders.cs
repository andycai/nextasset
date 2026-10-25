using NextAsset.FileAccess;
using UnityEngine;

namespace NextAsset.Loading
{
    /// <summary>
    /// 按运行环境选择包体字节供给方式。
    /// <para>
    /// 判定依据只有一条：内置目录是不是 URL。WebGL（含微信/抖音小游戏，
    /// 它们是 WebGL 派生目标）的 `streamingAssetsPath` 是 URL，`System.IO` 打不开；
    /// 其余平台是普通目录，同步读取即可。
    /// </para>
    /// <para>
    /// 这里不按条件编译分支，而按运行时路径判定：条件编译会让「编辑器里模拟平台」与
    /// 「真机」走到不同的代码路径，而这条差异正是最容易漏测的地方。
    /// </para>
    /// </summary>
    public static class PayloadProviders
    {
        /// <summary>内置目录是否只能通过 URL 访问。</summary>
        public static bool RequiresUrlFetch =>
            !string.IsNullOrEmpty(Application.streamingAssetsPath)
            && (Application.streamingAssetsPath.StartsWith("http://", System.StringComparison.OrdinalIgnoreCase)
                || Application.streamingAssetsPath.StartsWith("https://", System.StringComparison.OrdinalIgnoreCase)
                || Application.streamingAssetsPath.Contains("://"));

        /// <summary>
        /// 组装供给器：需要 URL 时用异步网络读取（可写来源优先），否则用本地文件读取。
        /// 显式注入的供给器优先于这里的任何判定。
        /// </summary>
        public static IBundlePayloadProvider CreateFor(
            EPackageMode mode,
            string packageName,
            IPlatformBridge bridge,
            FileAccessSet set)
        {
            if (mode == EPackageMode.EditorSimulation || !RequiresUrlFetch)
            {
                return new FileAccessPayloadProvider(set.ReadOnly, set.Writable);
            }

            // 可写来源由 FileAccessFactory 组装：小游戏是平台文件接口，WebGL 是内存缓存。
            // 这里只经过 IFileAccess 的窄接口，不直接调用平台桥，避免出现第二条平台分支。
            return new WebBundlePayloadProvider(
                BuildBuiltinUrl(packageName),
                fileName => set.Writable != null && set.Writable.Exists(fileName),
                fileName =>
                {
                    if (set.Writable == null)
                    {
                        return null;
                    }

                    FileAccessResult<byte[]> local = set.Writable.ReadAllBytes(fileName);
                    return local.Success ? local.Value : null;
                });
        }

        private static string BuildBuiltinUrl(string packageName)
        {
            string root = Application.streamingAssetsPath;
            if (!root.EndsWith("/", System.StringComparison.Ordinal))
            {
                root += "/";
            }

            return root
                + FileRootResolver.FrameworkDirectoryName + "/"
                + packageName;
        }
    }
}
