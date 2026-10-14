namespace NextAsset.AsyncOperation
{
    /// <summary>异步操作状态：未开始、进行中、成功、失败。</summary>
    public enum EOperationStatus
    {
        NotStarted = 0,
        Running = 1,
        Succeeded = 2,
        Failed = 3,
    }
}
