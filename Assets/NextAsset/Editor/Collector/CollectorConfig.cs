using System;
using System.Collections.Generic;
using UnityEngine;

namespace NextAsset.Editor.Collector
{
    /// <summary>一个收集组的声明式规则；公共字段可直接序列化进配置资产。</summary>
    [Serializable]
    public sealed class CollectGroup
    {
        public string Name = "group";
        public bool Enabled = true;
        public string CollectPath = "Assets";
        public EBundlePackStrategy PackStrategy = EBundlePackStrategy.WholeFolder;
        public EAddressRule AddressRule = EAddressRule.PathWithoutExtension;
        public string AddressPrefix = string.Empty;
        public string MappingFilePath = string.Empty;
        public string[] IgnorePatterns = Array.Empty<string>();
        public string[] Tags = Array.Empty<string>();
    }

    /// <summary>收集配置资产：收集组集合、关键资源标签与预算阈值。</summary>
    [CreateAssetMenu(fileName = "CollectorConfig", menuName = "NextAsset/Collector Config")]
    public sealed class CollectorConfig : ScriptableObject
    {
        public const string DefaultCriticalTag = "critical";
        public const double DefaultCriticalBudgetThreshold = 0.5;

        [SerializeField] private List<CollectGroup> m_Groups = new List<CollectGroup>();
        [SerializeField] private string m_CriticalTag = DefaultCriticalTag;
        [SerializeField] private double m_CriticalBudgetThreshold = DefaultCriticalBudgetThreshold;

        public IReadOnlyList<CollectGroup> Groups => m_Groups;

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

        public CollectGroup AddGroup(string name)
        {
            var group = new CollectGroup { Name = name };
            m_Groups.Add(group);
            return group;
        }

        public void AddGroup(CollectGroup group)
        {
            if (group == null)
            {
                throw new ArgumentNullException(nameof(group));
            }

            m_Groups.Add(group);
        }

        /// <summary>删除指定下标的收集组；下标越界时返回假。</summary>
        public bool RemoveGroupAt(int index)
        {
            if (index < 0 || index >= m_Groups.Count)
            {
                return false;
            }

            m_Groups.RemoveAt(index);
            return true;
        }

        /// <summary>把收集组从 from 移到 to；任一越界或相同位置时返回假。</summary>
        public bool MoveGroup(int from, int to)
        {
            if (from < 0 || from >= m_Groups.Count || to < 0 || to >= m_Groups.Count || from == to)
            {
                return false;
            }

            CollectGroup group = m_Groups[from];
            m_Groups.RemoveAt(from);
            m_Groups.Insert(to, group);
            return true;
        }
    }
}
