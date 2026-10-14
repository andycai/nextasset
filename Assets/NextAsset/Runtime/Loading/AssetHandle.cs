using NextAsset.AsyncOperation;
using UnityEngine;

namespace NextAsset.Loading
{
    /// <summary>单资源句柄：读取主资源，并提供同步与异步实例化入口。</summary>
    public sealed class AssetHandle : HandleBase
    {
        internal AssetHandle(string address, int priority)
            : base(address, priority)
        {
        }

        /// <summary>加载到的主资源；失败、加载中或已释放时为 null。</summary>
        public UnityEngine.Object Asset { get; internal set; }

        /// <summary>读取结果：句柄有效且资源非空时为真。</summary>
        public bool TryGetAsset(out UnityEngine.Object asset)
        {
            asset = IsValid ? Asset : null;
            return asset != null;
        }

        /// <summary>
        /// 同步实例化：句柄无效或资源不可实例化时返回 null。
        /// 实例不持有包引用，句柄释放后实例仍可用。
        /// </summary>
        public UnityEngine.Object Instantiate(Transform parent = null, bool worldPositionStays = false)
        {
            if (!TryGetAsset(out UnityEngine.Object asset))
            {
                return null;
            }

            if (asset is GameObject gameObject)
            {
                return UnityEngine.Object.Instantiate(gameObject, parent, worldPositionStays);
            }

            if (asset is Component component)
            {
                return UnityEngine.Object.Instantiate(component.gameObject, parent, worldPositionStays);
            }

            return UnityEngine.Object.Instantiate(asset);
        }

        /// <summary>异步实例化：完成时 Result 为实例对象；结果同样不持有包引用。</summary>
        public AsyncOperationBase InstantiateAsync(Transform parent = null, bool worldPositionStays = false)
        {
            var operation = new InstantiateOperation(this, parent, worldPositionStays);
            // 必须进调度器：否则只有同步等待会 Start 它，await 与协程永不完成。
            NextAsset.AsyncOperation.AsyncOperationSystem.Submit(operation, "instantiate:" + Address);
            return operation;
        }

        private sealed class InstantiateOperation : AsyncOperationBase
        {
            private readonly AssetHandle m_Handle;
            private readonly Transform m_Parent;
            private readonly bool m_WorldPositionStays;

            public InstantiateOperation(AssetHandle handle, Transform parent, bool worldPositionStays)
            {
                m_Handle = handle;
                m_Parent = parent;
                m_WorldPositionStays = worldPositionStays;
            }

            public UnityEngine.Object Result { get; private set; }

            protected override void OnStart()
            {
                Result = m_Handle.Instantiate(m_Parent, m_WorldPositionStays);
                if (Result == null)
                {
                    SetFailed("实例化失败：句柄无效或资源不可实例化");
                    return;
                }

                SetSucceeded();
            }
        }
    }
}
