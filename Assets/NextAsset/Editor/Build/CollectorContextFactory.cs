using System;
using NextAsset.Editor.Collector;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 收集上下文的唯一构造入口：构建与收集预览都从这里取上下文。
    /// 两处各拼一份上下文时，预览会悄悄漏掉「路径校验」「共享资源独立成包」「依赖缓存」，
    /// 于是预览说 3 个包、构建出 5 个包；选项只有一个来源就没有这个问题。
    /// </summary>
    public static class CollectorContextFactory
    {
        /// <summary>按显式选项构造上下文；dependencyDatabase 为 null 时每次实时查询依赖。</summary>
        public static CollectorContext Create(
            bool enableAssetPathValidation,
            bool packSharedAssetsAlone,
            AssetDependencyDatabase dependencyDatabase = null)
        {
            return new CollectorContext
            {
                Source = new AssetDatabaseCollectorSource(BuildPaths.ProjectRoot, dependencyDatabase),
                MappingFileLoader = path => CollectorMappingFile.Load(BuildPaths.ProjectRoot, path),
                EnableAssetPathValidation = enableAssetPathValidation,
                PackSharedAssetsAlone = packSharedAssetsAlone,
            };
        }

        /// <summary>
        /// 按构建设置资产构造上下文，并交出同一个依赖缓存库实例：
        /// 构建会把它带回结果里用于落盘，预览只读不写。
        /// settings 为 null 时取默认选项（开启路径校验、不单独拆共享资源）。
        /// </summary>
        public static CollectorContext Create(BuildSettings settings, out AssetDependencyDatabase dependencyDatabase)
        {
            if (settings == null)
            {
                dependencyDatabase = null;
                return Create(true, false, null);
            }

            dependencyDatabase = settings.CreateDependencyDatabase();
            return Create(settings.EnableAssetPathValidation, settings.PackSharedAssetsAlone, dependencyDatabase);
        }
    }
}
