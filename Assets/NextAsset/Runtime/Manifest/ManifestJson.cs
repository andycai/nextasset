using System;
using UnityEngine;

namespace NextAsset.Manifest
{
    /// <summary>可读清单中的资源条目：与二进制清单字段一一对应。</summary>
    [Serializable]
    public sealed class ManifestJsonAsset
    {
        public string Address;
        public int BundleIndex;
        public string AssetName;
        public string AssetPath;
        public int[] DependencyBundleIndices;
    }

    /// <summary>可读清单中的包条目：比二进制多一个派生的 FileName，便于人工核对磁盘上的实际文件。</summary>
    [Serializable]
    public sealed class ManifestJsonBundle
    {
        public string BundleName;
        public string FileName;
        public string FileHash;
        public uint FileCrc;
        public long FileSize;
        public string[] AssetAddresses;
        public string[] Tags;
    }

    /// <summary>可读清单根对象：字段与二进制清单一致，另带派生的 FileName 与枚举名。</summary>
    [Serializable]
    public sealed class ManifestJson
    {
        public int FormatVersion;
        public string PackageName;
        public string PackageVersion;
        public string OutputNameStyle;
        public ManifestJsonAsset[] Assets;
        public ManifestJsonBundle[] Bundles;
    }

    /// <summary>
    /// 清单的可读 JSON 形式：与二进制清单同源生成、同字段，只用于排查与外部工具读取，不参与运行期加载。
    /// </summary>
    public static class ManifestJsonSerializer
    {
        /// <summary>由清单对象生成 JSON 文本（带缩进），FileName 按清单记录的命名样式派生。</summary>
        public static string ToJson(PackageManifest manifest)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            AssetEntry[] assets = manifest.Assets ?? Array.Empty<AssetEntry>();
            var jsonAssets = new ManifestJsonAsset[assets.Length];
            for (int i = 0; i < assets.Length; i++)
            {
                jsonAssets[i] = new ManifestJsonAsset
                {
                    Address = assets[i].Address,
                    BundleIndex = assets[i].BundleIndex,
                    AssetName = assets[i].AssetName,
                    AssetPath = assets[i].AssetPath,
                    DependencyBundleIndices = assets[i].DependencyBundleIndices ?? Array.Empty<int>(),
                };
            }

            BundleEntry[] bundles = manifest.Bundles ?? Array.Empty<BundleEntry>();
            var jsonBundles = new ManifestJsonBundle[bundles.Length];
            for (int i = 0; i < bundles.Length; i++)
            {
                BundleEntry bundle = bundles[i];
                jsonBundles[i] = new ManifestJsonBundle
                {
                    BundleName = bundle.BundleName,
                    FileName = bundle.GetFileName(manifest.OutputNameStyle),
                    FileHash = bundle.FileHash,
                    FileCrc = bundle.FileCrc,
                    FileSize = bundle.FileSize,
                    AssetAddresses = bundle.AssetAddresses ?? Array.Empty<string>(),
                    Tags = bundle.Tags ?? Array.Empty<string>(),
                };
            }

            var json = new ManifestJson
            {
                FormatVersion = manifest.FormatVersion,
                PackageName = manifest.PackageName,
                PackageVersion = manifest.PackageVersion,
                OutputNameStyle = manifest.OutputNameStyle.ToString(),
                Assets = jsonAssets,
                Bundles = jsonBundles,
            };

            return JsonUtility.ToJson(json, true);
        }

        /// <summary>读回可读清单；缺失或非法时返回假并给出原因。只用于核对，不构造运行期清单。</summary>
        public static bool TryParse(string text, out ManifestJson json, out string error)
        {
            json = null;
            if (string.IsNullOrEmpty(text))
            {
                error = "清单 JSON 内容为空";
                return false;
            }

            try
            {
                json = JsonUtility.FromJson<ManifestJson>(text);
            }
            catch (Exception exception)
            {
                error = "清单 JSON 解析失败: " + exception.Message;
                return false;
            }

            if (json == null)
            {
                error = "清单 JSON 解析结果为空";
                return false;
            }

            if (json.Assets == null)
            {
                json.Assets = Array.Empty<ManifestJsonAsset>();
            }

            if (json.Bundles == null)
            {
                json.Bundles = Array.Empty<ManifestJsonBundle>();
            }

            error = string.Empty;
            return true;
        }
    }
}
