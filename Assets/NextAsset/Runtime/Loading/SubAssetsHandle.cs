using System;
using UnityEngine;

namespace NextAsset.Loading
{
    /// <summary>子资源集合句柄：返回目标资源实际包含的全部子资源。</summary>
    public sealed class SubAssetsHandle : HandleBase
    {
        internal SubAssetsHandle(string address, int priority)
            : base(address, priority)
        {
        }

        /// <summary>子资源集合；失败或已释放时为空数组。</summary>
        public UnityEngine.Object[] SubAssets { get; internal set; } = Array.Empty<UnityEngine.Object>();

        public int Count => SubAssets.Length;

        /// <summary>读取结果：句柄有效时为真，集合可能为空。</summary>
        public bool TryGetSubAssets(out UnityEngine.Object[] assets)
        {
            assets = IsValid ? SubAssets : Array.Empty<UnityEngine.Object>();
            return IsValid;
        }
    }
}
