using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using UnityEditor;
using UnityEditor.Build.Pipeline;
using UnityEditor.Build.Pipeline.Interfaces;
using UnityEditor.Build.Pipeline.Utilities;
using UnityEngine;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 可脚本化构建管线（SBP）的包体写出：一次 <c>ContentPipeline.BuildAssetBundles</c> 调用写出整批包。
    /// 与内置构建相比，SBP 带来内容寻址缓存、逐任务可插拔与 link.xml 生成；
    /// 产物落盘、加密、哈希与命名仍走 <see cref="BundleArtifactFinalizer"/>，两条管线的清单口径逐字节一致。
    /// </summary>
    public sealed class ScriptableBundlePayloadWriter : IBundlePayloadWriter
    {
        private readonly BuildTarget m_Target;
        private readonly EBundleCompression m_Compression;
        private readonly EFileNameStyle m_FileNameStyle;
        private readonly bool m_ForceRebuild;
        private readonly IBundleEncryptor m_Encryptor;

        public ScriptableBundlePayloadWriter(
            BuildTarget target,
            EBundleCompression compression,
            EFileNameStyle fileNameStyle = EFileNameStyle.HashName,
            bool forceRebuild = false,
            IBundleEncryptor encryptor = null)
        {
            m_Target = target;
            m_Compression = compression;
            m_FileNameStyle = BundleFileNaming.IsDefined(fileNameStyle) ? fileNameStyle : EFileNameStyle.HashName;
            m_ForceRebuild = forceRebuild;
            m_Encryptor = encryptor;
        }

        public BundleWriteResult WriteAll(IReadOnlyList<CollectedBundle> bundles, string outputDirectory)
        {
            if (bundles == null)
            {
                throw new ArgumentNullException(nameof(bundles));
            }

            if (string.IsNullOrEmpty(outputDirectory))
            {
                throw new ArgumentException("输出目录不得为空", nameof(outputDirectory));
            }

            BuildPaths.RequireManagedPath(outputDirectory);
            foreach (var bundle in bundles) BuildPaths.ValidateSegment(bundle.BundleName);
            if (!Directory.Exists(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            if (bundles.Count == 0)
            {
                return new BundleWriteResult(Array.Empty<BundleArtifact>(), Array.Empty<string>());
            }

            AssetBundleBuild[] builds = BundleArtifactFinalizer.ToAssetBundleBuilds(bundles);
            var content = new BundleBuildContent(builds);
            BundleBuildParameters parameters = CreateBuildParameters(outputDirectory);

            // 开启清缓存时连 SBP 的内容缓存一起清空，否则旧缓存会让「强制重建」打出旧字节。
            if (m_ForceRebuild)
            {
                BuildCache.PurgeCache(false);
            }

            IList<IBuildTask> tasks = DefaultBuildTasks.Create(DefaultBuildTasks.Preset.AssetBundleCompatible);
            var logger = new StepLoggingBuildLogger();
            ReturnCode returnCode = ContentPipeline.BuildAssetBundles(
                parameters, content, out IBundleBuildResults results, tasks, logger);
            if (returnCode < 0 || results == null)
            {
                throw new InvalidOperationException("构建管线未产出包体，ReturnCode: " + returnCode);
            }

            List<BundleArtifact> artifacts = BundleArtifactFinalizer.Finalize(
                bundles, outputDirectory, m_FileNameStyle, m_Encryptor);
            return new BundleWriteResult(artifacts, new List<string>(results.BundleInfos.Keys));
        }

        /// <summary>
        /// 只读诊断：SBP 每一步（任务自身也会嵌套子步骤）耗时都经 <see cref="IBuildLogger"/> 报出来，
        /// 超过阈值的写一行日志。一次 <c>BuildAssetBundles</c> 是整条构建里最耗时的一步，切开才能判断该动哪段。
        /// 注意不能改成「包一层 IBuildTask」：任务依赖 <c>[InjectContext]</c> 字段注入，外壳拿不到上下文会让任务空引用。
        /// </summary>
        private sealed class StepLoggingBuildLogger : IBuildLogger
        {
            private const double ThresholdMilliseconds = 100.0;

            private readonly object m_Gate = new object();
            private readonly Dictionary<int, Stack<OpenStep>> m_Open = new Dictionary<int, Stack<OpenStep>>();

            private struct OpenStep
            {
                public string Name;
                public long StartTicks;
            }

            /// <summary>SBP 自己的步骤明细不转发，避免一次构建刷出上千行。</summary>
            public void AddEntry(LogLevel level, string msg)
            {
            }

            public void BeginBuildStep(LogLevel level, string stepName, bool subStepsCanBeThreaded)
            {
                lock (m_Gate)
                {
                    Stack<OpenStep> stack;
                    int thread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                    if (!m_Open.TryGetValue(thread, out stack))
                    {
                        stack = new Stack<OpenStep>();
                        m_Open[thread] = stack;
                    }

                    stack.Push(new OpenStep { Name = stepName, StartTicks = System.Diagnostics.Stopwatch.GetTimestamp() });
                }
            }

            public void EndBuildStep()
            {
                OpenStep step;
                lock (m_Gate)
                {
                    Stack<OpenStep> stack;
                    int thread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                    if (!m_Open.TryGetValue(thread, out stack) || stack.Count == 0)
                    {
                        return;
                    }

                    step = stack.Pop();
                }

                double milliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - step.StartTicks)
                    * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (milliseconds < ThresholdMilliseconds)
                {
                    return;
                }

                Debug.Log("[NextAsset] SBP 步骤 " + step.Name + " "
                    + milliseconds.ToString("F0", CultureInfo.InvariantCulture) + "ms");
            }
        }

        /// <summary>
        /// 构建参数：目标平台、压缩方式与输出目录；link.xml 由调用方的构建流程负责，这里不生成，
        /// 否则会在交付目录里多出一个不属于清单的额外文件。
        /// </summary>
        private BundleBuildParameters CreateBuildParameters(string outputDirectory)
        {
            BuildTargetGroup group = BuildPipeline.GetBuildTargetGroup(m_Target);
            var parameters = new BundleBuildParameters(m_Target, group, outputDirectory)
            {
                BundleCompression = ToBuildCompression(m_Compression),
                UseCache = true,
                WriteLinkXML = false,
            };

            return parameters;
        }

        private static BuildCompression ToBuildCompression(EBundleCompression compression)
        {
            switch (compression)
            {
                case EBundleCompression.LZMA:
                    return BuildCompression.LZMA;
                case EBundleCompression.Uncompressed:
                    return BuildCompression.Uncompressed;
                default:
                    return BuildCompression.LZ4;
            }
        }
    }
}
