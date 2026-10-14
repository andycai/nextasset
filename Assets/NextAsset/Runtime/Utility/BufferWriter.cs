using System;
using System.Text;

namespace NextAsset.Utility
{
    /// <summary>二进制写入工具：统一小端序；定长整数、长度前缀字符串与长度前缀数组。</summary>
    public sealed class BufferWriter
    {
        private byte[] m_Buffer = new byte[64];
        private int m_Length;

        public int Length => m_Length;

        public byte[] ToArray()
        {
            var result = new byte[m_Length];
            Array.Copy(m_Buffer, result, m_Length);
            return result;
        }

        public void Reset()
        {
            m_Length = 0;
        }

        public void WriteInt8(sbyte value)
        {
            EnsureCapacity(1);
            m_Buffer[m_Length++] = (byte)value;
        }

        public void WriteUInt8(byte value)
        {
            EnsureCapacity(1);
            m_Buffer[m_Length++] = value;
        }

        public void WriteInt16(short value)
        {
            WriteUInt16((ushort)value);
        }

        public void WriteUInt16(ushort value)
        {
            EnsureCapacity(2);
            m_Buffer[m_Length++] = (byte)value;
            m_Buffer[m_Length++] = (byte)(value >> 8);
        }

        public void WriteInt32(int value)
        {
            WriteUInt32((uint)value);
        }

        public void WriteUInt32(uint value)
        {
            EnsureCapacity(4);
            m_Buffer[m_Length++] = (byte)value;
            m_Buffer[m_Length++] = (byte)(value >> 8);
            m_Buffer[m_Length++] = (byte)(value >> 16);
            m_Buffer[m_Length++] = (byte)(value >> 24);
        }

        public void WriteInt64(long value)
        {
            WriteUInt64((ulong)value);
        }

        public void WriteUInt64(ulong value)
        {
            EnsureCapacity(8);
            for (int i = 0; i < 8; i++)
            {
                m_Buffer[m_Length++] = (byte)(value >> (8 * i));
            }
        }

        public void WriteString(string value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            int byteCount = Encoding.UTF8.GetByteCount(value);
            WriteInt32(byteCount);
            EnsureCapacity(byteCount);
            m_Length += Encoding.UTF8.GetBytes(value, 0, value.Length, m_Buffer, m_Length);
        }

        public void WriteBytes(byte[] data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            WriteInt32(data.Length);
            EnsureCapacity(data.Length);
            Array.Copy(data, 0, m_Buffer, m_Length, data.Length);
            m_Length += data.Length;
        }

        public void WriteInt32Array(int[] values)
        {
            if (values == null)
            {
                throw new ArgumentNullException(nameof(values));
            }

            WriteInt32(values.Length);
            for (int i = 0; i < values.Length; i++)
            {
                WriteInt32(values[i]);
            }
        }

        private void EnsureCapacity(int additional)
        {
            int required = m_Length + additional;
            if (required <= m_Buffer.Length)
            {
                return;
            }

            int newSize = m_Buffer.Length;
            while (newSize < required)
            {
                newSize *= 2;
            }

            var grown = new byte[newSize];
            Array.Copy(m_Buffer, grown, m_Length);
            m_Buffer = grown;
        }
    }
}
