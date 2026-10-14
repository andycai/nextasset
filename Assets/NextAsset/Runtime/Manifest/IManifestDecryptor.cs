namespace NextAsset.Manifest
{
    /// <summary>清单解密挂载点：输入密文字节与包名，输出明文字节；返回失败表示解密失败。</summary>
    public interface IManifestDecryptor
    {
        bool TryDecrypt(byte[] encrypted, string packageName, out byte[] decrypted, out string error);
    }
}
