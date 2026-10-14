#if (UNITY_WECHAT_MINI_GAME || WEIXINMINIGAME) && !UNITY_EDITOR
namespace NextAsset.Platforms
{
    /// <summary>
    /// 微信小游戏桥接：文件与远端请求语义与小游戏桥接实现逐项相同，
    /// 本类只提供微信平台条件编译入口与请求标识前缀。
    /// </summary>
    internal sealed class WechatPlatformBridge : MiniGamePlatformBridge
    {
        public WechatPlatformBridge()
            : base("wechat")
        {
        }
    }
}
#endif
