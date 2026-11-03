using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NextAsset.FileAccess.Tests
{
    /// <summary>测试用内存来源替身：实现七方法契约，不触碰文件系统。</summary>
    public sealed class StubFileAccess : IFileAccess
    {
        private readonly Dictionary<string, byte[]> m_Files = new Dictionary<string, byte[]>();

        public bool Exists(string path)
        {
            return m_Files.ContainsKey(Normalize(path));
        }

        public FileAccessResult<byte[]> ReadAllBytes(string path)
        {
            if (!m_Files.TryGetValue(Normalize(path), out byte[] data))
            {
                return FileAccessResult<byte[]>.Fail("stub: file not found: " + path);
            }

            return FileAccessResult<byte[]>.Ok((byte[])data.Clone());
        }

        public FileAccessResult<Stream> OpenRead(string path)
        {
            var read = ReadAllBytes(path);
            return read.Success
                ? FileAccessResult<Stream>.Ok(new MemoryStream(read.Value, writable: false))
                : FileAccessResult<Stream>.Fail(read.Error);
        }

        public FileAccessResult WriteAllBytes(string path, byte[] data)
        {
            if (data == null)
            {
                return FileAccessResult.Fail("stub: data is null");
            }

            m_Files[Normalize(path)] = (byte[])data.Clone();
            return FileAccessResult.Ok;
        }

        public FileAccessResult Delete(string path)
        {
            return m_Files.Remove(Normalize(path))
                ? FileAccessResult.Ok
                : FileAccessResult.Fail("stub: file not found: " + path);
        }

        public IReadOnlyList<string> ListFiles(string path)
        {
            string directory = Normalize(path);
            string prefix = string.IsNullOrEmpty(directory) ? string.Empty : directory + "/";
            return m_Files.Keys
                .Where(key => key.StartsWith(prefix) && key.IndexOf('/', prefix.Length) < 0)
                .OrderBy(key => key)
                .ToArray();
        }

        public FileAccessResult<long> GetSize(string path)
        {
            return m_Files.TryGetValue(Normalize(path), out byte[] data)
                ? FileAccessResult<long>.Ok(data.Length)
                : FileAccessResult<long>.Fail("stub: file not found: " + path);
        }

        private static string Normalize(string path)
        {
            return string.IsNullOrEmpty(path) ? string.Empty : path.Replace('\\', '/').Trim('/');
        }
    }
}
