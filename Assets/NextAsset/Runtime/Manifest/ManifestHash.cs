using NextAsset.Utility;

namespace NextAsset.Manifest
{
    /// <summary>
    /// 包级清单哈希：对清单「载荷」（不含尾部 CRC32）取 CRC32，供远端 `.hash` 与下载期比对。
    /// <para>
    /// 不能对整份清单文件取 CRC32：`CRC32(payload || crc32_le(payload))` 恒等式的结果是常数
    /// `0x2144DF1C`，任何一份封装完好的清单都得到同一个值——那样的比对对「清单被替换」零防御，
    /// 看起来全绿却什么也没校验。
    /// </para>
    /// </summary>
    public static class ManifestHash
    {
        /// <summary>计算清单载荷哈希；清单不是标准的「载荷 + 尾部 CRC32」封装时判失败。</summary>
        public static bool TryCompute(byte[] manifestBytes, out string hash, out string error)
        {
            hash = string.Empty;
            if (!IntegrityCheck.TryUnwrap(manifestBytes, out byte[] payload, out error))
            {
                return false;
            }

            hash = CRC32.Compute(payload).ToString("x8");
            return true;
        }
    }
}
