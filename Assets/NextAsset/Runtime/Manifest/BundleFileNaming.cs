using System;
using System.IO;

namespace NextAsset.Manifest
{
    /// <summary>
    /// 包体导出命名样式。数值与 YooAsset 的 EFileNameStyle 一致，便于对照与迁移。
    /// </summary>
    public enum EFileNameStyle
    {
        /// <summary>只用文件哈希命名，扩展名沿用包名的扩展名。</summary>
        HashName = 0,

        /// <summary>只用包名命名（可读性最好，但内容变化不会换文件名）。</summary>
        BundleName = 1,

        /// <summary>包名 + 文件哈希，哈希插在扩展名之前。</summary>
        BundleName_HashName = 2,
    }

    /// <summary>
    /// 包体物理文件名派生：由命名样式、包名与文件哈希求文件名。
    /// 编辑器构建与运行期读取共用同一实现，避免两端算法分叉导致找不到包体。
    /// </summary>
    public static class BundleFileNaming
    {
        /// <summary>样式是否在定义范围内；历史清单缺少该字段时按 BundleName 处理。</summary>
        public static bool IsDefined(EFileNameStyle style)
        {
            return style == EFileNameStyle.HashName
                || style == EFileNameStyle.BundleName
                || style == EFileNameStyle.BundleName_HashName;
        }

        /// <summary>按样式求包体文件名；样式非法或包名为空时抛出。</summary>
        public static string GetFileName(EFileNameStyle style, string bundleName, string fileHash)
        {
            if (string.IsNullOrEmpty(bundleName))
            {
                throw new ArgumentException("包名不得为空", nameof(bundleName));
            }

            string hash = fileHash ?? string.Empty;
            switch (style)
            {
                case EFileNameStyle.HashName:
                    return hash + Path.GetExtension(bundleName);

                case EFileNameStyle.BundleName:
                    return bundleName;

                case EFileNameStyle.BundleName_HashName:
                {
                    string extension = Path.GetExtension(bundleName);
                    if (string.IsNullOrEmpty(extension))
                    {
                        return bundleName + "_" + hash;
                    }

                    string fileName = bundleName.Substring(0, bundleName.Length - extension.Length);
                    return fileName + "_" + hash + extension;
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(style), style, "未知的包体命名样式");
            }
        }
    }
}
