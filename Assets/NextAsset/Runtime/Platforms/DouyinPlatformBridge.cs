#if (UNITY_DOUYIN_MINIGAME || DOUYINMINIGAME) && !UNITY_EDITOR
namespace NextAsset.Platforms
{
    /// <summary>
    /// 抖音小游戏桥接：与微信桥接逐项对应，共用同一小游戏桥接实现，
    /// 本类只提供抖音平台条件编译入口与请求标识前缀。
    /// </summary>
    internal sealed class DouyinPlatformBridge : MiniGamePlatformBridge
    {
        public DouyinPlatformBridge()
            : base("douyin")
        {
        }
    }
}
#endif
