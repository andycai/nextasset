using System;
using UnityEngine;

namespace NextAsset.Loading
{
    /// <summary>包内全部资源句柄：返回目标包内全部资源的主资源集合。</summary>
    public sealed class AllAssetsHandle : HandleBase
    {
        internal AllAssetsHandle(string address, int priority)
            : base(address, priority)
        {
        }

        /// <summary>包内全部资源；失败或已释放时为空数组。</summary>
        public UnityEngine.Object[] AllAssets { get; internal set; } = Array.Empty<UnityEngine.Object>();

        public int Count => AllAssets.Length;

        /// <summary>读取结果：句柄有效时为真，集合可能为空。</summary>
        public bool TryGetAllAssets(out UnityEngine.Object[] assets)
        {
            assets = IsValid ? AllAssets : Array.Empty<UnityEngine.Object>();
            return IsValid;
        }
    }
}
