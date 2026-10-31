using NextAsset.Loading;
using NextAsset.Utility;

namespace NextAsset.AsyncOperation
{
    /// <summary>全局操作队列；自动与手动驱动统一归 NextAssetSystem 所有。</summary>
    public static class AsyncOperationSystem
    {
        private static PriorityScheduler s_Scheduler;
        public static NextAssetSettings Settings { get; set; } = NextAssetSettings.Default;
        public static PriorityScheduler Scheduler => s_Scheduler ?? (s_Scheduler = new PriorityScheduler(Settings));
        public static bool IsAutoDriveActive => NextAssetSystem.IsAutoDriveActive;
        public static int PendingCount => Scheduler.PendingCount;
        public static int RunningCount => Scheduler.RunningCount;

        public static void Submit(AsyncOperationBase operation, string workKey = null)
        {
            Scheduler.Submit(operation, workKey);
        }

        public static void EnsureAutoDrive() => NextAssetSystem.EnsureAutoDrive();
        public static void ManualTick() => NextAssetSystem.ManualTick();
        public static void Tick() => NextAssetSystem.Tick();
        internal static void TickScheduler() => Scheduler.Tick();

        public static void ResetForTests()
        {
            NextAssetSystem.ResetAutoDriveForTests();
            s_Scheduler = null;
        }
    }
}
