using System.IO;
using UnityEngine;

namespace NextAsset.FileAccess
{
    /// <summary>编辑器工程目录来源：按工程相对路径读取资源文件，只读。</summary>
    public sealed class EditorFileAccess : FileAccessBase
    {
        private readonly string m_ProjectRoot;

        public EditorFileAccess(string projectRoot = null)
        {
            m_ProjectRoot = string.IsNullOrEmpty(projectRoot) ? ResolveProjectRoot() : projectRoot;
        }

        protected override bool TryResolve(string path, out string resolved, out string error)
        {
            return TryResolveUnderRoot(m_ProjectRoot, path, out resolved, out error);
        }

        private static string ResolveProjectRoot()
        {
            return Path.GetDirectoryName(Application.dataPath);
        }
    }
}
