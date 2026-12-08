using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.EditorBridge;
using NextAsset.Manifest;
using NextAsset.Utility;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NextAsset.BuildToolchain.Tests
{
    [TestFixture]
    public sealed class BuildPipelineTests
    {
        [Test]
        public void ManifestWriter_RejectsUnmanagedDirectoryBeforeWriting()
        {
            Assert.Throws<InvalidOperationException>(() => new AssetBundlePayloadWriter(BuildTarget.StandaloneOSX,
                EBundleCompression.LZ4).WriteAll(new CollectedBundle[0], Path.Combine(BuildPaths.ProjectRoot, "docs")));
        }

        [Test]
        public void BuildPaths_RejectsUnmanagedAndEscapingNames()
        {
            Assert.IsFalse(BuildPaths.IsSafeToClean(Path.Combine(BuildPaths.ProjectRoot, "docs")));
            Assert.Throws<ArgumentException>(() => BuildPaths.GetPackageOutputDirectory(
                Path.Combine(BuildPaths.ProjectRoot, "Bundles", "test"), "../docs"));
            Assert.Throws<ArgumentException>(() => BuildPaths.GetDefaultOutputDirectory(BuildTarget.StandaloneOSX, "../docs"));
        }

        private static CollectorConfig NewConfig(params CollectGroup[] groups)
        {
            CollectorConfig config = ScriptableObject.CreateInstance<CollectorConfig>();
            for (int i = 0; i < groups.Length; i++)
            {
                config.AddGroup(groups[i]);
            }

            return config;
        }

        private static CollectGroup Group(string name, string collectPath, EBundlePackStrategy strategy = EBundlePackStrategy.PerAsset)
        {
            return new CollectGroup
            {
                Name = name,
                CollectPath = collectPath,
                PackStrategy = strategy,
                Tags = new[] { "base" },
            };
        }

        private static CollectorContext Context(ICollectorAssetSource source)
        {
            return new CollectorContext { Source = source };
        }

        private static string NewTempDir()
        {
            string directory = Path.Combine(BuildPaths.ProjectRoot, "Bundles", "NextAssetTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }

        private static BuildParameters Parameters(
            CollectorConfig config,
            ICollectorAssetSource source,
            string outputDirectory,
            string cacheDirectory = null,
            string packageName = "core")
        {
            return new BuildParameters
            {
                Config = config,
                Context = Context(source),
                PackageName = packageName,
                PackageVersion = "1.0.0",
                OutputDirectory = outputDirectory,
                BuildTarget = BuildTarget.StandaloneOSX,
                Compression = EBundleCompression.LZ4,
                CleanOutput = true,
                BundledCopyOption = EBundledCopyOption.None,
                SimulateCacheDirectory = cacheDirectory ?? Path.Combine(NewTempDir(), "simulate"),
            };
        }

        // 未知管线必须判失败，而不是静默回落到默认管线。
        [Test]
        public void BuildRunner_RejectsUnknownPipeline()
        {
            var source = new TestAssetSource().Add("Assets/A/a.png");
            BuildParameters parameters = Parameters(NewConfig(Group("a", "Assets/A")), source, NewTempDir());

            BuildResult result = BuildRunner.Run(parameters, "NoSuchPipeline");

            Assert.IsFalse(result.Success);
            StringAssert.Contains("NoSuchPipeline", result.ErrorMessage);
        }

        // 批式契约：一次构建只调用一次写入口，桩也按整批返回。
        [Test]
        public void BuildPipelineRunner_WritesWholeBatchInOneCall()
        {
            var source = new TestAssetSource()
                .Add("Assets/A/a.png")
                .Add("Assets/A/b.png");
            CollectResult collect = CollectorRunner.Run(
                NewConfig(Group("a", "Assets/A")), Context(source));
            Assert.IsTrue(collect.Success, collect.ErrorMessage);

            var writer = new StubBundleWriter();
            BuildOutput build = new BuildPipelineRunner().Run(collect, NewTempDir(), writer);

            Assert.IsTrue(build.Success, build.ErrorMessage);
            Assert.AreEqual(1, writer.CallCount, "整批打包只允许一次写入口调用");
            Assert.AreEqual(2, writer.WriteCount);
            Assert.AreEqual(2, build.Bundles.Count);
        }

        // 产物与包必须一一对应：数量不符时在写清单前失败。
        [Test]
        public void BuildPipelineRunner_RejectsArtifactCountMismatch()
        {
            var source = new TestAssetSource().Add("Assets/A/a.png");
            CollectResult collect = CollectorRunner.Run(
                NewConfig(Group("a", "Assets/A")), Context(source));

            BuildOutput build = new BuildPipelineRunner().Run(collect, NewTempDir(), new ShortBundleWriter());

            Assert.IsFalse(build.Success);
            StringAssert.Contains("数量", build.ErrorMessage);
        }

        // 编辑器模拟清单必须保留场景工程路径，其余资源用包内文件名；真机清单两者都用文件名。
        [Test]
        public void EditorSimulationManifest_KeepsSceneProjectPath()
        {
            var source = new TestAssetSource()
                .Add("Assets/Scenes/main.unity")
                .Add("Assets/UI/button.png");
            CollectResult collect = CollectorRunner.Run(
                NewConfig(Group("all", "Assets/Scenes", EBundlePackStrategy.WholeFolder),
                    Group("ui", "Assets/UI", EBundlePackStrategy.WholeFolder)),
                Context(source));
            Assert.IsTrue(collect.Success, collect.ErrorMessage);

            PackageManifest simulate = ManifestWriter.BuildEditorSimulationManifest(collect, "core", "1.0.0");
            Assert.IsTrue(simulate.TryGetAsset("assets/scenes/main", out AssetEntry scene));
            Assert.AreEqual("Assets/Scenes/main.unity", scene.AssetName, "场景加载名必须是工程路径");
            Assert.IsTrue(simulate.TryGetAsset("assets/ui/button", out AssetEntry button));
            Assert.AreEqual("button.png", button.AssetName);

            BuildOutput build = new BuildPipelineRunner().Run(collect, NewTempDir(), new StubBundleWriter());
            Assert.IsTrue(build.Success, build.ErrorMessage);
            PackageManifest runtime = ManifestWriter.BuildManifest(collect, build, "core", "1.0.0");
            Assert.IsTrue(runtime.TryGetAsset("assets/scenes/main", out AssetEntry runtimeScene));
            Assert.AreEqual("main.unity", runtimeScene.AssetName, "真机清单不得携带工程路径");
        }

        // 模拟管线：写出时间戳缓存，第二次构建命中缓存，且模拟清单给出完整寻址键→工程路径映射。
        [Test]
        public void EditorSimulatePipeline_WritesCacheAndAddressMap()
        {
            var source = new TestAssetSource()
                .Add("Assets/A/a.png", 10L, "Assets/Shared/s.mat")
                .Add("Assets/Scenes/main.unity", 10L)
                .Add("Assets/Shared/s.mat", 20L);
            string cacheDirectory = Path.Combine(NewTempDir(), "simulate");
            BuildParameters parameters = Parameters(
                NewConfig(
                    Group("a", "Assets/A", EBundlePackStrategy.WholeFolder),
                    Group("scene", "Assets/Scenes", EBundlePackStrategy.WholeFolder)),
                source,
                string.Empty,
                cacheDirectory);

            BuildResult result = BuildRunner.Run(parameters, BuildPipelineCatalog.EditorSimulateName);

            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.IsNotNull(result.Manifest);
            Assert.IsNotNull(result.SimulateManifest);
            string cacheFile = Path.Combine(cacheDirectory, SimulateManifestCacheFormat.GetFileName("core"));
            Assert.IsTrue(File.Exists(cacheFile), cacheFile);

            foreach (KeyValuePair<string, string> pair in result.Collect.AddressByPath)
            {
                Assert.IsTrue(
                    result.SimulateManifest.ProjectPathsByAddress.TryGetValue(pair.Value, out string projectPath),
                    "模拟清单缺少寻址键: " + pair.Value);
                Assert.AreEqual(pair.Key, projectPath);
            }

            BuildResult second = BuildRunner.Run(parameters, BuildPipelineCatalog.EditorSimulateName);
            Assert.IsTrue(second.Success, second.ErrorMessage);
            StringAssert.Contains("命中缓存", second.Stages[1].Note);
        }

        // 收集失败时必须保留上一次构建输出：清空发生在收集成功之后。
        [Test]
        public void AssetBundlePipeline_CollectFailure_KeepsPreviousOutput()
        {
            string outputDirectory = NewTempDir();
            string sentinel = Path.Combine(outputDirectory, "previous.build");
            File.WriteAllText(sentinel, "keep");

            var source = new TestAssetSource().Add("Assets/Other/x.png");
            BuildParameters parameters = Parameters(NewConfig(Group("empty", "Assets/Missing")), source, outputDirectory);

            BuildResult result = BuildRunner.Run(parameters, BuildPipelineCatalog.AssetBundleName);

            Assert.IsFalse(result.Success);
            Assert.IsTrue(File.Exists(sentinel), "收集失败时不得清空上一次构建输出");
        }

        // 真机管线有两条：内置 AssetBundle 与可脚本化构建管线，二者都必须能按名字创建。
        [Test]
        public void BuildPipelineCatalog_CreatesBothRuntimePipelines()
        {
            foreach (string name in new[] { BuildPipelineCatalog.AssetBundleName, BuildPipelineCatalog.ScriptableBundleName })
            {
                CollectionAssert.Contains(BuildPipelineCatalog.Names, name);
                IBuildPipeline pipeline = BuildPipelineCatalog.Create(name);
                Assert.IsNotNull(pipeline, "管线清单里有名字但创建失败: " + name);
                Assert.AreEqual(name, pipeline.Name);
            }
        }

        // 默认管线是 SBP：新建构建设置、以及窗口按名字索引失败回落 0 时，都必须落在它上面。
        [Test]
        public void BuildPipelineCatalog_DefaultsToScriptableBundle()
        {
            Assert.AreEqual(BuildPipelineCatalog.ScriptableBundleName, BuildPipelineCatalog.DefaultName);
            Assert.AreEqual(BuildPipelineCatalog.DefaultName, BuildPipelineCatalog.Names[0], "默认管线必须排在第一位，窗口索引找不到名字时回落到 0");

            var settings = ScriptableObject.CreateInstance<BuildSettings>();
            try
            {
                Assert.AreEqual(BuildPipelineCatalog.ScriptableBundleName, settings.PipelineName, "新建构建设置的管线默认值");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        // 引擎会按自身规则补出计划外的包（例如内置着色器单包）：只比对产物会漏掉这一类，必须比对引擎自报集合。
        [Test]
        public void AssetBundlePipeline_RejectsEngineBundleOutsidePlan()
        {
            var source = new TestAssetSource().Add("Assets/A/a.png");
            CollectorConfig config = NewConfig(Group("a", "Assets/A", EBundlePackStrategy.WholeFolder));
            CollectResult collect = CollectorRunner.Run(config, Context(source));
            Assert.IsTrue(collect.Success, collect.ErrorMessage);

            var engineNames = new List<string>();
            for (int i = 0; i < collect.Bundles.Count; i++)
            {
                engineNames.Add(collect.Bundles[i].BundleName);
            }

            engineNames.Add("builtin_shaders");
            var writer = new StubBundleWriter { EngineBundleNamesOverride = engineNames };
            var pipeline = new AssetBundleBuildPipeline(BuildPipelineCatalog.AssetBundleName, _ => writer);

            BuildResult result = pipeline.Run(Parameters(config, source, NewTempDir()), null);

            Assert.IsFalse(result.Success, "引擎多产出计划外的包时必须判失败");
            StringAssert.Contains("builtin_shaders", result.ErrorMessage);
        }

        // 报告：字段、包/资源条目与冗余条目可从 JSON 回读，资源工程路径只出现在报告里。
        [Test]
        public void BuildReport_RoundTrips()
        {
            var source = new TestAssetSource()
                .Add("Assets/A/a.png", 10L, "Assets/Shared/s.mat")
                .Add("Assets/B/b.png", 20L, "Assets/Shared/s.mat")
                .Add("Assets/Shared/s.mat", 30L);
            CollectorConfig config = NewConfig(
                Group("a", "Assets/A", EBundlePackStrategy.WholeFolder),
                Group("b", "Assets/B", EBundlePackStrategy.WholeFolder));
            CollectResult collect = CollectorRunner.Run(config, Context(source));
            Assert.IsTrue(collect.Success, collect.ErrorMessage);

            string outputDirectory = NewTempDir();
            BuildOutput build = new BuildPipelineRunner().Run(collect, outputDirectory, new StubBundleWriter());
            Assert.IsTrue(build.Success, build.ErrorMessage);

            BuildParameters parameters = Parameters(config, source, outputDirectory);
            var result = new BuildResult { Collect = collect, OutputDirectory = outputDirectory };
            result.Bundles.AddRange(build.Bundles);
            result.AddStage("收集", null, "测试");

            BuildReport report = BuildReport.Create(parameters, BuildPipelineCatalog.AssetBundleName, result);
            string path = Path.Combine(
                outputDirectory, PackageFileNaming.GetBuildReportFileName("core", "1.0.0"));
            BuildReport.Write(path, report);

            Assert.IsTrue(BuildReport.TryRead(path, out BuildReport loaded, out string error), error);
            Assert.AreEqual(report.BundleCount, loaded.BundleCount);
            Assert.AreEqual(report.AssetCount, loaded.AssetCount);
            Assert.AreEqual(report.TotalBundleBytes, loaded.TotalBundleBytes);
            Assert.AreEqual("core", loaded.PackageName);
            Assert.AreEqual("1.0.0", loaded.PackageVersion);
            CollectionAssert.AreEquivalent(
                new[] { "Assets/A/a.png", "Assets/B/b.png", "Assets/Shared/s.mat" },
                loaded.Assets.ConvertAll(asset => asset.ProjectPath).ToArray());
            StringAssert.Contains("Assets/Shared/s.mat", File.ReadAllText(path));
            Assert.IsNotEmpty(loaded.Redundancies, "共享依赖必须进入冗余条目");
        }

        // 清理安全边界：工程根、Assets 与受保护目录一律拒绝，构建目录与内置包目录允许。
        [Test]
        public void BuildPaths_RejectsProtectedDirectories()
        {
            string root = BuildPaths.ProjectRoot;

            Assert.IsFalse(BuildPaths.IsSafeToClean(root));
            Assert.IsFalse(BuildPaths.IsSafeToClean(Path.Combine(root, "Assets")));
            Assert.IsFalse(BuildPaths.IsSafeToClean(Path.Combine(root, "Library")));
            Assert.IsFalse(BuildPaths.IsSafeToClean(Path.Combine(root, "Assets", "StreamingAssets", "NextAsset")));
            Assert.IsFalse(BuildPaths.IsSafeToClean(Path.Combine(Path.GetTempPath(), "nextasset-outside")));
            Assert.IsTrue(BuildPaths.IsSafeToClean(Path.Combine(root, "Bundles", "iOS", "core")));
            Assert.IsTrue(BuildPaths.IsSafeToClean(Path.Combine(root, "Assets", "StreamingAssets", "NextAsset", "core")));
        }

        // 清理入口：删除输出、内置目录与模拟缓存，返回被删除的工程相对路径。
        [Test]
        public void Clean_RemovesOutputAndSimulateCache()
        {
            string packageName = "nextasset-clean-" + Guid.NewGuid().ToString("N");
            string outputDirectory = Path.Combine(BuildPaths.ProjectRoot, "Bundles", "Test", packageName);
            Directory.CreateDirectory(outputDirectory);
            File.WriteAllText(Path.Combine(outputDirectory, "bundle"), "x");

            string cacheDirectory = NewTempDir();
            string cacheFile = Path.Combine(cacheDirectory, SimulateManifestCacheFormat.GetFileName(packageName));
            File.WriteAllText(cacheFile, "x");

            BuildParameters parameters = Parameters(
                NewConfig(Group("a", "Assets/A", EBundlePackStrategy.WholeFolder)),
                new TestAssetSource().Add("Assets/A/a.png"),
                outputDirectory,
                cacheDirectory,
                packageName);

            List<string> removed = BuildRunner.Clean(parameters);

            Assert.IsFalse(Directory.Exists(outputDirectory));
            Assert.IsFalse(File.Exists(cacheFile));
            CollectionAssert.Contains(removed, "Bundles/Test/" + packageName);
        }

        // 显式映射文件：读取路径=寻址键；缺失返回 null；内容非法直接报错，避免静默半份映射。
        [Test]
        public void MappingFile_ReadsAndRejectsMalformedContent()
        {
            string directory = NewTempDir();
            string filePath = Path.Combine(directory, "address-map.txt");
            File.WriteAllText(
                filePath,
                "# comment\nAssets/A/a.png=ui/a\n\nAssets/B/b.png = ui/b\n");

            IReadOnlyDictionary<string, string> map = CollectorMappingFile.Load(directory, filePath);
            Assert.AreEqual(2, map.Count);
            Assert.AreEqual("ui/a", map["Assets/A/a.png"]);
            Assert.AreEqual("ui/b", map["Assets/B/b.png"]);
            Assert.IsNull(CollectorMappingFile.Load(directory, Path.Combine(directory, "missing.txt")));

            File.WriteAllText(filePath, "broken-line");
            Assert.Throws<InvalidDataException>(() => CollectorMappingFile.Load(directory, filePath));
        }

        // 回归：脚本与程序集不是可打包资源，依赖闭包里出现 .cs 会让整批 AssetBundle 构建被拒绝。
        [Test]
        public void AssetDatabaseSource_ExcludesScriptsFromClosure()
        {
            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Samples" });
            if (guids.Length == 0)
            {
                Assert.Ignore("工程内没有样例预制体，跳过脚本依赖回归");
            }

            string prefabPath = AssetDatabase.GUIDToAssetPath(guids[0]);
            var source = new AssetDatabaseCollectorSource(BuildPaths.ProjectRoot);
            IReadOnlyList<string> dependencies = source.GetDependencies(prefabPath);

            Assert.IsNotEmpty(dependencies, "预制体应当有可打包依赖: " + prefabPath);
            for (int i = 0; i < dependencies.Count; i++)
            {
                Assert.IsFalse(
                    dependencies[i].EndsWith(".cs", StringComparison.OrdinalIgnoreCase),
                    "脚本不得进入依赖闭包: " + dependencies[i]);
                Assert.IsTrue(CollectorAssetFilter.IsPackableAsset(dependencies[i]), dependencies[i]);
            }

            DependencyClosure closure = DependencyCollector.Expand(source, new[] { prefabPath });
            Assert.IsTrue(closure.Success, string.Join(",", closure.Cycle));
            Assert.IsNotEmpty(closure.Assets);
            for (int i = 0; i < closure.Assets.Count; i++)
            {
                Assert.IsFalse(
                    closure.Assets[i].EndsWith(".cs", StringComparison.OrdinalIgnoreCase),
                    "脚本不得进入收集闭包: " + closure.Assets[i]);
            }
        }

        // 场景与普通资源不能混在一个包里：混合时场景被拆到「<包名>_scenes」，其余资源保留原名。
        [Test]
        public void MixedSceneAndAssets_AreSplitIntoSeparateBundles()
        {
            var source = new TestAssetSource()
                .Add("Assets/Scenes/main.unity", 10L, "Assets/Scenes/ref.mat")
                .Add("Assets/Scenes/ref.mat", 10L);

            CollectResult collect = CollectorRunner.Run(
                NewConfig(Group("scene", "Assets/Scenes", EBundlePackStrategy.WholeFolder)),
                Context(source));
            Assert.IsTrue(collect.Success, collect.ErrorMessage);
            Assert.AreEqual(2, collect.Bundles.Count);

            CollectedBundle assets = null;
            CollectedBundle scenes = null;
            for (int i = 0; i < collect.Bundles.Count; i++)
            {
                if (collect.Bundles[i].BundleName == "scene")
                {
                    assets = collect.Bundles[i];
                }
                else if (collect.Bundles[i].BundleName == "scene_scenes")
                {
                    scenes = collect.Bundles[i];
                }
            }

            Assert.IsNotNull(assets, "普通资源保留原包名");
            Assert.IsNotNull(scenes, "场景进入独立包");
            CollectionAssert.AreEqual(new[] { "Assets/Scenes/ref.mat" }, assets.AssetPaths);
            CollectionAssert.AreEqual(new[] { "Assets/Scenes/main.unity" }, scenes.AssetPaths);
        }

        // 纯场景组不受拆分影响。
        [Test]
        public void SceneOnlyGroup_KeepsOriginalBundleName()
        {
            var source = new TestAssetSource().Add("Assets/Scenes/main.unity");
            CollectResult collect = CollectorRunner.Run(
                NewConfig(Group("scene", "Assets/Scenes", EBundlePackStrategy.WholeFolder)),
                Context(source));

            Assert.IsTrue(collect.Success, collect.ErrorMessage);
            Assert.AreEqual(1, collect.Bundles.Count);
            Assert.AreEqual("scene", collect.Bundles[0].BundleName);
        }

        // 共享资源必须只归属一个包，被依赖方通过依赖包下标解析——否则 Unity 拒绝整批构建。
        [Test]
        public void SharedAsset_IsOwnedByOneBundleAndReferencedByDependencyIndex()
        {
            var source = new TestAssetSource()
                .Add("Assets/A/a.png", 10L, "Assets/Shared/s.mat")
                .Add("Assets/B/b.png", 10L, "Assets/Shared/s.mat")
                .Add("Assets/Shared/s.mat", 20L);

            CollectResult collect = CollectorRunner.Run(
                NewConfig(
                    Group("a", "Assets/A", EBundlePackStrategy.WholeFolder),
                    Group("b", "Assets/B", EBundlePackStrategy.WholeFolder)),
                Context(source));
            Assert.IsTrue(collect.Success, collect.ErrorMessage);
            CollectionAssert.Contains(collect.SharedAssets, "Assets/Shared/s.mat");

            int owners = 0;
            for (int i = 0; i < collect.Bundles.Count; i++)
            {
                if (collect.Bundles[i].AssetPaths.Contains("Assets/Shared/s.mat"))
                {
                    owners++;
                }
            }

            Assert.AreEqual(1, owners, "同一资源只能出现在一个包里");

            BuildOutput build = new BuildPipelineRunner().Run(collect, NewTempDir(), new StubBundleWriter());
            Assert.IsTrue(build.Success, build.ErrorMessage);
            PackageManifest manifest = ManifestWriter.BuildManifest(collect, build, "core", "1.0.0");

            Assert.IsTrue(manifest.TryGetAsset("assets/b/b", out AssetEntry b));
            Assert.IsTrue(manifest.TryGetAsset("assets/shared/s.mat", out AssetEntry shared));
            Assert.AreNotEqual(b.BundleIndex, shared.BundleIndex, "共享资源只归属先序包，另一个包通过依赖下标引用它");
            CollectionAssert.Contains(b.DependencyBundleIndices, shared.BundleIndex);
            Assert.AreEqual(
                -1,
                b.DependencyBundleIndices.IndexOf(b.BundleIndex),
                "依赖下标不得包含自身所在包");

            Assert.IsTrue(manifest.TryGetAsset("assets/a/a", out AssetEntry a));
            Assert.AreEqual(
                -1,
                a.DependencyBundleIndices.IndexOf(a.BundleIndex),
                "同包依赖不得登记成跨包依赖");
        }

        // 依赖闭包清空后不再留下空包：空包会产出零长度包体。
        [Test]
        public void BundlesEmptiedByConsolidation_AreRemoved()
        {
            var source = new TestAssetSource()
                .Add("Assets/A/shared.mat", 10L)
                .Add("Assets/B/a.png", 10L, "Assets/A/shared.mat");

            CollectResult collect = CollectorRunner.Run(
                NewConfig(
                    // 每资源一包：B 组的闭包含 A 组根资源，A 组自己的包不会被清空；这里验证不会出现重复归属。
                    Group("a", "Assets/A", EBundlePackStrategy.WholeFolder),
                    Group("b", "Assets/B", EBundlePackStrategy.WholeFolder)),
                Context(source));
            Assert.IsTrue(collect.Success, collect.ErrorMessage);
            for (int i = 0; i < collect.Bundles.Count; i++)
            {
                Assert.IsNotEmpty(collect.Bundles[i].AssetPaths, "不得保留空包: " + collect.Bundles[i].BundleName);
            }
        }

        // 扩展名判定：脚本、程序集、着色器片段、无扩展名与隐藏文件都不是可打包资源。
        [Test]
        public void CollectorAssetFilter_RejectsNonPackableExtensions()
        {
            Assert.IsTrue(CollectorAssetFilter.IsIgnoredExtension("Assets/A/Foo.cs"));
            Assert.IsTrue(CollectorAssetFilter.IsIgnoredExtension("Assets/A/Foo.dll"));
            Assert.IsTrue(CollectorAssetFilter.IsIgnoredExtension("Assets/A/Foo.cginc"));
            Assert.IsTrue(CollectorAssetFilter.IsIgnoredExtension("Assets/A/README"));
            Assert.IsTrue(CollectorAssetFilter.IsIgnoredExtension("Assets/A/.hidden"));
            Assert.IsFalse(CollectorAssetFilter.IsIgnoredExtension("Assets/A/Foo.prefab"));
            Assert.IsFalse(CollectorAssetFilter.IsIgnoredExtension("Assets/A/Foo.png"));
            Assert.IsFalse(CollectorAssetFilter.IsPackableAsset("Assets/A/Foo.cs"));
            Assert.IsFalse(CollectorAssetFilter.IsPackableAsset("Library/Foo.png"));
        }

        // 命名样式必须与 YooAsset 的 EFileNameStyle 同算法：哈希名、包名、包名+哈希（哈希插在扩展名前）。
        [Test]
        public void BundleFileNaming_MatchesYooAssetStyles()
        {
            Assert.AreEqual("abcdef0123456789abcdef0123456789", BundleFileNaming.GetFileName(
                EFileNameStyle.HashName, "ui/panel", "abcdef0123456789abcdef0123456789"));
            // 哈希名保留原扩展名：内容哈希取代文件名，扩展名仍告诉引擎这是 AssetBundle。
            Assert.AreEqual("abc.bundle", BundleFileNaming.GetFileName(
                EFileNameStyle.HashName, "panel.bundle", "abc"));
            Assert.AreEqual("package/panel", BundleFileNaming.GetFileName(
                EFileNameStyle.BundleName, "package/panel", "abc"));
            Assert.AreEqual("panel_abc.bundle", BundleFileNaming.GetFileName(
                EFileNameStyle.BundleName_HashName, "panel.bundle", "abc"));
            Assert.AreEqual("panel_abc", BundleFileNaming.GetFileName(
                EFileNameStyle.BundleName_HashName, "panel", "abc"));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => BundleFileNaming.GetFileName((EFileNameStyle)9, "panel", "abc"));
        }

        // 包级产物名一律带包名前缀，命名与 YooAsset 的 YooAssetConfiguration 一致。
        [Test]
        public void PackageFileNaming_PrefixesEveryArtifact()
        {
            Assert.AreEqual("core_1.0.0.bytes", PackageFileNaming.GetManifestBinaryFileName("core", "1.0.0"));
            Assert.AreEqual("core_1.0.0.json", PackageFileNaming.GetManifestJsonFileName("core", "1.0.0"));
            Assert.AreEqual("core_1.0.0.hash", PackageFileNaming.GetPackageHashFileName("core", "1.0.0"));
            Assert.AreEqual("core.version", PackageFileNaming.GetPackageVersionFileName("core"));
            Assert.AreEqual("core_1.0.0.report", PackageFileNaming.GetBuildReportFileName("core", "1.0.0"));
            Assert.AreEqual("core_1.0.0.simulate.bytes", PackageFileNaming.GetSimulateManifestFileName("core", "1.0.0"));
        }

        // 目录结构：包根下分中间产物目录与版本交付目录。
        [Test]
        public void BuildPaths_SeparatePipelineAndPackageDirectories()
        {
            string root = Path.Combine(BuildPaths.ProjectRoot, "Bundles", "iOS", "core");
            Assert.AreEqual(Path.Combine(root, BuildPaths.PipelineOutputFolderName), BuildPaths.GetPipelineOutputDirectory(root));
            Assert.AreEqual(Path.Combine(root, "1.0.0"), BuildPaths.GetPackageOutputDirectory(root, "1.0.0"));
            Assert.Throws<ArgumentException>(() => BuildPaths.GetPackageOutputDirectory(root, string.Empty));
        }

        // 清单 JSON 与二进制同源同字段：字段值逐项相等，且派生出的物理文件名符合命名样式。
        [Test]
        public void ManifestJson_MatchesBinaryManifest()
        {
            var source = new TestAssetSource()
                .Add("Assets/A/a.png")
                .Add("Assets/B/b.png");
            CollectResult collect = CollectorRunner.Run(
                NewConfig(Group("a", "Assets/A", EBundlePackStrategy.WholeFolder)),
                Context(source));
            Assert.IsTrue(collect.Success, collect.ErrorMessage);

            BuildOutput build = new BuildPipelineRunner().Run(collect, NewTempDir(), new StubBundleWriter());
            Assert.IsTrue(build.Success, build.ErrorMessage);
            PackageManifest manifest = ManifestWriter.BuildManifest(
                collect, build, "core", "1.0.0", EFileNameStyle.BundleName_HashName);

            string json = ManifestJsonSerializer.ToJson(manifest);
            Assert.IsTrue(ManifestJsonSerializer.TryParse(json, out ManifestJson parsed, out string error), error);
            Assert.AreEqual(manifest.FormatVersion, parsed.FormatVersion);
            Assert.AreEqual(manifest.PackageName, parsed.PackageName);
            Assert.AreEqual(manifest.PackageVersion, parsed.PackageVersion);
            Assert.AreEqual("BundleName_HashName", parsed.OutputNameStyle);
            Assert.AreEqual(manifest.Assets.Count, parsed.Assets.Length);
            Assert.AreEqual(manifest.Bundles.Count, parsed.Bundles.Length);
            for (int i = 0; i < manifest.Bundles.Count; i++)
            {
                Assert.AreEqual(manifest.Bundles[i].BundleName, parsed.Bundles[i].BundleName);
                Assert.AreEqual(manifest.Bundles[i].FileHash, parsed.Bundles[i].FileHash);
                Assert.AreEqual(manifest.Bundles[i].FileCrc, parsed.Bundles[i].FileCrc);
                Assert.AreEqual(manifest.Bundles[i].FileSize, parsed.Bundles[i].FileSize);
                Assert.AreEqual(
                    BundleFileNaming.GetFileName(
                        EFileNameStyle.BundleName_HashName,
                        manifest.Bundles[i].BundleName,
                        manifest.Bundles[i].FileHash),
                    parsed.Bundles[i].FileName);
            }
        }

        // v1 清单没有命名样式与 CRC32 字段：读取时按包名命名与 0 补齐，不得报错。
        [Test]
        public void ManifestDeserializer_ReadsLegacyV1()
        {
            var manifest = new PackageManifest(
                PackageManifest.MinSupportedFormatVersion,
                "core",
                "1.0.0",
                new[] { new AssetEntry("a", 0, "a.png", Array.Empty<int>()) },
                new[] { new BundleEntry("a", "hash", 12L, new[] { "a" }, Array.Empty<string>()) });
            byte[] v1 = WriteLegacyV1Bytes(manifest);

            Assert.IsTrue(
                ManifestDeserializer.TryRead(v1, ManifestReadOptions.Default, out PackageManifest loaded, out string error),
                error);
            Assert.AreEqual(1, loaded.FormatVersion);
            Assert.AreEqual(EFileNameStyle.BundleName, loaded.OutputNameStyle);
            Assert.AreEqual(0u, loaded.Bundles[0].FileCrc);
            Assert.AreEqual("hash", loaded.Bundles[0].FileHash);
            Assert.AreEqual(12L, loaded.Bundles[0].FileSize);
        }

        private static byte[] WriteLegacyV1Bytes(PackageManifest manifest)
        {
            var writer = new BufferWriter();
            writer.WriteInt32(1);
            writer.WriteString(manifest.PackageName);
            writer.WriteString(manifest.PackageVersion);
            writer.WriteInt32(manifest.Assets.Count);
            for (int i = 0; i < manifest.Assets.Count; i++)
            {
                AssetEntry asset = manifest.Assets[i];
                writer.WriteString(asset.Address);
                writer.WriteInt32(asset.BundleIndex);
                writer.WriteString(asset.AssetName);
                writer.WriteInt32(asset.DependencyBundleIndices.Count);
                foreach (int index in asset.DependencyBundleIndices) writer.WriteInt32(index);
            }

            writer.WriteInt32(manifest.Bundles.Count);
            for (int i = 0; i < manifest.Bundles.Count; i++)
            {
                BundleEntry bundle = manifest.Bundles[i];
                writer.WriteString(bundle.BundleName);
                writer.WriteString(bundle.FileHash);
                writer.WriteInt64(bundle.FileSize);
                writer.WriteInt32(0);
                writer.WriteInt32(0);
            }

            return IntegrityCheck.Wrap(writer.ToArray());
        }

        // 多收集包：按包名只收集该包的组，包与包之间互不串味。
        [Test]
        public void CollectorPackages_CollectOnlySelectedPackage()
        {
            CollectorConfig config = NewConfig(Group("a", "Assets/A", EBundlePackStrategy.WholeFolder));
            CollectorPackage second = config.AddPackage("dlc");
            Assert.IsNotNull(second);
            config.AddGroup(second, Group("b", "Assets/B", EBundlePackStrategy.WholeFolder));
            Assert.AreEqual(2, config.Packages.Count);
            Assert.IsNull(config.AddPackage("dlc"), "重名包必须拒绝");

            var source = new TestAssetSource()
                .Add("Assets/A/a.png")
                .Add("Assets/B/b.png");
            CollectResult core = CollectorRunner.Run(config, Context(source), "core");
            Assert.IsTrue(core.Success, core.ErrorMessage);
            CollectionAssert.AreEqual(new[] { "Assets/A/a.png" }, core.Assets);

            CollectResult dlc = CollectorRunner.Run(config, Context(source), "dlc");
            Assert.IsTrue(dlc.Success, dlc.ErrorMessage);
            CollectionAssert.AreEqual(new[] { "Assets/B/b.png" }, dlc.Assets);

            CollectResult missing = CollectorRunner.Run(config, Context(source), "nope");
            Assert.IsFalse(missing.Success);
            StringAssert.Contains("nope", missing.ErrorMessage);
        }

        // 组标签必须传染到依赖包：否则「按标签拷贝首包」会漏掉被依赖的共享包。
        [Test]
        public void GroupTags_PropagateToDependencyBundles()
        {
            var source = new TestAssetSource()
                .Add("Assets/A/a.png", 10L, "Assets/Shared/s.mat")
                .Add("Assets/Shared/s.mat", 20L);
            CollectGroup group = Group("a", "Assets/A", EBundlePackStrategy.WholeFolder);
            group.Tags = new[] { "first" };
            CollectResult collect = CollectorRunner.Run(NewConfig(group), Context(source));

            Assert.IsTrue(collect.Success, collect.ErrorMessage);
            for (int i = 0; i < collect.Bundles.Count; i++)
            {
                CollectionAssert.Contains(collect.Bundles[i].Tags, "first", collect.Bundles[i].BundleName);
            }
        }

        // 首包拷贝五档：None 不拷贝、按标签只挑命中包、Clear 档先清空。
        [Test]
        public void BundledCopyOptions_ParseAndMatchTags()
        {
            Assert.IsTrue(BundledCopyOptions.ShouldClear(EBundledCopyOption.ClearAndCopyByTags));
            Assert.IsFalse(BundledCopyOptions.ShouldClear(EBundledCopyOption.OnlyCopyAll));
            Assert.IsTrue(BundledCopyOptions.IsByTags(EBundledCopyOption.OnlyCopyByTags));
            Assert.IsFalse(BundledCopyOptions.IsByTags(EBundledCopyOption.ClearAndCopyAll));
            CollectionAssert.AreEqual(new[] { "a", "b" }, BundledCopyOptions.ParseTags(" a ; b ; "));
            Assert.IsEmpty(BundledCopyOptions.ParseTags(null));
            Assert.IsTrue(BundledCopyOptions.HasAnyTag(new[] { "x", "first" }, new[] { "first" }));
            Assert.IsFalse(BundledCopyOptions.HasAnyTag(new[] { "x" }, new[] { "first" }));
            Assert.IsFalse(BundledCopyOptions.HasAnyTag(new[] { "first" }, Array.Empty<string>()));
        }

        // 资源路径里的 Unicode 格式控制字符会让寻址键与远端文件名悄悄分叉，构建期必须拦住。
        [Test]
        public void AssetPathValidator_RejectsFormatCharacters()
        {
            Assert.IsFalse(AssetPathValidator.TryFindFormatCharacter("Assets/A/a.png", out _));
            Assert.IsTrue(AssetPathValidator.TryFindFormatCharacter("Assets/A/a\u200B.png", out string escaped));
            StringAssert.Contains("U+200B", escaped);
            List<string> invalid = AssetPathValidator.FindInvalid(new[] { "Assets/A/ok.png", "Assets/A/b\u200B.png" });
            Assert.AreEqual(1, invalid.Count);
        }

        private sealed class ShortBundleWriter : IBundlePayloadWriter
        {
            public BundleWriteResult WriteAll(
                IReadOnlyList<CollectedBundle> bundles, string outputDirectory)
            {
                return new BundleWriteResult(Array.Empty<BundleArtifact>());
            }
        }
    }
}
