using System.Collections.Generic;
using System.Text;
using NextAsset.Utility;
using NUnit.Framework;

namespace NextAsset.Foundation.Tests
{
    [TestFixture]
    public class UtilityTests
    {
        // AC-14 / REQ-12：定长整数、字符串与数组写入后读回，逐项相等；长度与格式计算一致。
        [Test]
        public void BufferRoundTrip_PreservesWrittenValues()
        {
            sbyte i8 = -123;
            byte u8 = 200;
            short i16 = -12345;
            ushort u16 = 54321;
            int i32 = -123456789;
            uint u32 = 3000000000u;
            long i64 = -123456789012345L;
            ulong u64 = 18000000000000000000ul;
            string text = "NextAsset 基础工具 \"quoted\"\n换行";
            byte[] bytes = { 1, 2, 3, 0xFF, 0x00, 0x80 };
            int[] ints = { -1, 0, 7, int.MinValue, int.MaxValue };

            var writer = new BufferWriter();
            writer.WriteInt8(i8);
            writer.WriteUInt8(u8);
            writer.WriteInt16(i16);
            writer.WriteUInt16(u16);
            writer.WriteInt32(i32);
            writer.WriteUInt32(u32);
            writer.WriteInt64(i64);
            writer.WriteUInt64(u64);
            writer.WriteString(text);
            writer.WriteBytes(bytes);
            writer.WriteInt32Array(ints);

            byte[] data = writer.ToArray();
            int expectedLength = 30 // 定长整数：1+1+2+2+4+4+8+8
                + 4 + Encoding.UTF8.GetByteCount(text) // 长度前缀字符串
                + 4 + bytes.Length // 长度前缀字节数组
                + 4 + ints.Length * 4; // 长度前缀整数数组
            Assert.AreEqual(expectedLength, data.Length);

            var reader = new BufferReader(data);
            Assert.IsTrue(reader.TryReadInt8(out sbyte r8)); Assert.AreEqual(i8, r8);
            Assert.IsTrue(reader.TryReadUInt8(out byte ru8)); Assert.AreEqual(u8, ru8);
            Assert.IsTrue(reader.TryReadInt16(out short r16)); Assert.AreEqual(i16, r16);
            Assert.IsTrue(reader.TryReadUInt16(out ushort ru16)); Assert.AreEqual(u16, ru16);
            Assert.IsTrue(reader.TryReadInt32(out int r32)); Assert.AreEqual(i32, r32);
            Assert.IsTrue(reader.TryReadUInt32(out uint ru32)); Assert.AreEqual(u32, ru32);
            Assert.IsTrue(reader.TryReadInt64(out long r64)); Assert.AreEqual(i64, r64);
            Assert.IsTrue(reader.TryReadUInt64(out ulong ru64)); Assert.AreEqual(u64, ru64);
            Assert.IsTrue(reader.TryReadString(out string rText)); Assert.AreEqual(text, rText);
            Assert.IsTrue(reader.TryReadBytes(out byte[] rBytes)); Assert.AreEqual(bytes, rBytes);
            Assert.IsTrue(reader.TryReadInt32Array(out int[] rInts)); Assert.AreEqual(ints, rInts);
            Assert.AreEqual(data.Length, reader.Position, "游标应推进到末尾");
            Assert.AreEqual(0, reader.Remaining);
        }

        // REQ-12：小端字节序固定（int32 -1 的首字节为 0xFF）。
        [Test]
        public void BufferWriter_UsesLittleEndian()
        {
            var writer = new BufferWriter();
            writer.WriteInt32(1);
            writer.WriteInt32(-1);
            byte[] data = writer.ToArray();

            Assert.AreEqual(new byte[] { 1, 0, 0, 0 }, data[..4]);
            Assert.AreEqual(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, data[4..8]);
        }

        // REQ-12 / T-03：对截断序列读取返回失败并置错误描述。
        [Test]
        public void BufferReader_TruncatedData_ReturnsFailureWithError()
        {
            var writer = new BufferWriter();
            writer.WriteInt32(42);
            writer.WriteString("hello");
            byte[] data = writer.ToArray();

            var reader = new BufferReader(data, 0, data.Length - 2); // 截去字符串尾部。
            Assert.IsTrue(reader.TryReadInt32(out _));
            Assert.IsFalse(reader.TryReadString(out _), "截断的字符串应读取失败");
            Assert.IsNotEmpty(reader.Error);
        }

        [Test]
        public void BufferReader_OversizedCount_Fails()
        {
            var reader = new BufferReader(new byte[] { 1, 2, 3 });
            Assert.IsFalse(reader.TryReadInt64(out _));
            Assert.IsNotEmpty(reader.Error);
        }

        // 损坏数据中的巨大数组计数：先按剩余字节判定失败，不得触发超大分配。
        [Test]
        public void BufferReader_HugeArrayCount_FailsWithoutAllocation()
        {
            var writer = new BufferWriter();
            writer.WriteInt32(int.MaxValue); // 合法 int32 前缀，但远超任何剩余字节数。
            var reader = new BufferReader(writer.ToArray());

            Assert.IsFalse(reader.TryReadInt32Array(out _));
            Assert.IsNotEmpty(reader.Error);

            var byteReader = new BufferReader(writer.ToArray());
            Assert.IsFalse(byteReader.TryReadBytes(out _));
            Assert.IsNotEmpty(byteReader.Error);
        }

        // AC-15 / REQ-13：空、单字节与长序列的 CRC32 与标准参考值一致。
        [Test]
        public void Crc32_MatchesStandardReferenceValues()
        {
            Assert.AreEqual(0x00000000u, CRC32.Compute(new byte[0]));
            Assert.AreEqual(0xE8B7BE43u, CRC32.Compute(Encoding.ASCII.GetBytes("a")));
            Assert.AreEqual(0xD202EF8Du, CRC32.Compute(new byte[] { 0x00 }));
            Assert.AreEqual(0xCBF43926u, CRC32.Compute(Encoding.ASCII.GetBytes("123456789")));

            byte[] longSequence = new byte[256];
            for (int i = 0; i < longSequence.Length; i++)
            {
                longSequence[i] = (byte)i;
            }
            Assert.AreEqual(0x29058C73u, CRC32.Compute(longSequence));
        }

        // REQ-13：增量更新与单次计算结果一致。
        [Test]
        public void Crc32_IncrementalUpdate_MatchesSingleCompute()
        {
            byte[] data = Encoding.ASCII.GetBytes("NextAsset incremental crc32 check");

            uint incremental = 0;
            incremental = CRC32.Update(incremental, data, 0, 7);
            incremental = CRC32.Update(incremental, data, 7, 13);
            incremental = CRC32.Update(incremental, data, 20, data.Length - 20);

            Assert.AreEqual(CRC32.Compute(data), incremental);
        }

        // T-05：混用分隔符的等价路径规整后相等。
        [Test]
        public void PathNormalize_MixedSeparators_ProduceEqualResults()
        {
            Assert.AreEqual(
                PathUtility.Normalize("Assets/NextAsset//Runtime/./Utility"),
                PathUtility.Normalize("Assets\\NextAsset\\Runtime\\Utility"));
            Assert.AreEqual("Assets/NextAsset/Runtime/Utility", PathUtility.Normalize("Assets\\NextAsset\\Runtime\\Utility"));
        }

        // T-05：折叠 . 与 .. 片段，保留大小写与前导分隔符。
        [Test]
        public void PathNormalize_FoldsRelativeSegments()
        {
            Assert.AreEqual("Assets/Settings/URP.asset", PathUtility.Normalize("Assets/Scenes/../Settings/./URP.asset"));
            Assert.AreEqual("a/c/d", PathUtility.Normalize("a/b/../c/./d"));
            Assert.AreEqual("/b", PathUtility.Normalize("/a/../b"));
            Assert.AreEqual("Assets/CAPS/lower", PathUtility.Normalize("Assets/CAPS/lower"), "不得改变大小写");
        }

        // REQ-14 / T-05：低于最低级别的日志不产生输出，达到级别的输出带模块名前缀。
        [Test]
        public void Logger_FiltersByMinimumLevel_AndPrefixesModule()
        {
            var lines = new List<string>();
            var logger = new NextLogger("NextAsset", ELogLevel.Warning, (level, line) => lines.Add(line));

            Assert.IsFalse(logger.IsEnabled(ELogLevel.Debug));
            Assert.IsFalse(logger.IsEnabled(ELogLevel.Info));
            Assert.IsTrue(logger.IsEnabled(ELogLevel.Warning));
            Assert.IsTrue(logger.IsEnabled(ELogLevel.Error));

            logger.Debug("hidden-debug");
            logger.Info("hidden-info");
            Assert.AreEqual(0, lines.Count, "低于最低级别的日志不得输出");

            logger.Warning("visible-warning");
            logger.Error("visible-error");
            Assert.AreEqual(2, lines.Count);
            StringAssert.Contains("NextAsset", lines[0]);
            StringAssert.Contains("visible-warning", lines[0]);
        }

        // T-06：默认构造的设置字段等于设计默认值。
        [Test]
        public void Settings_Defaults_MatchDesignValues()
        {
            var settings = NextAssetSettings.Default;
            Assert.AreEqual(8, settings.TotalSlots);
            Assert.AreEqual(2, settings.VipReservedSlots);
            Assert.AreEqual(1, settings.DiskLoadReservedSlots);
            Assert.AreEqual(5.0, settings.AgingIntervalSeconds);
            Assert.AreEqual(100, settings.AgingBoostPerStep);
            Assert.AreEqual(900, settings.AgingMaxBoost);
            Assert.AreEqual(ELogLevel.Warning, settings.LogLevel);
        }

        // T-06：越界构造（预留大于总数）抛出可预期异常。
        [Test]
        public void Settings_ReservedSlotsExceedingTotal_Throws()
        {
            Assert.Throws<System.ArgumentException>(
                () => new NextAssetSettings(2, 2, 1, 5.0, 100, 900, ELogLevel.Warning));
        }
    }
}
