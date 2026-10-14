using System;
using System.Text;

namespace NextAsset.Utility
{
    /// <summary>二进制读取工具：按 BufferWriter 的格式读回；剩余长度不足时返回失败并置错误描述。</summary>
    public sealed class BufferReader
    {
        private readonly byte[] m_Data;
        private readonly int m_Offset;
        private readonly int m_Count;

        public BufferReader(byte[] data)
            : this(data, 0, data?.Length ?? 0)
        {
        }

        public BufferReader(byte[] data, int offset, int count)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            if (offset < 0 || count < 0 || offset + count > data.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(data), "读取范围越界");
            }

            m_Data = data;
            m_Offset = offset;
            m_Count = count;
        }

        /// <summary>游标位置（相对构造起始偏移）。</summary>
        public int Position { get; private set; }

        public int Remaining => m_Count - Position;

        /// <summary>最近一次失败的原因；成功读取后被清空。</summary>
        public string Error { get; private set; } = string.Empty;

        public bool TryReadInt8(out sbyte value)
        {
            value = 0;
            if (!Require(1, "Int8"))
            {
                return false;
            }

            value = (sbyte)m_Data[m_Offset + Position];
            Position += 1;
            return true;
        }

        public bool TryReadUInt8(out byte value)
        {
            value = 0;
            if (!Require(1, "UInt8"))
            {
                return false;
            }

            value = m_Data[m_Offset + Position];
            Position += 1;
            return true;
        }

        public bool TryReadInt16(out short value)
        {
            value = 0;
            if (!Require(2, "Int16"))
            {
                return false;
            }

            value = (short)(m_Data[m_Offset + Position] | (m_Data[m_Offset + Position + 1] << 8));
            Position += 2;
            return true;
        }

        public bool TryReadUInt16(out ushort value)
        {
            value = 0;
            if (!Require(2, "UInt16"))
            {
                return false;
            }

            value = (ushort)(m_Data[m_Offset + Position] | (m_Data[m_Offset + Position + 1] << 8));
            Position += 2;
            return true;
        }

        public bool TryReadInt32(out int value)
        {
            value = 0;
            if (!Require(4, "Int32"))
            {
                return false;
            }

            value = ReadInt32At(Position);
            Position += 4;
            return true;
        }

        public bool TryReadUInt32(out uint value)
        {
            value = 0;
            if (!Require(4, "UInt32"))
            {
                return false;
            }

            value = (uint)ReadInt32At(Position);
            Position += 4;
            return true;
        }

        public bool TryReadInt64(out long value)
        {
            value = 0;
            if (!Require(8, "Int64"))
            {
                return false;
            }

            value = ReadInt64At(Position);
            Position += 8;
            return true;
        }

        public bool TryReadUInt64(out ulong value)
        {
            value = 0;
            if (!Require(8, "UInt64"))
            {
                return false;
            }

            value = (ulong)ReadInt64At(Position);
            Position += 8;
            return true;
        }

        public bool TryReadString(out string value)
        {
            value = null;
            if (!TryReadInt32(out int byteCount))
            {
                return false;
            }

            if (byteCount < 0 || byteCount > Remaining)
            {
                Error = $"字符串长度 {byteCount} 超出剩余 {Remaining} 字节";
                return false;
            }

            value = Encoding.UTF8.GetString(m_Data, m_Offset + Position, byteCount);
            Position += byteCount;
            return true;
        }

        public bool TryReadBytes(out byte[] value)
        {
            value = null;
            if (!TryReadInt32(out int length))
            {
                return false;
            }

            if (length < 0 || length > Remaining)
            {
                Error = $"数组长度 {length} 超出剩余 {Remaining} 字节";
                return false;
            }

            value = new byte[length];
            Array.Copy(m_Data, m_Offset + Position, value, 0, length);
            Position += length;
            return true;
        }

        public bool TryReadInt32Array(out int[] value)
        {
            value = null;
            if (!TryReadInt32(out int length))
            {
                return false;
            }

            if (length < 0 || (long)length * sizeof(int) > Remaining)
            {
                // 先按剩余字节数挡住越界计数，再分配数组：损坏数据中的巨大长度不得触发超大分配。
                Error = $"数组长度 {length} 超出剩余 {Remaining} 字节";
                return false;
            }

            var result = new int[length];
            for (int i = 0; i < length; i++)
            {
                if (!TryReadInt32(out result[i]))
                {
                    return false;
                }
            }

            value = result;
            return true;
        }

        private int ReadInt32At(int position)
        {
            int p = m_Offset + position;
            return m_Data[p] | (m_Data[p + 1] << 8) | (m_Data[p + 2] << 16) | (m_Data[p + 3] << 24);
        }

        private long ReadInt64At(int position)
        {
            long low = (uint)ReadInt32At(position);
            long high = (uint)ReadInt32At(position + 4);
            return low | (high << 32);
        }

        private bool Require(int count, string field)
        {
            if (Remaining >= count)
            {
                Error = string.Empty;
                return true;
            }

            Error = $"读取 {field} 需要 {count} 字节，剩余 {Remaining} 字节";
            return false;
        }
    }
}
