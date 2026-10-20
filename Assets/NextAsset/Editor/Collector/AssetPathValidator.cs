using System;
using System.Collections.Generic;
using System.Globalization;

namespace NextAsset.Editor.Collector
{
    /// <summary>
    /// 资源路径合法性校验：检出 Unicode 格式控制字符（零宽空格、方向覆盖等）。
    /// 这类字符肉眼不可见，却会让寻址键、包名与远端文件名悄悄分叉，构建期必须拦住。
    /// 与 YooAsset 的 EnableAssetPathValidation 同语义。
    /// </summary>
    public static class AssetPathValidator
    {
        /// <summary>路径中是否含格式控制字符；命中时给出首个字符的转义描述。</summary>
        public static bool TryFindFormatCharacter(string assetPath, out string escaped)
        {
            escaped = null;
            if (string.IsNullOrEmpty(assetPath))
            {
                return false;
            }

            for (int i = 0; i < assetPath.Length; i++)
            {
                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(assetPath[i]);
                if (category == UnicodeCategory.Format
                    || category == UnicodeCategory.Control
                    || category == UnicodeCategory.Surrogate)
                {
                    escaped = "U+" + ((int)assetPath[i]).ToString("X4", CultureInfo.InvariantCulture)
                        + " @ 位置 " + i;
                    return true;
                }
            }

            return false;
        }

        /// <summary>检查一组路径，返回全部非法路径与描述；全部合法时返回空列表。</summary>
        public static List<string> FindInvalid(IEnumerable<string> assetPaths)
        {
            var invalid = new List<string>();
            if (assetPaths == null)
            {
                return invalid;
            }

            foreach (string path in assetPaths)
            {
                if (TryFindFormatCharacter(path, out string escaped))
                {
                    invalid.Add(path + "（" + escaped + "）");
                }
            }

            invalid.Sort(StringComparer.Ordinal);
            return invalid;
        }
    }
}
