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
