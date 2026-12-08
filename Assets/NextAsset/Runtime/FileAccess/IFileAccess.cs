using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Utility;

namespace NextAsset.FileAccess
{
    /// <summary>通用操作结果：只表达成功与错误描述，用于写入与删除。</summary>
    public readonly struct FileAccessResult
    {
        public bool Success { get; }

        public string Error { get; }

        public FileAccessResult(bool success, string error)
        {
            Success = success;
            Error = success ? string.Empty : (error ?? string.Empty);
        }

        public static readonly FileAccessResult Ok = new FileAccessResult(true, null);

        public static FileAccessResult Fail(string error)
        {
            return new FileAccessResult(false, error);
        }
    }

    /// <summary>带数据的结果：整体读取、流式读取与查询大小。</summary>
    public readonly struct FileAccessResult<T>
    {
        public bool Success { get; }

        public T Value { get; }

        public string Error { get; }

        public FileAccessResult(bool success, T value, string error)
        {
            Success = success;
            Value = value;
            Error = success ? string.Empty : (error ?? string.Empty);
        }

        public static FileAccessResult<T> Ok(T value)
        {
            return new FileAccessResult<T>(true, value, null);
        }

        public static FileAccessResult<T> Fail(string error)
        {
            return new FileAccessResult<T>(false, default, error);
        }
    }

    /// <summary>
    /// 统一文件访问接口：存在性判断、整体读取、流式读取、写入、删除、列目录、查询大小。
    /// 所有实现的方法入口先做路径规整；不支持的能力返回失败结论而不抛异常。
    /// </summary>
    public interface IFileAccess
    {
        bool Exists(string path);

        FileAccessResult<byte[]> ReadAllBytes(string path);

        FileAccessResult<Stream> OpenRead(string path);

        FileAccessResult WriteAllBytes(string path, byte[] data);

        FileAccessResult Delete(string path);

        IReadOnlyList<string> ListFiles(string path);

        FileAccessResult<long> GetSize(string path);
    }

    /// <summary>
    /// 物理目录来源的共享基类：统一路径规整与根目录内定位，并提供只读能力实现。
    /// 可写来源覆写写入与删除；只读来源沿用基类的失败默认实现。
    /// </summary>
    public abstract class FileAccessBase : IFileAccess, IPhysicalPathProvider
    {
        /// <summary>路径越出来源根目录时的统一失败描述。</summary>
        protected const string EscapeError = "路径越出来源根目录";

        /// <summary>只读来源拒绝写入与删除时的失败描述。</summary>
        protected const string ReadOnlyError = "只读来源不支持该操作";

        /// <summary>路径规整后定位到来源根目录内的物理路径；越界或非法时返回失败描述。</summary>
        protected abstract bool TryResolve(string path, out string resolved, out string error);

        /// <summary>
        /// 物理目录来源天然能给出物理路径：引擎按路径读包体时用它，省掉「整包读进托管数组」。
        /// 走的是与读取同一套规整逻辑，越界或非法一律返回失败。
        /// </summary>
        public bool TryGetPhysicalPath(string path, out string fullPath, out string error)
        {
            return TryResolve(path, out fullPath, out error);
        }

        public bool Exists(string path)
        {
            return TryResolve(path, out string resolved, out _) && File.Exists(resolved);
        }

        public virtual FileAccessResult<byte[]> ReadAllBytes(string path)
        {
            if (!TryResolve(path, out string resolved, out string error))
            {
                return FileAccessResult<byte[]>.Fail(error);
            }

            if (!File.Exists(resolved))
            {
                return FileAccessResult<byte[]>.Fail(MissingError(path));
            }

            try
            {
                return FileAccessResult<byte[]>.Ok(File.ReadAllBytes(resolved));
            }
            catch (Exception exception)
            {
                return FileAccessResult<byte[]>.Fail(exception.Message);
            }
        }

        public virtual FileAccessResult<Stream> OpenRead(string path)
        {
            if (!TryResolve(path, out string resolved, out string error))
            {
                return FileAccessResult<Stream>.Fail(error);
            }

            if (!File.Exists(resolved))
            {
                return FileAccessResult<Stream>.Fail(MissingError(path));
            }

            try
            {
                return FileAccessResult<Stream>.Ok(File.OpenRead(resolved));
            }
            catch (Exception exception)
            {
                return FileAccessResult<Stream>.Fail(exception.Message);
            }
        }

        public virtual FileAccessResult WriteAllBytes(string path, byte[] data)
        {
            return FileAccessResult.Fail(ReadOnlyError);
        }

        public virtual FileAccessResult Delete(string path)
        {
            return FileAccessResult.Fail(ReadOnlyError);
        }

        /// <summary>
        /// 列出来源内的文件。空路径、"." 与 "/" 均表示来源根目录——清理缓存需要枚举整个来源，
        /// 而这不该迫使调用方知道根目录的内部表示。
        /// </summary>
        public IReadOnlyList<string> ListFiles(string path)
        {
            string normalized = PathUtility.Normalize(path);
            bool atRoot = string.IsNullOrEmpty(normalized);
            string resolved;
            if (atRoot)
            {
                resolved = RootPath;
                if (string.IsNullOrEmpty(resolved))
                {
                    return Array.Empty<string>();
                }
            }
            else if (!TryResolve(path, out resolved, out _))
            {
                return Array.Empty<string>();
            }

            if (!Directory.Exists(resolved))
            {
                return Array.Empty<string>();
            }

            try
            {
                return Directory.GetFiles(resolved);
            }
            catch (Exception)
            {
                return Array.Empty<string>();
            }
        }

        public FileAccessResult<long> GetSize(string path)
        {
            if (!TryResolve(path, out string resolved, out string error))
            {
                return FileAccessResult<long>.Fail(error);
            }

            if (!File.Exists(resolved))
            {
                return FileAccessResult<long>.Fail(MissingError(path));
            }

            try
            {
                return FileAccessResult<long>.Ok(new FileInfo(resolved).Length);
            }
            catch (Exception exception)
            {
                return FileAccessResult<long>.Fail(exception.Message);
            }
        }

        /// <summary>来源根目录的物理路径；没有物理根的来源返回空串。</summary>
        protected virtual string RootPath => string.Empty;

        /// <summary>把来源内相对路径规整并定位到 <paramref name="root"/> 之下；越出根目录返回失败。</summary>
        protected static bool TryResolveUnderRoot(string root, string path, out string resolved, out string error)
        {
            resolved = null;
            string normalized = PathUtility.Normalize(path);
            if (string.IsNullOrEmpty(normalized))
            {
                error = "路径为空";
                return false;
            }

            if (Path.IsPathRooted(normalized))
            {
                error = EscapeError;
                return false;
            }

            string rootFull = Path.GetFullPath(root);
            string candidate = Path.GetFullPath(Path.Combine(rootFull, normalized));
            if (!IsInsideRoot(rootFull, candidate))
            {
                error = EscapeError;
                return false;
            }

            resolved = candidate;
            error = string.Empty;
            return true;
        }

        private static bool IsInsideRoot(string rootFull, string candidate)
        {
            if (string.Equals(candidate, rootFull, StringComparison.Ordinal))
            {
                return true;
            }

            bool rootHasSeparator = rootFull.EndsWith("/", StringComparison.Ordinal)
                || rootFull.EndsWith("\\", StringComparison.Ordinal);
            string prefix = rootHasSeparator ? rootFull : rootFull + Path.DirectorySeparatorChar;
            return candidate.StartsWith(prefix, StringComparison.Ordinal);
        }

        private static string MissingError(string path)
        {
            return "文件不存在: " + PathUtility.Normalize(path);
        }
    }
}
