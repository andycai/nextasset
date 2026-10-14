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

        public PlatformFileAccess(IPlatformBridge bridge = null)
        {
            m_Bridge = bridge ?? new UnavailablePlatformBridge();
        }

        public bool Exists(string path)
        {
            return m_Bridge.Exists(PathUtility.Normalize(path));
        }

        public FileAccessResult<byte[]> ReadAllBytes(string path)
        {
            string normalized = PathUtility.Normalize(path);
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
            string normalized = PathUtility.Normalize(path);
            return m_Bridge.TryWriteAllBytes(normalized, data, out string error)
                ? FileAccessResult.Ok
                : FileAccessResult.Fail(Describe(error));
        }

        public FileAccessResult Delete(string path)
        {
            string normalized = PathUtility.Normalize(path);
            return m_Bridge.TryDelete(normalized, out string error)
                ? FileAccessResult.Ok
                : FileAccessResult.Fail(Describe(error));
        }

        public IReadOnlyList<string> ListFiles(string path)
        {
            string normalized = PathUtility.Normalize(path);
            if (!m_Bridge.TryListFiles(normalized, out string[] files, out _))
            {
                return Array.Empty<string>();
            }

            return files ?? Array.Empty<string>();
        }

        public FileAccessResult<long> GetSize(string path)
        {
            string normalized = PathUtility.Normalize(path);
            return m_Bridge.TryGetSize(normalized, out long size, out string error)
                ? FileAccessResult<long>.Ok(size)
                : FileAccessResult<long>.Fail(Describe(error));
        }

        private static string Describe(string error)
        {
            return string.IsNullOrEmpty(error) ? "平台文件接口调用失败" : error;
        }
    }
}
