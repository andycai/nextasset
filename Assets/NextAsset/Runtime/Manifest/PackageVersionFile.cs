using System;
using System.IO;

namespace NextAsset.Manifest
{
    /// <summary>单行文本文件的读取结论：找到、缺失或内容为空。</summary>
    public enum EFileReadStatus
    {
        Found,
        NotFound,
        Empty,
    }

    /// <summary>版本记录与包哈希文件读写：写入覆盖为单行文本；缺失返回未找到，内容为空返回失败结论。</summary>
    public static class PackageVersionFile
    {
        public static void WriteVersion(string filePath, string version)
        {
            WriteLine(filePath, version);
        }

        public static EFileReadStatus TryReadVersion(string filePath, out string version)
        {
            return TryReadLine(filePath, out version);
        }

        public static void WriteHash(string filePath, string hash)
        {
            WriteLine(filePath, hash);
        }

        public static EFileReadStatus TryReadHash(string filePath, out string hash)
        {
            return TryReadLine(filePath, out hash);
        }

        private static void WriteLine(string filePath, string content)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("文件路径不得为空", nameof(filePath));
            }

            if (content == null)
            {
                throw new ArgumentNullException(nameof(content));
            }

            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(filePath, content + "\n");
        }

        private static EFileReadStatus TryReadLine(string filePath, out string content)
        {
            content = null;
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("文件路径不得为空", nameof(filePath));
            }

            if (!File.Exists(filePath))
            {
                return EFileReadStatus.NotFound;
            }

            string text = File.ReadAllText(filePath).Trim();
            if (text.Length == 0)
            {
                return EFileReadStatus.Empty;
            }

            content = text;
            return EFileReadStatus.Found;
        }
    }
}
