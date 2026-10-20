using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using NextAsset.Editor.Collector;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 资源依赖缓存库：以「资源路径 + 资源文件 + meta 文件 + 目标平台 + 资源导入器版本」的哈希为键，
    /// 缓存该资源的直接依赖列表。键不变时直接命中，省掉一次 AssetDatabase 依赖查询。
    /// 与 YooAsset 的 AssetDependencyDatabase 同语义：只缓存可复算的事实，命中与否都不改变收集结果。
    /// </summary>
    public sealed class AssetDependencyDatabase
    {
        private const string FileVersion = "1.0";

        private readonly Dictionary<string, string[]> m_Dependencies = new Dictionary<string, string[]>(StringComparer.Ordinal);
        private string m_FilePath = string.Empty;
        private bool m_Dirty;

        /// <summary>命中次数与未命中次数，供构建日志展示。</summary>
        public int HitCount { get; private set; }

        public int MissCount { get; private set; }

        /// <summary>从磁盘读取依赖库；文件缺失或版本不符时以空库启动。</summary>
        public void Load(string filePath)
        {
            m_FilePath = filePath ?? string.Empty;
            m_Dependencies.Clear();
            m_Dirty = false;
            if (string.IsNullOrEmpty(m_FilePath) || !File.Exists(m_FilePath))
            {
                return;
            }

            try
            {
                using (var stream = File.OpenRead(m_FilePath))
                using (var reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    if (reader.ReadString() != FileVersion)
                    {
                        return;
                    }

                    int count = reader.ReadInt32();
                    for (int i = 0; i < count; i++)
                    {
                        string key = reader.ReadString();
                        int dependencies = reader.ReadInt32();
                        var values = new string[dependencies];
                        for (int d = 0; d < dependencies; d++)
                        {
                            values[d] = reader.ReadString();
                        }

                        m_Dependencies[key] = values;
                    }
                }
            }
            catch (Exception exception) when (exception is IOException || exception is EndOfStreamException
                || exception is System.Runtime.Serialization.SerializationException)
            {
                // 缓存文件损坏不是构建失败的理由：丢弃缓存重新计算即可。
                m_Dependencies.Clear();
                m_Dirty = true;
            }
        }

        /// <summary>把依赖库写回磁盘；没有变化时不写，避免每次构建都产生写盘。</summary>
        public void Save()
        {
            if (!m_Dirty || string.IsNullOrEmpty(m_FilePath))
            {
                return;
            }

            string directory = Path.GetDirectoryName(m_FilePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using (var stream = File.Create(m_FilePath))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(FileVersion);
                writer.Write(m_Dependencies.Count);
                foreach (KeyValuePair<string, string[]> pair in m_Dependencies)
                {
                    writer.Write(pair.Key);
                    writer.Write(pair.Value.Length);
                    for (int i = 0; i < pair.Value.Length; i++)
                    {
                        writer.Write(pair.Value[i]);
                    }
                }
            }

            m_Dirty = false;
        }

        /// <summary>取依赖：缓存键命中即返回缓存值，否则调用回源函数并写入缓存。</summary>
        public IReadOnlyList<string> GetDependencies(string assetPath, Func<string, string> keyOf, Func<string, IReadOnlyList<string>> resolve)
        {
            if (string.IsNullOrEmpty(assetPath) || keyOf == null || resolve == null)
            {
                return Array.Empty<string>();
            }

            string key = keyOf(assetPath);
            if (!string.IsNullOrEmpty(key) && m_Dependencies.TryGetValue(key, out string[] cached))
            {
                HitCount++;
                return cached;
            }

            MissCount++;
            IReadOnlyList<string> resolved = resolve(assetPath);
            var values = new string[resolved != null ? resolved.Count : 0];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = resolved[i];
            }

            if (!string.IsNullOrEmpty(key))
            {
                m_Dependencies[key] = values;
                m_Dirty = true;
            }

            return values;
        }

        /// <summary>由资源路径与磁盘状态算出缓存键；用于判定「资源是否可能已变化」。</summary>
        public static string ComputeKey(string assetPath, string target, string importerVersion)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(assetPath.Length + 64);
            builder.Append(assetPath).Append('|').Append(target).Append('|').Append(importerVersion ?? string.Empty);
            builder.Append('|').Append(FileStamp(assetPath));
            builder.Append('|').Append(FileStamp(assetPath + ".meta"));
            return Hash(builder.ToString());
        }

        private static string FileStamp(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return "-";
            }

            var info = new FileInfo(path);
            return info.Length.ToString() + "@" + info.LastWriteTimeUtc.Ticks.ToString();
        }

        private static string Hash(string value)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(value));
                var builder = new StringBuilder(bytes.Length * 2);
                for (int i = 0; i < bytes.Length; i++)
                {
                    builder.Append(bytes[i].ToString("x2"));
                }

                return builder.ToString();
            }
        }
    }
}
