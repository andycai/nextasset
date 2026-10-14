using NextAsset.FileAccess;
#if (UNITY_WEBGL || UNITY_WECHAT_MINI_GAME || WEIXINMINIGAME || UNITY_DOUYIN_MINIGAME || DOUYINMINIGAME) && !UNITY_EDITOR
using UnityEngine;
#endif

namespace NextAsset.Platforms
{
    /// <summary>桥接类别：用于装配与测试断言，不参与上层业务判定。</summary>
    public enum EPlatformBridgeKind
    {
        Unavailable = 0,
        Wechat = 1,
        Douyin = 2,
        WebGL = 3,
    }

    /// <summary>
    /// 平台桥接选择：按平台条件编译与运行时环境选出唯一桥接，结果在首次选择时缓存。
    /// 本文件不引用任何平台 SDK 符号；未启用任何平台定义时回落默认（不可用）桥接。
    /// 微信与抖音小游戏是 WebGL 派生的编译目标，因此两者的条件编译先于 WebGL 判定。
    /// </summary>
    public static class PlatformBridgeSelector
    {
        private static IPlatformBridge s_Bridge;
        private static EPlatformBridgeKind s_Kind = EPlatformBridgeKind.Unavailable;

        /// <summary>选择桥接；重复调用返回同一实例。</summary>
        public static IPlatformBridge Select()
        {
            if (s_Bridge == null)
            {
                s_Bridge = Create();
            }

            return s_Bridge;
        }

        /// <summary>选择到的桥接类别；调用前不需要先调用 <see cref="Select"/>。</summary>
        public static EPlatformBridgeKind SelectedKind
        {
            get
            {
                Select();
                return s_Kind;
            }
        }

        /// <summary>清除选择缓存；供装配阶段与测试调用。</summary>
        public static void Reset()
        {
            s_Bridge = null;
            s_Kind = EPlatformBridgeKind.Unavailable;
        }

        private static IPlatformBridge Create()
        {
#if (UNITY_WECHAT_MINI_GAME || WEIXINMINIGAME) && !UNITY_EDITOR
            s_Kind = EPlatformBridgeKind.Wechat;
            return new WechatPlatformBridge();
#elif (UNITY_DOUYIN_MINIGAME || DOUYINMINIGAME) && !UNITY_EDITOR
            s_Kind = EPlatformBridgeKind.Douyin;
            return new DouyinPlatformBridge();
#elif UNITY_WEBGL && !UNITY_EDITOR
            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                s_Kind = EPlatformBridgeKind.WebGL;
                return new WebGLPlatformBridge();
            }

            s_Kind = EPlatformBridgeKind.Unavailable;
            return new UnavailablePlatformBridge();
#else
            s_Kind = EPlatformBridgeKind.Unavailable;
            return new UnavailablePlatformBridge();
#endif
        }
    }
}
