using System;
using System.Collections.Generic;

namespace NextAsset.Manifest
{
    /// <summary>寻址冲突：同一寻址键对应的来源资源路径集合。</summary>
    public sealed class AddressConflict
    {
        public AddressConflict(string address, IReadOnlyList<string> sourcePaths)
        {
            Address = address;
            SourcePaths = sourcePaths;
        }

        public string Address { get; }

        public IReadOnlyList<string> SourcePaths { get; }
    }

    /// <summary>寻址冲突检测：统计小写化后的重复寻址键；无冲突时返回空列表，结果按寻址键升序排列。</summary>
    public static class AddressConflictChecker
    {
        public static List<AddressConflict> FindConflicts(IEnumerable<KeyValuePair<string, string>> pathToAddress)
        {
            var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (pathToAddress != null)
            {
                foreach (KeyValuePair<string, string> pair in pathToAddress)
                {
                    string address = (pair.Value ?? string.Empty).ToLowerInvariant();
                    if (!groups.TryGetValue(address, out List<string> sources))
                    {
                        sources = new List<string>();
                        groups[address] = sources;
                    }

                    sources.Add(pair.Key);
                }
            }

            var conflicts = new List<AddressConflict>();
            foreach (KeyValuePair<string, List<string>> group in groups)
            {
                if (group.Value.Count > 1)
                {
                    conflicts.Add(new AddressConflict(group.Key, group.Value));
                }
            }

            conflicts.Sort((left, right) => string.CompareOrdinal(left.Address, right.Address));
            return conflicts;
        }
    }
}
