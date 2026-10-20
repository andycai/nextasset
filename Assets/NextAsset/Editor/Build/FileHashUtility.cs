using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using NextAsset.Utility;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 构建期文件哈希：内容哈希取 MD5 小写 32 位（与 YooAsset 的 FileHash 口径一致），
    /// 校验码取标准 CRC32（与运行期 <see cref="CRC32"/>、下载端校验同一口径）。
    /// </summary>
    public static class FileHashUtility
    {
        /// <summary>内容哈希：MD5 小写 32 位十六进制。</summary>
        public static string ComputeContentHash(byte[] data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            using (MD5 md5 = MD5.Create())
            {
                return ToHex(md5.ComputeHash(data));
            }
        }

        /// <summary>内容哈希：按文件流计算，避免整文件读入内存的重复拷贝。</summary>
        public static string ComputeContentHash(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("文件路径不得为空", nameof(filePath));
            }

            using (FileStream stream = File.OpenRead(filePath))
            using (MD5 md5 = MD5.Create())
            {
                return ToHex(md5.ComputeHash(stream));
            }
        }

        /// <summary>文件 CRC32 校验码。</summary>
        public static uint ComputeCrc32(byte[] data)
        {
            return CRC32.Compute(data ?? Array.Empty<byte>());
        }

        private static string ToHex(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
            {
                builder.Append(bytes[i].ToString("x2"));
            }

            return builder.ToString();
        }
    }
}
