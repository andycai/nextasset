using System;
using System.Collections.Generic;
using UnityEngine;

namespace NextAsset.Editor.Collector
{
    /// <summary>
    /// 一个收集组的声明式规则；一个组对应一位「收集器」，组上的标签就是该组全部主资源的标签。
    /// 字段与 YooAsset 的 BundleCollector / BundleCollectorGroup 对齐：收集路径 + 寻址规则 + 打包规则 + 标签。
    /// </summary>
    [Serializable]
    public sealed class CollectGroup
    {
        public string Name = "group";
        public string Description = string.Empty;
        public bool Enabled = true;
        public string CollectPath = "Assets";
        public EBundlePackStrategy PackStrategy = EBundlePackStrategy.WholeFolder;
        public EAddressRule AddressRule = EAddressRule.PathWithoutExtension;

        /// <summary>
        /// 自定义打包规则名（见 <see cref="IBundlePackRule"/>）；空串表示用 <see cref="PackStrategy"/> 内建策略。
        /// 新增字段默认空值，旧资产反序列化后仍走原来的枚举路径，不构成格式破坏。
        /// </summary>
        public string BundlePackRule = string.Empty;

        /// <summary>
        /// 自定义寻址规则名（见 <see cref="IAddressRuleProvider"/>）；空串表示用 <see cref="AddressRule"/> 内建规则。
        /// </summary>
        public string AddressRuleName = string.Empty;

        public string AddressPrefix = string.Empty;
        public string MappingFilePath = string.Empty;
        public string[] IgnorePatterns = Array.Empty<string>();
        public string[] Tags = Array.Empty<string>();

        /// <summary>
        /// 自定义组启用规则名（见 <see cref="IGroupActiveRule"/>）；空串表示只看 <see cref="Enabled"/>。
        /// 与打包/寻址规则一样：新增字段默认空值，旧资产反序列化后走原路径。
        /// </summary>
        public string ActiveRuleName = string.Empty;

        /// <summary>
        /// 自定义资源过滤规则名（见 <see cref="IAssetFilterRule"/>）；空串表示不过滤。
        /// </summary>
        public string AssetFilterRuleName = string.Empty;
    }

    /// <summary>
    /// 收集包：一组收集组的命名容器，包名同时是构建与运行期的包名。
    /// 结构对齐 YooAsset 的 BundleCollectorPackage（PackageName / PackageDesc / Groups）。
    /// </summary>
    [Serializable]
    public sealed class CollectorPackage
    {
        public string Name = "core";
        public string Description = string.Empty;
        public bool Enabled = true;
        public List<CollectGroup> Groups = new List<CollectGroup>();
    }

    /// <summary>收集配置资产：收集包集合、关键资源标签与预算阈值。</summary>
    [CreateAssetMenu(fileName = "CollectorConfig", menuName = "NextAsset/Collector Config")]
    public sealed class CollectorConfig : ScriptableObject
    {
        public const string DefaultCriticalTag = "critical";

        /// <summary>旧配置迁移与新配置默认使用的收集包名；示例工程显式使用自己的包名，不依赖这个默认值。</summary>
        public const string DefaultPackageName = "core";
        public const double DefaultCriticalBudgetThreshold = 0.5;

        // 旧资产只有组列表：反序列化后首次访问时迁移成一个同名收集包，迁移结果立即写回资产。
        [SerializeField] private List<CollectGroup> m_Groups = new List<CollectGroup>();
        [SerializeField] private List<CollectorPackage> m_Packages = new List<CollectorPackage>();
        [SerializeField] private string m_CriticalTag = DefaultCriticalTag;
        [SerializeField] private double m_CriticalBudgetThreshold = DefaultCriticalBudgetThreshold;

        /// <summary>全部收集包。</summary>
        public IReadOnlyList<CollectorPackage> Packages
        {
            get
            {
                EnsurePackages();
                return m_Packages;
            }
        }

        /// <summary>首个收集包的组列表；只为兼容旧调用点保留，新增代码应按包名取。</summary>
        public IReadOnlyList<CollectGroup> Groups => FirstPackage.Groups;

        public string CriticalTag
        {
            get => m_CriticalTag;
            set => m_CriticalTag = value;
        }

        public double CriticalBudgetThreshold
        {
            get => m_CriticalBudgetThreshold;
            set => m_CriticalBudgetThreshold = value;
        }

        /// <summary>首个收集包；没有包时创建一个默认包，保证旧配置始终有可用容器。</summary>
        public CollectorPackage FirstPackage
        {
            get
            {
                EnsurePackages();
                return m_Packages[0];
            }
        }

        /// <summary>按包名取收集包；找不到返回 null。</summary>
        public CollectorPackage FindPackage(string packageName)
        {
            EnsurePackages();
            if (string.IsNullOrEmpty(packageName))
            {
                return null;
            }

            for (int i = 0; i < m_Packages.Count; i++)
            {
                if (string.Equals(m_Packages[i].Name, packageName, StringComparison.Ordinal))
                {
                    return m_Packages[i];
                }
            }

            return null;
        }

        /// <summary>新增一个收集包；重名时返回 null。</summary>
        public CollectorPackage AddPackage(string packageName)
        {
            EnsurePackages();
            if (string.IsNullOrEmpty(packageName) || FindPackage(packageName) != null)
            {
                return null;
            }

            var package = new CollectorPackage { Name = packageName };
            m_Packages.Add(package);
            return package;
        }

        /// <summary>删除指定下标的收集包；至少保留一个包，越界或删到空时返回假。</summary>
        public bool RemovePackageAt(int index)
        {
            EnsurePackages();
            if (index < 0 || index >= m_Packages.Count || m_Packages.Count <= 1)
            {
                return false;
            }

            m_Packages.RemoveAt(index);
            return true;
        }

        /// <summary>把收集包从 from 移到 to；任一越界或相同位置时返回假。</summary>
        public bool MovePackage(int from, int to)
        {
            EnsurePackages();
            if (from < 0 || from >= m_Packages.Count || to < 0 || to >= m_Packages.Count || from == to)
            {
                return false;
            }

            CollectorPackage package = m_Packages[from];
            m_Packages.RemoveAt(from);
            m_Packages.Insert(to, package);
            return true;
        }

        /// <summary>往首个收集包追加一个组（兼容旧调用点）。</summary>
        public CollectGroup AddGroup(string name)
        {
            return AddGroup(FirstPackage, name);
        }

        /// <summary>往指定收集包追加一个组。</summary>
        public CollectGroup AddGroup(CollectorPackage package, string name)
        {
            if (package == null)
            {
                throw new ArgumentNullException(nameof(package));
            }

            var group = new CollectGroup { Name = name };
            package.Groups.Add(group);
            return group;
        }

        /// <summary>往首个收集包追加一个已配置的组（兼容旧调用点）。</summary>
        public void AddGroup(CollectGroup group)
        {
            AddGroup(FirstPackage, group);
        }

        /// <summary>往指定收集包追加一个已配置的组。</summary>
        public void AddGroup(CollectorPackage package, CollectGroup group)
        {
            if (package == null)
            {
                throw new ArgumentNullException(nameof(package));
            }

            if (group == null)
            {
                throw new ArgumentNullException(nameof(group));
            }

            package.Groups.Add(group);
        }

        /// <summary>删除指定收集包里的指定组；下标越界时返回假。</summary>
        public bool RemoveGroupAt(int index)
        {
            return RemoveGroupAt(FirstPackage, index);
        }

        /// <summary>删除指定收集包里指定下标的组；越界时返回假。</summary>
        public bool RemoveGroupAt(CollectorPackage package, int index)
        {
            if (package == null || index < 0 || index >= package.Groups.Count)
            {
                return false;
            }

            package.Groups.RemoveAt(index);
            return true;
        }

        /// <summary>在首个收集包里移动组；任一越界或相同位置时返回假。</summary>
        public bool MoveGroup(int from, int to)
        {
            return MoveGroup(FirstPackage, from, to);
        }

        /// <summary>在指定收集包里移动组；任一越界或相同位置时返回假。</summary>
        public bool MoveGroup(CollectorPackage package, int from, int to)
        {
            if (package == null
                || from < 0 || from >= package.Groups.Count
                || to < 0 || to >= package.Groups.Count
                || from == to)
            {
                return false;
            }

            CollectGroup group = package.Groups[from];
            package.Groups.RemoveAt(from);
            package.Groups.Insert(to, group);
            return true;
        }

        /// <summary>迁移旧资产：把只有组列表的配置包成一个默认收集包。</summary>
        private void EnsurePackages()
        {
            if (m_Packages == null)
            {
                m_Packages = new List<CollectorPackage>();
            }

            if (m_Packages.Count == 0)
            {
                // 旧资产没有包这一层：迁移成一个默认包，包名取运行时包名的默认值而不是资产名，
                // 否则构建/运行期按包名取配置时会找不到。
                var package = new CollectorPackage
                {
                    Name = DefaultPackageName,
                    Groups = m_Groups ?? new List<CollectGroup>(),
                };
                m_Packages.Add(package);
                m_Groups = null;
                return;
            }

            if (m_Groups != null && m_Groups.Count > 0)
            {
                // 已有包时旧字段只是迁移残留：直接丢弃，避免与包内的组变成两份互不同步的列表。
                m_Groups = null;
            }
        }
    }
}
