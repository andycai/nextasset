using System.Collections.Generic;

namespace NextAsset.Utility
{
    /// <summary>路径工具：统一分隔符为正斜杠并折叠 . 与 .. 片段；不改变大小写。</summary>
    public static class PathUtility
    {
        public static string Normalize(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return path;
            }

            string unified = path.Replace('\\', '/');
            bool isAbsolute = unified[0] == '/';
            var segments = unified.Split('/');
            var stack = new List<string>(segments.Length);
            for (int i = 0; i < segments.Length; i++)
            {
                string segment = segments[i];
                if (segment.Length == 0 || segment == ".")
                {
                    continue;
                }

                if (segment == "..")
                {
                    if (stack.Count > 0 && stack[stack.Count - 1] != "..")
                    {
                        stack.RemoveAt(stack.Count - 1);
                    }
                    else if (!isAbsolute)
                    {
                        stack.Add(".."); // 相对路径无可弹出的片段时保留前导 ..；绝对路径不越过根。
                    }

                    continue;
                }

                stack.Add(segment);
            }

            string joined = string.Join("/", stack);
            return isAbsolute ? "/" + joined : joined;
        }
    }
}
