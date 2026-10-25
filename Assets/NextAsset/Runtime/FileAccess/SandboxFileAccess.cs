using System;
using System.IO;
using NextAsset.Utility;

namespace NextAsset.FileAccess
{
    /// <summary>
    /// 沙盒可写来源：在根目录下提供全部七项能力，并拒绝越出根目录的路径。
    /// 额外提供物理路径解析与移动能力，供下载走「直接落盘」而不是「整包驻留内存」。
    /// </summary>
    public sealed class SandboxFileAccess : FileAccessBase, IPhysicalPathProvider, IFileMover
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

        /// <summary>基类列举根目录时需要物理根路径。</summary>
        protected override string RootPath => m_RootPath;

        protected override bool TryResolve(string path, out string resolved, out string error)
        {
            return TryResolveUnderRoot(m_RootPath, path, out resolved, out error);
        }

        /// <summary>沙盒底层就是本机文件系统，可直接给出绝对路径供流式写盘。</summary>
        public bool TryGetPhysicalPath(string path, out string fullPath, out string error)
        {
            return TryResolve(path, out fullPath, out error);
        }

        /// <summary>同根目录内移动文件；跨设备时回落到复制加删除，保证语义是「移动或失败」。</summary>
        public FileAccessResult Move(string sourcePath, string destinationPath)
        {
            if (!TryResolve(sourcePath, out string source, out string sourceError))
            {
                return FileAccessResult.Fail(sourceError);
            }

            if (!TryResolve(destinationPath, out string destination, out string destinationError))
            {
                return FileAccessResult.Fail(destinationError);
            }

            try
            {
                if (!File.Exists(source))
                {
                    return FileAccessResult.Fail("文件不存在: " + PathUtility.Normalize(sourcePath));
                }

                string directory = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.Move(source, destination);
                return FileAccessResult.Ok;
            }
            catch (Exception exception)
            {
                return FileAccessResult.Fail(exception.Message);
            }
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
