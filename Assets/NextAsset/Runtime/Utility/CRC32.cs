using System;

namespace NextAsset.Utility
{
    /// <summary>CRC32 校验：标准多项式 0xEDB88320 查表实现；空序列返回 0（标准初值经终值异或）。</summary>
    public static class CRC32
    {
        private const uint Polynomial = 0xEDB88320u;
        private static readonly uint[] s_Table = BuildTable();

        public static uint Compute(byte[] data)
        {
            return Update(0, data, 0, data?.Length ?? 0);
        }

        public static uint Compute(byte[] data, int offset, int count)
        {
            return Update(0, data, offset, count);
        }

        /// <summary>增量更新：crc 传入上一次返回值；分段链式结果与一次计算一致。</summary>
        public static uint Update(uint crc, byte[] data, int offset, int count)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            if (offset < 0 || count < 0 || offset + count > data.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(data), "更新范围越界");
            }

            uint register = crc ^ 0xFFFFFFFFu;
            for (int i = 0; i < count; i++)
            {
                register = s_Table[(register ^ data[offset + i]) & 0xFFu] ^ (register >> 8);
            }

            return register ^ 0xFFFFFFFFu;
        }

        private static uint[] BuildTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint entry = i;
                for (int bit = 0; bit < 8; bit++)
                {
                    entry = (entry & 1u) != 0u ? (entry >> 1) ^ Polynomial : entry >> 1;
                }

                table[i] = entry;
            }

            return table;
        }
    }
}
