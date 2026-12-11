using System;
using System.Collections.Generic;
using UnityEditor;

namespace NextAsset.Editor.Build
{
    /// <summary>
    /// 包体加密器：输入明文包体字节，输出落盘用的密文。
    /// 与运行期的 IBundleDecryptor 成对使用；默认实现原样返回，不做任何变换。
    /// </summary>
    public interface IBundleEncryptor
    {
        byte[] Encrypt(byte[] data);

        /// <summary>报告里展示的加密器显示名。</summary>
        string DisplayName { get; }
    }

    /// <summary>
    /// 清单加密器：输入清单明文字节，输出落盘用的密文。
    /// 与运行期的 IManifestDecryptor 成对使用；清单哈希按加密前的明文载荷计算，运行期解密后用同一口径校验。
    /// </summary>
    public interface IManifestEncryptor
    {
        byte[] Encrypt(byte[] data);

        string DisplayName { get; }
    }

    /// <summary>不加密：包体与清单原样落盘，是默认实现。</summary>
    public sealed class EncryptionNone : IBundleEncryptor, IManifestEncryptor
    {
        public string DisplayName => "None";

        public byte[] Encrypt(byte[] data)
        {
            return data ?? Array.Empty<byte>();
        }
    }

    /// <summary>
    /// 加密器发现与实例化：按接口类型收集工程内实现，供窗口下拉与命令行按类名选择。
    /// 与 YooAsset 用 EditorAssemblyUtility 发现加密器的方式一致，不在代码里硬编码清单。
    /// </summary>
    public static class EncryptionCatalog
    {
        public const string NoneName = nameof(EncryptionNone);

        /// <summary>全部包体加密器类型名（含 None），按名称排序。</summary>
        public static IReadOnlyList<string> BundleEncryptorNames => Collect(typeof(IBundleEncryptor));

        /// <summary>全部清单加密器类型名（含 None），按名称排序。</summary>
        public static IReadOnlyList<string> ManifestEncryptorNames => Collect(typeof(IManifestEncryptor));

        /// <summary>按类型名创建实例；空名或未知名回落到不加密。</summary>
        public static IBundleEncryptor CreateBundleEncryptor(string typeName)
        {
            object instance = Create(typeof(IBundleEncryptor), typeName);
            if (instance is IBundleEncryptor encryptor)
            {
                return encryptor;
            }

            return typeName == NoneName || string.IsNullOrEmpty(typeName) ? new EncryptionNone() : null;
        }

        /// <summary>按类型名创建实例；空名或未知名回落到不加密。</summary>
        public static IManifestEncryptor CreateManifestEncryptor(string typeName)
        {
            object instance = Create(typeof(IManifestEncryptor), typeName);
            if (instance is IManifestEncryptor encryptor)
            {
                return encryptor;
            }

            return typeName == NoneName || string.IsNullOrEmpty(typeName) ? new EncryptionNone() : null;
        }

        private static IReadOnlyList<string> Collect(Type interfaceType)
        {
            var names = new List<string> { NoneName };
            foreach (Type type in TypeCache.GetTypesDerivedFrom(interfaceType))
            {
                if (!type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null && !names.Contains(type.Name))
                {
                    names.Add(type.Name);
                }
            }

            names.Sort(StringComparer.Ordinal);
            return names;
        }

        private static object Create(Type interfaceType, string typeName)
        {
            if (string.IsNullOrEmpty(typeName) || typeName == NoneName)
            {
                return null;
            }

            foreach (Type type in TypeCache.GetTypesDerivedFrom(interfaceType))
            {
                if (type.IsAbstract || type.Name != typeName || type.GetConstructor(Type.EmptyTypes) == null)
                {
                    continue;
                }

                return Activator.CreateInstance(type);
            }

            return null;
        }
    }
}
