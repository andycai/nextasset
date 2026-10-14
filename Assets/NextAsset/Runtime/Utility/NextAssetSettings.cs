using System;

namespace NextAsset.Utility
{
    /// <summary>
    /// 运行时设置值对象（不可变）：槽位、老化与日志级别的唯一配置来源；默认值硬编码于 <see cref="Default"/>。
    /// </summary>
    public sealed class NextAssetSettings
    {
        /// <summary>关键优先级阈值：基础优先级达到该值的操作进入 VIP 车道。</summary>
        public const int CriticalPriority = 1000;

        /// <summary>约定的后台优先级。</summary>
        public const int BackgroundPriority = -100;

        /// <summary>约定的常规优先级下限。</summary>
        public const int NormalPriority = 0;

        public static NextAssetSettings Default { get; } = new NextAssetSettings(
            8, 2, 1, 5.0, 100, 900, ELogLevel.Warning);

        public int TotalSlots { get; }
        public int VipReservedSlots { get; }
        public int DiskLoadReservedSlots { get; }
        public double AgingIntervalSeconds { get; }
        public int AgingBoostPerStep { get; }
        public int AgingMaxBoost { get; }
        public ELogLevel LogLevel { get; }

        public NextAssetSettings(
            int totalSlots,
            int vipReservedSlots,
            int diskLoadReservedSlots,
            double agingIntervalSeconds,
            int agingBoostPerStep,
            int agingMaxBoost,
            ELogLevel logLevel)
        {
            if (totalSlots <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(totalSlots), "总槽位必须为正数");
            }

            if (vipReservedSlots < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(vipReservedSlots), "VIP 预留槽位不得为负");
            }

            if (diskLoadReservedSlots < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(diskLoadReservedSlots), "磁盘加载预留槽位不得为负");
            }

            if (vipReservedSlots + diskLoadReservedSlots > totalSlots)
            {
                throw new ArgumentException("预留槽位总和不得超过总槽位");
            }

            if (agingIntervalSeconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(agingIntervalSeconds), "老化间隔必须为正数");
            }

            if (agingBoostPerStep < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(agingBoostPerStep), "老化步长不得为负");
            }

            if (agingMaxBoost < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(agingMaxBoost), "老化上限不得为负");
            }

            if (logLevel < ELogLevel.Debug || logLevel > ELogLevel.Error)
            {
                throw new ArgumentOutOfRangeException(nameof(logLevel), "日志级别越界");
            }

            TotalSlots = totalSlots;
            VipReservedSlots = vipReservedSlots;
            DiskLoadReservedSlots = diskLoadReservedSlots;
            AgingIntervalSeconds = agingIntervalSeconds;
            AgingBoostPerStep = agingBoostPerStep;
            AgingMaxBoost = agingMaxBoost;
            LogLevel = logLevel;
        }
    }
}
