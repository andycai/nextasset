using System;
using System.Collections.Generic;
using NextAsset.Utility;

namespace NextAsset.EditorBridge
{
    /// <summary>模拟清单缓存文件格式：魔数、格式版本、包名、清单字节与资源时间戳集合。</summary>
    public static class SimulateManifestCacheFormat
    {
        public const int Magic = 0x4E41534D;

        public const int FormatVersion = 1;

        public const string Extension = ".nasim";

        /// <summary>由包名得到安全的缓存文件名。</summary>
        public static string GetFileName(string bundleName)
        {
            string safe = string.IsNullOrEmpty(bundleName) ? "bundle" : bundleName;
            return safe.Replace('/', '_').Replace('\\', '_') + Extension;
        }

        public static byte[] Write(
            string bundleName,
            byte[] manifestBytes,
            IReadOnlyList<KeyValuePair<string, long>> stamps)
        {
            if (manifestBytes == null)
            {
                throw new ArgumentNullException(nameof(manifestBytes));
            }

            var writer = new BufferWriter();
            writer.WriteInt32(Magic);
            writer.WriteInt32(FormatVersion);
            writer.WriteString(bundleName ?? string.Empty);
            writer.WriteBytes(manifestBytes);

            var sorted = new List<KeyValuePair<string, long>>(stamps ?? Array.Empty<KeyValuePair<string, long>>());
            sorted.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key));
            writer.WriteInt32(sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
            {
                writer.WriteString(sorted[i].Key ?? string.Empty);
                writer.WriteInt64(sorted[i].Value);
            }

            return writer.ToArray();
        }

        public static bool TryRead(
            byte[] data,
            out string bundleName,
            out byte[] manifestBytes,
            out List<KeyValuePair<string, long>> stamps,
            out string error)
        {
            bundleName = null;
            manifestBytes = null;
            stamps = new List<KeyValuePair<string, long>>();
            if (data == null)
            {
                error = "缓存字节序列为空";
                return false;
            }

            var reader = new BufferReader(data);
            if (!reader.TryReadInt32(out int magic) || magic != Magic)
            {
                error = "缓存魔数不正确";
                return false;
            }

            if (!reader.TryReadInt32(out int formatVersion) || formatVersion != FormatVersion)
            {
                error = "不支持的缓存格式版本 " + formatVersion;
                return false;
            }

            if (!reader.TryReadString(out bundleName) || !reader.TryReadBytes(out manifestBytes))
            {
                error = "缓存缺少包名或清单字节：" + reader.Error;
                return false;
            }

            if (!reader.TryReadInt32(out int count) || count < 0 || count > reader.Remaining)
            {
                error = "缓存时间戳数量非法：" + reader.Error;
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                if (!reader.TryReadString(out string path) || !reader.TryReadInt64(out long ticks))
                {
                    error = "缓存时间戳条目 " + i + " 读取失败：" + reader.Error;
                    return false;
                }

                stamps.Add(new KeyValuePair<string, long>(path, ticks));
            }

            error = string.Empty;
            return true;
        }

        /// <summary>全部时间戳与来源当前值一致时视为命中；空集合视为失效。</summary>
        public static bool IsFresh(IReadOnlyList<KeyValuePair<string, long>> stamps, Func<string, long> timestampProvider)
        {
            if (stamps == null || stamps.Count == 0 || timestampProvider == null)
            {
                return false;
            }

            for (int i = 0; i < stamps.Count; i++)
            {
                if (stamps[i].Value != timestampProvider(stamps[i].Key))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
