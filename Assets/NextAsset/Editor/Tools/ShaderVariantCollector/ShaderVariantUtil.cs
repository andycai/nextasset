using System;
using System.Reflection;
using UnityEditor;

namespace NextAsset.Editor.Tools
{
    /// <summary>
    /// 「当前着色器变体集合」的反射入口：Unity 只把这组能力暴露给引擎内部，
    /// 变体收集器只能借用同一份实现，不能自己造一份记录。
    ///
    /// 找不到方法时直接抛出带方法名的异常，而不是静默返回 0——
    /// 一次「收集成功但变体为空」比版本不兼容更难查。
    /// </summary>
    public static class ShaderVariantUtil
    {
        private const BindingFlags StaticFlags =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static void ClearCurrentShaderVariantCollection()
        {
            Invoke("ClearCurrentShaderVariantCollection");
        }

        public static void SaveCurrentShaderVariantCollection(string savePath)
        {
            if (string.IsNullOrEmpty(savePath))
            {
                throw new ArgumentException("变体集合保存路径不能为空", nameof(savePath));
            }

            Invoke("SaveCurrentShaderVariantCollection", savePath);
        }

        public static int GetCurrentShaderVariantCollectionShaderCount()
        {
            return (int)Invoke("GetCurrentShaderVariantCollectionShaderCount");
        }

        public static int GetCurrentShaderVariantCollectionVariantCount()
        {
            return (int)Invoke("GetCurrentShaderVariantCollectionVariantCount");
        }

        private static object Invoke(string methodName, params object[] arguments)
        {
            MethodInfo method = typeof(ShaderUtil).GetMethod(methodName, StaticFlags);
            if (method == null)
            {
                throw new InvalidOperationException(
                    "当前 Unity 版本的 ShaderUtil 没有 " + methodName + "，变体收集不可用（Unity " + ApplicationInfo() + "）");
            }

            return method.Invoke(null, arguments);
        }

        private static string ApplicationInfo()
        {
            return UnityEditorInternal.InternalEditorUtility.GetFullUnityVersion();
        }
    }
}
