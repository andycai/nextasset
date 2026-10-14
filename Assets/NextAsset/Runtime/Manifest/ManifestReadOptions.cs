namespace NextAsset.Manifest
{
    /// <summary>清单读取选项：是否校验完整性、是否解密、解密器挂载点与解密上下文的包名。</summary>
    public sealed class ManifestReadOptions
    {
        /// <summary>是否在解析前按 CRC32 校验字节序列；默认启用。</summary>
        public bool VerifyIntegrity { get; set; } = true;

        /// <summary>是否在字节层先执行解密；未启用时按明文处理。</summary>
        public bool Decrypt { get; set; }

        /// <summary>解密挂载点；未挂载时按原样返回输入字节。</summary>
        public IManifestDecryptor Decryptor { get; set; }

        /// <summary>解密器入参使用的包名；明文读取时可忽略。</summary>
        public string PackageName { get; set; }

        /// <summary>每次返回新实例，避免共享可变状态。</summary>
        public static ManifestReadOptions Default => new ManifestReadOptions();
    }
}
