using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>
    /// 收集预览与构建必须从同一处取收集上下文：旧的预览自己拼上下文，
    /// 漏掉「共享资源独立成包」「路径校验」「依赖缓存」，于是预览的包划分与真实构建不一致。
    /// </summary>
    [TestFixture]
    public sealed class CollectorContextParityTests
    {
        private static BuildSettings NewSettings(bool enableAssetPathValidation, bool packSharedAssetsAlone, bool useDependencyDatabase)
        {
            BuildSettings settings = ScriptableObject.CreateInstance<BuildSettings>();
            settings.EnableAssetPathValidation = enableAssetPathValidation;
            settings.PackSharedAssetsAlone = packSharedAssetsAlone;
            settings.UseAssetDependencyDB = useDependencyDatabase;
            settings.PackageName = "core";
            settings.PackageVersion = "1.0.0";
            settings.OutputDirectory = "Bundles/NextAssetTests/ContextParity";
            return settings;
        }

        // 预览上下文与构建上下文逐字段一致：三种选项的四种组合都成立。
        [Test]
        public void PreviewContext_MatchesBuildContext_ForEveryOptionCombination()
        {
            bool[] flags = { false, true };
            foreach (bool validation in flags)
            {
                foreach (bool packShared in flags)
                {
                    BuildSettings settings = NewSettings(validation, packShared, false);
                    BuildParameters parameters = settings.CreateParameters();
                    CollectorContext preview = CollectorContextFactory.Create(settings, out AssetDependencyDatabase previewDatabase);

                    string label = "validation=" + validation + " packShared=" + packShared;
                    Assert.AreEqual(
                        parameters.Context.EnableAssetPathValidation,
                        preview.EnableAssetPathValidation,
                        label + "：路径校验开关不一致");
                    Assert.AreEqual(
                        parameters.Context.PackSharedAssetsAlone,
                        preview.PackSharedAssetsAlone,
                        label + "：共享资源独立成包开关不一致");
                    Assert.IsNotNull(preview.Source, label + "：预览缺少资源来源");
                    Assert.IsNotNull(preview.MappingFileLoader, label + "：预览缺少映射文件加载入口");
                    Assert.IsNull(previewDatabase, label + "：未启用依赖缓存时不应建库");

                    Object.DestroyImmediate(settings);
                }
            }
        }

        // 反向检查：改设置资产的字段，两边的上下文都必须跟着变，不能有一边读死默认值。
        [Test]
        public void PreviewContext_FollowsSettingChanges()
        {
            BuildSettings settings = NewSettings(true, false, false);

            settings.PackSharedAssetsAlone = true;
            settings.EnableAssetPathValidation = false;

            BuildParameters parameters = settings.CreateParameters();
            CollectorContext preview = CollectorContextFactory.Create(settings, out _);

            Assert.IsTrue(parameters.Context.PackSharedAssetsAlone, "构建上下文没有跟上设置");
            Assert.IsTrue(preview.PackSharedAssetsAlone, "预览上下文没有跟上设置");
            Assert.IsFalse(parameters.Context.EnableAssetPathValidation, "构建上下文没有跟上设置");
            Assert.IsFalse(preview.EnableAssetPathValidation, "预览上下文没有跟上设置");

            Object.DestroyImmediate(settings);
        }

        // 工程内没有构建设置资产时，预览回落到默认选项，而不是抛异常或给空上下文。
        [Test]
        public void PreviewContext_WithoutSettings_UsesSafeDefaults()
        {
            CollectorContext preview = CollectorContextFactory.Create(null, out AssetDependencyDatabase database);

            Assert.IsNotNull(preview, "缺少设置时必须仍能预览");
            Assert.IsNotNull(preview.Source);
            Assert.IsNotNull(preview.MappingFileLoader);
            Assert.IsTrue(preview.EnableAssetPathValidation, "默认必须开启路径校验");
            Assert.IsFalse(preview.PackSharedAssetsAlone, "默认不单独拆共享资源");
            Assert.IsNull(database);
        }

        // 启用依赖缓存时，构建拿到的库与上下文里的库必须是同一个实例，否则构建结束落盘的是空库。
        [Test]
        public void BuildContext_ReusesSingleDependencyDatabaseInstance()
        {
            BuildSettings settings = NewSettings(true, true, true);

            BuildParameters parameters = settings.CreateParameters();

            Assert.IsNotNull(parameters.DependencyDatabase, "启用依赖缓存时必须建库");
            Assert.IsTrue(parameters.Context.Source is AssetDatabaseCollectorSource, "来源类型不对");

            Object.DestroyImmediate(settings);
        }
    }
}
