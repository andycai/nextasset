using System;
using System.Collections.Generic;
using System.IO;

namespace NextAsset.Editor.Collector
{
    /// <summary>
    /// 显式映射文件读取：每行「资源路径=寻址键」，空行与 # 开头的行忽略。
    /// 文件缺失返回 null（由收集主流程判定 MissingMappingFile）；内容非法直接抛出，避免静默使用半份映射。
    /// </summary>
    public static class CollectorMappingFile
    {
        public const char Separator = '=';

        /// <summary>按工程相对路径读取映射；文件不存在时返回 null。</summary>
        public static IReadOnlyDictionary<string, string> Load(string projectRoot, string mappingFilePath)
        {
            if (string.IsNullOrEmpty(mappingFilePath))
            {
                return null;
            }

            string fullPath = Path.IsPathRooted(mappingFilePath)
                ? mappingFilePath
                : Path.Combine(projectRoot ?? string.Empty, mappingFilePath);
            if (!File.Exists(fullPath))
            {
                return null;
            }

            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            string[] lines = File.ReadAllLines(fullPath);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                int separator = line.IndexOf(Separator);
                if (separator <= 0 || separator == line.Length - 1)
                {
                    throw new InvalidDataException(
                        "映射文件第 " + (i + 1) + " 行不是「资源路径=寻址键」: " + mappingFilePath);
                }

                string assetPath = line.Substring(0, separator).Trim();
                string address = line.Substring(separator + 1).Trim();
                if (assetPath.Length == 0 || address.Length == 0)
                {
                    throw new InvalidDataException(
                        "映射文件第 " + (i + 1) + " 行存在空字段: " + mappingFilePath);
                }

                map[assetPath] = address;
            }

            return map;
        }
    }
}
