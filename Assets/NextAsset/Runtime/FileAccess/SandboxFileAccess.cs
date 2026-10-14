using System;
using System.IO;
using NextAsset.Utility;

namespace NextAsset.FileAccess
{
    /// <summary>沙盒可写来源：在根目录下提供全部七项能力，并拒绝越出根目录的路径。</summary>
    public sealed class SandboxFileAccess : FileAccessBase
    {
        private readonly string m_RootPath;
        private readonly string m_PackageName;
        private IBundleDecryptor m_Decryptor;

        public SandboxFileAccess(string rootPath, string packageName = null)
        {
            m_RootPath = rootPath;
            m_PackageName = packageName;
        }

        /// <summary>挂载包解密逻辑；未挂载时读取原始字节。</summary>
        public void SetDecryptor(IBundleDecryptor decryptor)
        {
            m_Decryptor = decryptor;
        }

        protected override bool TryResolve(string path, out string resolved, out string error)
        {
            return TryResolveUnderRoot(m_RootPath, path, out resolved, out error);
        }

        public override FileAccessResult WriteAllBytes(string path, byte[] data)
        {
            if (data == null)
            {
                return FileAccessResult.Fail("写入数据为空");
            }

            if (!TryResolve(path, out string resolved, out string error))
            {
                return FileAccessResult.Fail(error);
            }

            try
            {
                string directory = Path.GetDirectoryName(resolved);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllBytes(resolved, data);
                return FileAccessResult.Ok;
            }
            catch (Exception exception)
            {
                return FileAccessResult.Fail(exception.Message);
            }
        }

        public override FileAccessResult Delete(string path)
        {
            if (!TryResolve(path, out string resolved, out string error))
            {
                return FileAccessResult.Fail(error);
            }

            try
            {
                if (!File.Exists(resolved))
                {
                    return FileAccessResult.Fail("文件不存在: " + PathUtility.Normalize(path));
                }

                File.Delete(resolved);
                return FileAccessResult.Ok;
            }
            catch (Exception exception)
            {
                return FileAccessResult.Fail(exception.Message);
            }
        }

        public override FileAccessResult<byte[]> ReadAllBytes(string path)
        {
            var raw = base.ReadAllBytes(path);
            if (!raw.Success || m_Decryptor == null)
            {
                return raw;
            }

            return TryDecrypt(raw.Value, out byte[] plain, out string error)
                ? FileAccessResult<byte[]>.Ok(plain)
                : FileAccessResult<byte[]>.Fail(DecryptError(error));
        }

        public override FileAccessResult<Stream> OpenRead(string path)
        {
            if (m_Decryptor == null)
            {
                return base.OpenRead(path);
            }

            var raw = base.ReadAllBytes(path);
            if (!raw.Success)
            {
                return FileAccessResult<Stream>.Fail(raw.Error);
            }

            return TryDecrypt(raw.Value, out byte[] plain, out string error)
                ? FileAccessResult<Stream>.Ok(new MemoryStream(plain, writable: false))
                : FileAccessResult<Stream>.Fail(DecryptError(error));
        }

        private bool TryDecrypt(byte[] cipher, out byte[] plain, out string error)
        {
            if (m_Decryptor.TryDecrypt(m_PackageName, cipher, out plain, out error))
            {
                return true;
            }

            plain = null;
            if (string.IsNullOrEmpty(error))
            {
                error = "未提供失败原因";
            }

            return false;
        }

        private static string DecryptError(string error)
        {
            return "包解密失败: " + error;
        }
    }
}
