using NextAsset.AsyncOperation;

namespace NextAsset.Loading
{
    /// <summary>
    /// 回收未使用资源：先释放引用计数归零的包体，再让引擎回收不再被引用的资源对象。
    /// <para>
    /// 包体卸载用的是 `Unload(false)`——资源对象不会被顺手销毁，因此「已加载但没人引用」的资源
    /// 只能靠引擎的 `UnloadUnusedAssets` 回收。二者必须成对调用，否则内存只增不减。
    /// </para>
    /// </summary>
    public sealed class UnloadUnusedAssetsOperation : AsyncOperationBase
    {
        /// <summary>默认最多循环次数：引擎回收可能迫使后续包体也可回收，多轮才能收敛。</summary>
        public const int DefaultMaxLoopCount = 3;

        private readonly ResourcePackage m_Package;
        private readonly int m_MaxLoopCount;
        private UnityEngine.AsyncOperation m_Native;
        private int m_Loops;

        public UnloadUnusedAssetsOperation(ResourcePackage package, int maxLoopCount = DefaultMaxLoopCount)
        {
            m_Package = package;
            m_MaxLoopCount = maxLoopCount < 1 ? 1 : maxLoopCount;
            Priority = Utility.NextAssetSettings.CriticalPriority;
        }

        /// <summary>本轮实际执行的循环次数。</summary>
        public int LoopCount => m_Loops;

        /// <summary>被回收的包体数（每轮释放引用归零的包）。</summary>
        public int ReleasedBundles { get; private set; }

        protected override void OnStart()
        {
            if (m_Package == null)
            {
                SetFailed("资源包为空");
                return;
            }

            NextLoop();
        }

        protected override void OnUpdate()
        {
            if (m_Native == null || !m_Native.isDone)
            {
                return;
            }

            m_Native = null;
            int released = m_Package.ForceUnloadUnused();
            ReleasedBundles += released;

            if (released > 0 && m_Loops < m_MaxLoopCount)
            {
                // 这一轮又回收到了包体，说明可能有新的资源变为不可达，再跑一轮才能收敛。
                NextLoop();
                return;
            }

            SetProgress(1f);
            SetSucceeded();
        }

        private void NextLoop()
        {
            m_Loops++;
            SetProgress(0.2f + 0.6f * m_Loops / (float)m_MaxLoopCount);
            m_Native = UnityEngine.Resources.UnloadUnusedAssets();
        }
    }
}
