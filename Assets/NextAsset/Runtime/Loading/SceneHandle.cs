using NextAsset.AsyncOperation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NextAsset.Loading
{
    /// <summary>场景句柄：支持延迟激活与卸载，卸载后句柄失效。</summary>
    public sealed class SceneHandle : HandleBase
    {
        internal SceneHandle(string address, int priority)
            : base(address, priority)
        {
        }

        public Scene Scene { get; internal set; }

        /// <summary>场景是否已进入激活状态（加载完成且调用方已允许激活）。</summary>
        public bool IsActivated { get; internal set; }

        /// <summary>本机场景加载请求；供优先级观测与诊断。</summary>
        public UnityEngine.AsyncOperation NativeOperation { get; internal set; }

        /// <summary>读取结果：句柄有效且场景有效时为真。</summary>
        public bool TryGetScene(out Scene scene)
        {
            scene = IsValid ? Scene : default;
            return IsValid && scene.IsValid();
        }

        /// <summary>允许延迟激活的场景进入激活状态；加载完成前调用亦可。</summary>
        public void AllowActivation()
        {
            if (IsReleased)
            {
                return;
            }

            IsActivated = true;
            Provider?.AllowActivation();
        }

        /// <summary>卸载场景：句柄随即失效，再次读取场景对象得到失败结论。</summary>
        public void Unload()
        {
            if (IsReleased)
            {
                return;
            }

            Provider?.UnloadScene();
            Release();
            IsActivated = false;
        }
    }
}
