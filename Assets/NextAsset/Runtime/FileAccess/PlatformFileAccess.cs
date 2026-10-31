using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Utility;

namespace NextAsset.FileAccess
{
    /// <summary>
    /// 平台接口来源：把平台文件接口转换为七方法语义，失败归一为失败结论并附带平台错误描述。
    /// 本类不引用任何平台 SDK 符号；具体平台调用委托给 <see cref="IPlatformBridge"/>。
    /// </summary>
    public sealed class PlatformFileAccess : IFileAccess
    {
        private readonly IPlatformBridge m_Bridge;
        private readonly string m_Prefix;

        public PlatformFileAccess(IPlatformBridge bridge = null, string packageName = null)
        {
            m_Bridge = bridge ?? new UnavailablePlatformBridge();
            if (packageName != null && (string.IsNullOrEmpty(packageName) || packageName == "." || packageName == ".." || packageName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0))
                throw new ArgumentException("包名必须是安全单段名", nameof(packageName));
            m_Prefix = packageName == null ? string.Empty : "NextAsset/" + packageName + "/";
        }

        public bool Exists(string path)
        {
            return TryResolve(path, out string resolved) && m_Bridge.Exists(resolved);
        }

        public FileAccessResult<byte[]> ReadAllBytes(string path)
        {
            if (!TryResolve(path, out string normalized)) return FileAccessResult<byte[]>.Fail("路径越出包目录");
            return m_Bridge.TryReadAllBytes(normalized, out byte[] data, out string error)
                ? FileAccessResult<byte[]>.Ok(data)
                : FileAccessResult<byte[]>.Fail(Describe(error));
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
            if (!TryResolve(path, out string normalized)) return FileAccessResult.Fail("路径越出包目录");
            return m_Bridge.TryWriteAllBytes(normalized, data, out string error)
                ? FileAccessResult.Ok
                : FileAccessResult.Fail(Describe(error));
        }

        public FileAccessResult Delete(string path)
        {
            if (!TryResolve(path, out string normalized)) return FileAccessResult.Fail("路径越出包目录");
            return m_Bridge.TryDelete(normalized, out string error)
                ? FileAccessResult.Ok
                : FileAccessResult.Fail(Describe(error));
        }

        public IReadOnlyList<string> ListFiles(string path)
        {
            if (!TryResolve(path, out string normalized)) return Array.Empty<string>();
            if (!m_Bridge.TryListFiles(normalized, out string[] files, out _))
            {
                return Array.Empty<string>();
            }

            if (string.IsNullOrEmpty(m_Prefix)) return files ?? Array.Empty<string>();
            var relative = new List<string>();
            foreach (string file in files ?? Array.Empty<string>())
            {
                string name = PathUtility.Normalize(file);
                if (name != null && name.StartsWith(m_Prefix, StringComparison.Ordinal))
                    relative.Add(name.Substring(m_Prefix.Length));
            }
            return relative;
        }

        public FileAccessResult<long> GetSize(string path)
        {
            if (!TryResolve(path, out string normalized)) return FileAccessResult<long>.Fail("路径越出包目录");
            return m_Bridge.TryGetSize(normalized, out long size, out string error)
                ? FileAccessResult<long>.Ok(size)
                : FileAccessResult<long>.Fail(Describe(error));
        }

        private bool TryResolve(string path, out string resolved)
        {
            string relative = PathUtility.Normalize(path ?? string.Empty);
            resolved = null;
            if (relative.StartsWith("/", StringComparison.Ordinal) || relative == ".."
                || relative.StartsWith("../", StringComparison.Ordinal) || relative.IndexOf(':') >= 0)
                return false;
            resolved = m_Prefix + relative;
            if (relative.Length == 0) resolved = resolved.TrimEnd('/');
            return true;
        }

        private static string Describe(string error)
        {
            return string.IsNullOrEmpty(error) ? "平台文件接口调用失败" : error;
        }
    }
}
