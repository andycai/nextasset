using System;
using NextAsset.Utility;

namespace NextAsset.Download
{
    /// <summary>下载内容哈希的默认实现：标准 CRC32 的小写八位十六进制文本。</summary>
    public static class DownloadHash
    {
        public static string Compute(byte[] data)
        {
            return CRC32.Compute(data ?? Array.Empty<byte>()).ToString("x8");
        }
    }

    /// <summary>
    /// 下载设置值对象（不可变）：并发、VIP 预留、每帧启动上限、重试退避、老化与哈希口径的唯一配置来源。
    /// 默认值硬编码于构造函数默认参数：总并发 8、VIP 预留 2、每帧上限 4、重试 3 次、退避 1/2/4 秒、老化间隔 5 秒、
    /// 连续无进展上限 30 秒（0 表示不设限）。
    /// </summary>
    public sealed class DownloadSettings
    {
        /// <summary>关键优先级阈值：有效优先级达到该值的任务进入 VIP 车道。</summary>
        public const int CriticalPriority = NextAssetSettings.CriticalPriority;

        public static DownloadSettings Default { get; } = new DownloadSettings();

        public int TotalConcurrency { get; }

        public int VipReservedSlots { get; }

        public int MaxStartsPerFrame { get; }

        public int MaxRetries { get; }

        /// <summary>第 n 次重试前的退避秒数；重试次数超过数组长度时沿用最后一项。</summary>
        public double[] BackoffSeconds { get; }

        public double AgingIntervalSeconds { get; }

        public int AgingBoostPerStep { get; }

        public int AgingMaxBoost { get; }

        /// <summary>内容哈希口径；构建期写入清单的 FileHash 必须使用同一口径。</summary>
        public Func<byte[], string> HashProvider { get; }

        /// <summary>
        /// 连续无进展上限（秒）：这么久没有收到任何新字节就判定连接卡死，按失败处理并进入既有重试退避。
        /// 刻意不用「总时长」判定——大包在慢速网络下本来就可能下很久，用总时长会把正常下载误杀；
        /// 真正要抓的是「连接半开、一个字节都不再动」。0 表示不设限。
        /// </summary>
        public double StallTimeoutSeconds { get; }

        /// <summary>普通车道并发上限 = 总并发 - VIP 预留；空闲预留不外借。</summary>
        public int NormalConcurrency => TotalConcurrency - VipReservedSlots;

        public DownloadSettings(
            int totalConcurrency = 8,
            int vipReservedSlots = 2,
            int maxStartsPerFrame = 4,
            int maxRetries = 3,
            double[] backoffSeconds = null,
            double agingIntervalSeconds = 5.0,
            int agingBoostPerStep = 100,
            int agingMaxBoost = 900,
            Func<byte[], string> hashProvider = null,
            double stallTimeoutSeconds = 30.0)
        {
            if (totalConcurrency <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(totalConcurrency), "总并发必须为正数");
            }

            if (vipReservedSlots < 0 || vipReservedSlots > totalConcurrency)
            {
                throw new ArgumentOutOfRangeException(nameof(vipReservedSlots), "VIP 预留槽位必须在 0 与总并发之间");
            }

            if (maxStartsPerFrame <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxStartsPerFrame), "每帧启动上限必须为正数");
            }

            if (maxRetries < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxRetries), "重试次数不得为负");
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

            if (stallTimeoutSeconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(stallTimeoutSeconds), "停滞超时不得为负");
            }

            TotalConcurrency = totalConcurrency;
            VipReservedSlots = vipReservedSlots;
            MaxStartsPerFrame = maxStartsPerFrame;
            MaxRetries = maxRetries;
            BackoffSeconds = backoffSeconds == null || backoffSeconds.Length == 0
                ? new[] { 1.0, 2.0, 4.0 }
                : (double[])backoffSeconds.Clone();
            AgingIntervalSeconds = agingIntervalSeconds;
            AgingBoostPerStep = agingBoostPerStep;
            AgingMaxBoost = agingMaxBoost;
            HashProvider = hashProvider ?? DownloadHash.Compute;
            StallTimeoutSeconds = stallTimeoutSeconds;
        }
    }
}
