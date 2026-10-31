namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 首包资源的拷贝选项，取值与 YooAsset 的 EBundledCopyOption 一致。
    /// </summary>
    public enum EBundledCopyOption
    {
        /// <summary>不拷贝任何文件。</summary>
        None = 0,

        /// <summary>先清空已有文件，再拷贝全部资源包。</summary>
        ClearAndCopyAll = 1,

        /// <summary>先清空已有文件，再按资源标签拷贝命中的资源包。</summary>
        ClearAndCopyByTags = 2,

        /// <summary>不清空已有文件，直接拷贝全部资源包。</summary>
        OnlyCopyAll = 3,

        /// <summary>不清空已有文件，直接按资源标签拷贝命中的资源包。</summary>
        OnlyCopyByTags = 4,
    }

    /// <summary>首包拷贝选项的判定与标签解析。</summary>
    public static class BundledCopyOptions
    {
        /// <summary>是否需要在拷贝前清空目标目录。</summary>
        public static bool ShouldClear(EBundledCopyOption option)
        {
            return option == EBundledCopyOption.ClearAndCopyAll || option == EBundledCopyOption.ClearAndCopyByTags;
        }

        /// <summary>是否按标签筛选要拷贝的包。</summary>
        public static bool IsByTags(EBundledCopyOption option)
        {
            return option == EBundledCopyOption.ClearAndCopyByTags || option == EBundledCopyOption.OnlyCopyByTags;
        }

        /// <summary>解析标签参数：分号分隔，去空项；空参数返回空数组。</summary>
        public static string[] ParseTags(string copyParams)
        {
            if (string.IsNullOrEmpty(copyParams))
            {
                return System.Array.Empty<string>();
            }

            string[] parts = copyParams.Split(';');
            var tags = new System.Collections.Generic.List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string tag = parts[i].Trim();
                if (tag.Length > 0)
                {
                    tags.Add(tag);
                }
            }

            return tags.ToArray();
        }

        /// <summary>包标签是否命中给定标签集合中的任意一个。</summary>
        public static bool HasAnyTag(System.Collections.Generic.IReadOnlyList<string> bundleTags, string[] wanted)
        {
            if (wanted == null || wanted.Length == 0 || bundleTags == null)
            {
                return false;
            }

            for (int i = 0; i < bundleTags.Count; i++)
            {
                for (int j = 0; j < wanted.Length; j++)
                {
                    if (string.Equals(bundleTags[i], wanted[j], System.StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
