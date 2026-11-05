using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using UnityEditor;
using UnityEngine;

namespace NextAsset.Editor.Build
{
    /// <summary>包体压缩方式；两条真机管线各自映射到对应引擎选项，语义一致。</summary>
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
        [SerializeField] private string m_Note = string.Empty;
        [SerializeField] private EBundleCompression m_Compression = EBundleCompression.LZ4;
        [SerializeField] private EFileNameStyle m_FileNameStyle = EFileNameStyle.HashName;
        [SerializeField] private bool m_CleanOutput = true;
        [SerializeField] private bool m_ClearBuildCache;
        [SerializeField] private EBundledCopyOption m_BundledCopyOption = EBundledCopyOption.None;
        [SerializeField] private string m_BundledCopyTags = string.Empty;
        [SerializeField] private string m_BundleEncryptorName = EncryptionCatalog.NoneName;
        [SerializeField] private string m_ManifestEncryptorName = EncryptionCatalog.NoneName;
        [SerializeField] private bool m_PackSharedAssetsAlone;
        [SerializeField] private bool m_UseAssetDependencyDB;
        [SerializeField] private bool m_VerifyBuildResult = true;
        [SerializeField] private bool m_EnableAssetPathValidation = true;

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

        /// <summary>包备注：写进构建报告，便于区分同一包的多次产出。</summary>
        public string Note
        {
            get => m_Note;
            set => m_Note = value;
        }

        public EBundleCompression Compression
        {
            get => m_Compression;
            set => m_Compression = value;
        }

        /// <summary>包体导出命名样式；旧资产反序列化得到越界值时回落为按包名命名。</summary>
        public EFileNameStyle FileNameStyle
        {
            get => BundleFileNaming.IsDefined(m_FileNameStyle) ? m_FileNameStyle : EFileNameStyle.HashName;
            set => m_FileNameStyle = value;
        }

        public bool CleanOutput
        {
            get => m_CleanOutput;
            set => m_CleanOutput = value;
        }

        /// <summary>是否清空引擎中间产物；关闭时复用 OutputCache 做增量构建。</summary>
        public bool ClearBuildCache
        {
            get => m_ClearBuildCache;
            set => m_ClearBuildCache = value;
        }

        /// <summary>首包拷贝选项；是否为 None 决定是否往内置目录写文件。</summary>
        public EBundledCopyOption BundledCopyOption
        {
            get => m_BundledCopyOption;
            set => m_BundledCopyOption = value;
        }

        /// <summary>按标签拷贝时使用的标签（分号分隔）。</summary>
        public string BundledCopyTags
        {
            get => m_BundledCopyTags;
            set => m_BundledCopyTags = value;
        }

        /// <summary>包体加密器类型名；未知类型回落为不加密。</summary>
        public string BundleEncryptorName
        {
            get => string.IsNullOrEmpty(m_BundleEncryptorName) ? EncryptionCatalog.NoneName : m_BundleEncryptorName;
            set => m_BundleEncryptorName = value;
        }

        /// <summary>清单加密器类型名；未知类型回落为不加密。</summary>
        public string ManifestEncryptorName
        {
            get => string.IsNullOrEmpty(m_ManifestEncryptorName) ? EncryptionCatalog.NoneName : m_ManifestEncryptorName;
            set => m_ManifestEncryptorName = value;
        }

        /// <summary>是否让共享资源单独成包。</summary>
        public bool PackSharedAssetsAlone
        {
            get => m_PackSharedAssetsAlone;
            set => m_PackSharedAssetsAlone = value;
        }

        /// <summary>是否使用资源依赖缓存库加速收集；缓存只影响速度，不影响收集结果。</summary>
        public bool UseAssetDependencyDB
        {
            get => m_UseAssetDependencyDB;
            set => m_UseAssetDependencyDB = value;
        }

        public bool VerifyBuildResult
        {
            get => m_VerifyBuildResult;
            set => m_VerifyBuildResult = value;
        }

        public bool EnableAssetPathValidation
        {
            get => m_EnableAssetPathValidation;
            set => m_EnableAssetPathValidation = value;
        }

        /// <summary>是否会在构建后写内置目录。</summary>
        public bool CopyToStreamingAssets => m_BundledCopyOption != EBundledCopyOption.None;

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

        /// <summary>按「是否使用依赖缓存」构造依赖缓存库；未启用时返回 null。</summary>
        public AssetDependencyDatabase CreateDependencyDatabase()
        {
            if (!m_UseAssetDependencyDB)
            {
                return null;
            }

            var dependencyDatabase = new AssetDependencyDatabase();
            dependencyDatabase.Load(BuildPaths.GetDependencyDatabasePath());
            return dependencyDatabase;
        }

        /// <summary>
        /// 以当前设置为模版复制一份、只换包名，供多包构建使用。
        /// 输出目录留空时保持留空，让每包按自己的包名推导路径；显式指定了输出目录时
        /// 追加包名子目录，否则多个包会写进同一个目录互相覆盖。
        /// </summary>
        public BuildSettings CloneForPackage(string packageName)
        {
            BuildSettings clone = Instantiate(this);
            clone.name = name + "_" + packageName;
            clone.PackageName = packageName;
            if (!string.IsNullOrEmpty(m_OutputDirectory))
            {
                clone.OutputDirectory = m_OutputDirectory.TrimEnd('/', '\\') + "/" + packageName;
            }

            return clone;
        }

        /// <summary>按当前字段组合一次构建的输入参数。</summary>
        public BuildParameters CreateParameters()
        {
            CollectorContext context = CollectorContextFactory.Create(this, out AssetDependencyDatabase dependencyDatabase);
            return new BuildParameters
            {
                Config = m_CollectorConfig,
                Context = context,
                DependencyDatabase = dependencyDatabase,
                BundleEncryptor = EncryptionCatalog.CreateBundleEncryptor(BundleEncryptorName),
                ManifestEncryptor = EncryptionCatalog.CreateManifestEncryptor(ManifestEncryptorName),
                PackageName = PackageName,
                PackageVersion = PackageVersion,
                PackageNote = m_Note ?? string.Empty,
                OutputDirectory = ResolveOutputDirectory(),
                BuildTarget = EditorUserBuildSettings.activeBuildTarget,
                Compression = m_Compression,
                FileNameStyle = FileNameStyle,
                CleanOutput = m_CleanOutput,
                ClearBuildCache = m_ClearBuildCache,
                BundledCopyOption = m_BundledCopyOption,
                BundledCopyTags = m_BundledCopyTags ?? string.Empty,

                VerifyBuildResult = m_VerifyBuildResult,
                EnableAssetPathValidation = m_EnableAssetPathValidation,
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
