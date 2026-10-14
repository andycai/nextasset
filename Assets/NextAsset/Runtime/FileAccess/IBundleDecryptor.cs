namespace NextAsset.FileAccess
{
    /// <summary>
    /// 包解密挂载点：输入密文字节与包名，输出明文字节。
    /// 只提供挂载位置，不内置任何具体加密算法；未挂载时读取原始字节。
    /// </summary>
    public interface IBundleDecryptor
    {
        /// <summary>解密失败时返回假并置 <paramref name="error"/>，与文件不存在可区分。</summary>
        bool TryDecrypt(string bundleName, byte[] cipher, out byte[] plain, out string error);
    }
}
