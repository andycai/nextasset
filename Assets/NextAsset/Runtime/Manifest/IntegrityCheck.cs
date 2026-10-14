using System;
using NextAsset.Utility;

namespace NextAsset.Manifest
{
    /// <summary>清单完整性校验：明文末尾追加 4 字节小端 CRC32；读取时先比对再解析，比对不通过不产生清单对象。</summary>
    public static class IntegrityCheck
    {
        private const int CrcSize = 4;

        /// <summary>在明文尾部追加 CRC32，得到完整清单字节序列。</summary>
        public static byte[] Wrap(byte[] payload)
        {
            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }

            uint crc = CRC32.Compute(payload);
            var result = new byte[payload.Length + CrcSize];
            Array.Copy(payload, 0, result, 0, payload.Length);
            int offset = payload.Length;
            result[offset] = (byte)crc;
            result[offset + 1] = (byte)(crc >> 8);
            result[offset + 2] = (byte)(crc >> 16);
            result[offset + 3] = (byte)(crc >> 24);
            return result;
        }

        /// <summary>取出尾部 CRC32 并比对；失败时 payload 为 null。</summary>
        public static bool TryUnwrap(byte[] data, out byte[] payload, out string error)
        {
            payload = null;
            if (data == null)
            {
                error = "字节序列为空";
                return false;
            }

            if (data.Length < CrcSize)
            {
                error = "字节序列长度 " + data.Length + " 不足以包含 CRC32";
                return false;
            }

            int payloadLength = data.Length - CrcSize;
            uint expected = (uint)(data[payloadLength]
                | (data[payloadLength + 1] << 8)
                | (data[payloadLength + 2] << 16)
                | (data[payloadLength + 3] << 24));
            uint actual = CRC32.Compute(data, 0, payloadLength);
            if (expected != actual)
            {
                error = "CRC32 不匹配：期望 0x" + expected.ToString("X8") + "，实际 0x" + actual.ToString("X8");
                return false;
            }

            payload = new byte[payloadLength];
            Array.Copy(data, 0, payload, 0, payloadLength);
            error = string.Empty;
            return true;
        }
    }
}
