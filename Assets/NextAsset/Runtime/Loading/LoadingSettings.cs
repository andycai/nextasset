using System;
using NextAsset.Utility;

namespace NextAsset.Loading
{
    /// <summary>
    /// 加载设置：延迟卸载时间窗、加载并发上限与 VIP 预留槽位的唯一配置来源。
    /// 时间窗为零表示引用归零立即卸载；并发与预留槽位取自 foundation 的运行时设置。
    /// </summary>
    public sealed class LoadingSettings
    {
        /// <summary>默认延迟卸载时间窗 30 秒真实时间，并发槽位取 foundation 默认值。</summary>
        public static LoadingSettings Default { get; } = new LoadingSettings(30.0, NextAssetSettings.Default);

        public LoadingSettings(double unloadDelaySeconds, NextAssetSettings runtimeSettings = null)
        {
            if (unloadDelaySeconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(unloadDelaySeconds), "延迟卸载时间窗不得为负");
            }

            UnloadDelaySeconds = unloadDelaySeconds;
            RuntimeSettings = runtimeSettings ?? NextAssetSettings.Default;
        }

        /// <summary>延迟卸载时间窗（秒）；零表示引用归零立即卸载。</summary>
        public double UnloadDelaySeconds { get; }

        /// <summary>并发槽位与 VIP 预留槽位的来源设置。</summary>
        public NextAssetSettings RuntimeSettings { get; }

        /// <summary>磁盘加载并发上限。</summary>
        public int MaxConcurrentLoads => RuntimeSettings.TotalSlots;

        /// <summary>磁盘加载 VIP 硬预留槽位。</summary>
        public int VipReservedSlots => RuntimeSettings.VipReservedSlots;
    }
}
