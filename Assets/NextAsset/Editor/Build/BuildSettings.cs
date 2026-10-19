using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Collector;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Build
{
    /// <summary>包体压缩方式；映射到可脚本化构建管线的选项。</summary>
    public enum EBundleCompression
    {
        LZ4 = 0,
        LZMA = 1,
        Uncompressed = 2,
    }

    /// <summary>
    /// 编辑器构建设置资产：收集配置、包名与版本、输出目录、构建管线、压缩方式与首包拷贝开关。
    /// 输出目录留空时按 Bundles/&lt;平台&gt;/&lt;包名&gt; 计算，不把机器相关路径写进资产。
    /// </summary>
    [CreateAssetMenu(fileName = "NextAssetBuildSettings", menuName = "NextAsset/Build Settings")]
    public sealed class BuildSettings : ScriptableObject
    {
        public const string DefaultPackageName = "core";
        public const string DefaultPackageVersion = "1.0.0";

        [SerializeField] private CollectorConfig m_CollectorConfig;
        [SerializeField] private string m_PackageName = DefaultPackageName;
        [SerializeField] private string m_PackageVersion = DefaultPackageVersion;
        [SerializeField] private string m_OutputDirectory = string.Empty;
        [SerializeField] private string m_PipelineName = BuildPipelineCatalog.DefaultName;
        [SerializeField] private EBundleCompression m_Compression = EBundleCompression.LZ4;
        [SerializeField] private bool m_CleanOutput = true;
        [SerializeField] private bool m_CopyToStreamingAssets = true;

        public CollectorConfig CollectorConfig
        {
            get => m_CollectorConfig;
            set => m_CollectorConfig = value;
        }

        /// <summary>包名；旧资产反序列化得到空串时回落到默认包名。</summary>
        public string PackageName
        {
            get => string.IsNullOrEmpty(m_PackageName) ? DefaultPackageName : m_PackageName;
            set => m_PackageName = value;
        }

        public string PackageVersion
        {
            get => string.IsNullOrEmpty(m_PackageVersion) ? DefaultPackageVersion : m_PackageVersion;
            set => m_PackageVersion = value;
        }

        /// <summary>显式输出目录（工程相对或绝对路径）；留空时使用默认目录。</summary>
        public string OutputDirectory
        {
            get => m_OutputDirectory;
            set => m_OutputDirectory = value;
        }

        /// <summary>构建管线名；旧资产反序列化得到空串时回落到默认管线。</summary>
        public string PipelineName
        {
            get => string.IsNullOrEmpty(m_PipelineName) ? BuildPipelineCatalog.DefaultName : m_PipelineName;
            set => m_PipelineName = value;
        }

        public EBundleCompression Compression
        {
            get => m_Compression;
            set => m_Compression = value;
        }

        public bool CleanOutput
        {
            get => m_CleanOutput;
            set => m_CleanOutput = value;
        }

        public bool CopyToStreamingAssets
        {
            get => m_CopyToStreamingAssets;
            set => m_CopyToStreamingAssets = value;
        }

        /// <summary>实际输出目录：留空时按当前平台与包名计算。</summary>
        public string ResolveOutputDirectory()
        {
            return string.IsNullOrEmpty(m_OutputDirectory)
                ? BuildPaths.GetDefaultOutputDirectory(EditorUserBuildSettings.activeBuildTarget, m_PackageName)
                : BuildPaths.ResolveProjectPath(m_OutputDirectory);
        }

        /// <summary>内置只读根：离线模式读取包体的目录。</summary>
        public string ResolveStreamingAssetsDirectory()
        {
            return BuildPaths.GetStreamingAssetsDirectory(m_PackageName);
        }

        /// <summary>按当前资产字段组合一次构建的输入参数。</summary>
        public BuildParameters CreateParameters()
        {
            return new BuildParameters
            {
                Config = m_CollectorConfig,
                Context = new CollectorContext
                {
                    Source = new AssetDatabaseCollectorSource(BuildPaths.ProjectRoot),
                    MappingFileLoader = path => CollectorMappingFile.Load(BuildPaths.ProjectRoot, path),
                },
                PackageName = m_PackageName,
                PackageVersion = m_PackageVersion,
                OutputDirectory = ResolveOutputDirectory(),
                BuildTarget = EditorUserBuildSettings.activeBuildTarget,
                Compression = m_Compression,
                CleanOutput = m_CleanOutput,
                CopyToStreamingAssets = m_CopyToStreamingAssets,
                SimulateCacheDirectory = BuildPaths.GetSimulateCacheDirectory(),
            };
        }
    }

    /// <summary>构建设置资产的定位与创建：整个工程只使用一份设置资产，避免多份设置产生歧义。</summary>
    public static class BuildSettingsUtility
    {
        public const string DefaultAssetPath = "Assets/NextAssetBuildSettings.asset";

        public static List<BuildSettings> FindAll()
        {
            var settings = new List<BuildSettings>();
            string[] guids = AssetDatabase.FindAssets("t:" + nameof(BuildSettings));
            for (int i = 0; i < guids.Length; i++)
            {
                var asset = AssetDatabase.LoadAssetAtPath<BuildSettings>(AssetDatabase.GUIDToAssetPath(guids[i]));
                if (asset != null)
                {
                    settings.Add(asset);
                }
            }

            return settings;
        }

        public static BuildSettings Find()
        {
            List<BuildSettings> settings = FindAll();
            return settings.Count > 0 ? settings[0] : null;
        }

        /// <summary>
        /// 取现有设置资产；不存在时在默认路径创建一份并返回。
        /// 只在用户显式操作（点按钮、批处理命令行）时调用，窗口打开不应触发写盘。
        /// </summary>
        public static BuildSettings FindOrCreate()
        {
            BuildSettings existing = Find();
            if (existing != null)
            {
                return existing;
            }

            var created = ScriptableObject.CreateInstance<BuildSettings>();
            string directory = Path.GetDirectoryName(DefaultAssetPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            AssetDatabase.CreateAsset(created, DefaultAssetPath);
            AssetDatabase.SaveAssets();
            return created;
        }
    }
}
