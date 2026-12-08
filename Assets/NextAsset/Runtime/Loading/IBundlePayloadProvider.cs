namespace NextAsset.Loading
{
    /// <summary>一次远端包体读取的进行状态。</summary>
    public enum EPayloadFetchStatus
    {
        Pending = 0,
        Succeeded = 1,
        Failed = 2,
    }

    /// <summary>
    /// 包体字节供给端口：把「包体字节从哪来」从加载器里拆出来。
    /// <para>
    /// 本地来源（内置目录、沙盒）用同步读取就够了；但 WebGL 与小游戏平台的
    /// `StreamingAssets` 是一个 URL，只能异步取，且没有可用的同步文件 API。
    /// 加载器本身就是逐帧推进的异步操作，因此把取字节做成「开始 → 轮询」两步，
    /// 同步来源只是「第一次轮询就完成」的特例。
    /// </para>
    /// <para>
    /// 实现方负责把结果放进 <see cref="TryTake"/> 的 payload；加载器不关心它是读盘、读缓存还是走网络。
    /// </para>
    /// </summary>
    /// <summary>
    /// 包体字节供给端口的可选能力：本地来源能直接把包体的物理路径交出来。
    /// <para>
    /// 加载器拿到路径就改用引擎的路径加载（`LoadFromFileAsync`），不经过托管字节数组，
    /// 峰值堆少一整份包体。拿不到（URL 来源、平台桥接、挂了解密器）就照旧走字节端口，
    /// 因此这不是第二个供给口，而是同一个入口的两种取法。
    /// </para>
    /// </summary>
    public interface IDirectPathPayloadProvider
    {
        /// <summary>返回包体的物理路径；返回假表示这次只能按字节取。</summary>
        bool TryGetPhysicalPath(string fileName, out string physicalPath);
    }

    public interface IBundlePayloadProvider
    {
        /// <summary>开始读取某个包体的字节；返回的 handle 交给 <see cref="TryTake"/> 轮询。</summary>
        object BeginFetch(string fileName);

        /// <summary>轮询一次：仍未就绪返回 Pending；成功时给出字节；失败时给出原因。</summary>
        EPayloadFetchStatus TryTake(object handle, out byte[] payload, out string error);

        /// <summary>放弃这次读取并释放底层请求（例如包已销毁、操作被取消）。必须幂等。</summary>
        void Abandon(object handle);
    }
}
