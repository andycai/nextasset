using System;
using NextAsset.Utility;

namespace NextAsset.Manifest
{
    /// <summary>
    /// 清单二进制写入：固定字段序 + 尾部 CRC32；不写入资源工程路径与资源标识。
    /// v2 在包版本之后记录包体命名样式，并在包条目里记录 CRC32；v3 在资源条目里增加包内加载键。
    /// 读取端仍兼容 v1 与 v2。
    /// </summary>
    public static class ManifestSerializer
    {
        public static byte[] ToBytes(PackageManifest manifest)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            // 按清单声明的版本写出对应布局：旧版本没有后续字段，避免出现「版本号与布局不一致」的字节序列。
            var writer = new BufferWriter();
            bool legacyStyle = manifest.FormatVersion < 2;
            bool legacyLoadKey = manifest.FormatVersion < 3;
            bool legacyRawFiles = manifest.FormatVersion < 4;
            writer.WriteInt32(manifest.FormatVersion);
            writer.WriteString(manifest.PackageName ?? string.Empty);
            writer.WriteString(manifest.PackageVersion ?? string.Empty);
            if (!legacyStyle)
            {
                writer.WriteInt32((int)manifest.OutputNameStyle);
            }

            AssetEntry[] assets = manifest.Assets ?? Array.Empty<AssetEntry>();
            writer.WriteInt32(assets.Length);
            for (int i = 0; i < assets.Length; i++)
            {
                AssetEntry asset = assets[i];
                if (asset == null)
                {
                    throw new ArgumentException("资源条目不得为 null", nameof(manifest));
                }

                writer.WriteString(asset.Address);
                writer.WriteInt32(asset.BundleIndex);
                writer.WriteString(asset.AssetName);
                if (!legacyLoadKey)
                {
                    writer.WriteString(asset.AssetPath);
                }

                writer.WriteInt32Array(asset.DependencyBundleIndices ?? Array.Empty<int>());
            }

            BundleEntry[] bundles = manifest.Bundles ?? Array.Empty<BundleEntry>();
            writer.WriteInt32(bundles.Length);
            for (int i = 0; i < bundles.Length; i++)
            {
                BundleEntry bundle = bundles[i];
                if (bundle == null)
                {
                    throw new ArgumentException("包条目不得为 null", nameof(manifest));
                }

                writer.WriteString(bundle.BundleName);
                writer.WriteString(bundle.FileHash ?? string.Empty);
                if (!legacyStyle)
                {
                    writer.WriteUInt32(bundle.FileCrc);
                }

                writer.WriteInt64(bundle.FileSize);
                WriteStringArray(writer, bundle.AssetAddresses);
                WriteStringArray(writer, bundle.Tags);
            }

            if (!legacyRawFiles)
            {
                RawFileEntry[] rawFiles = manifest.RawFiles ?? Array.Empty<RawFileEntry>();
                writer.WriteInt32(rawFiles.Length);
                for (int i = 0; i < rawFiles.Length; i++)
                {
                    RawFileEntry rawFile = rawFiles[i];
                    if (rawFile == null)
                    {
                        throw new ArgumentException("原生文件条目不得为 null", nameof(manifest));
                    }

                    writer.WriteString(rawFile.Address);
                    writer.WriteString(rawFile.FileName);
                    writer.WriteInt64(rawFile.FileSize);
                    writer.WriteUInt32(rawFile.FileCrc);
                }
            }

            return IntegrityCheck.Wrap(writer.ToArray());
        }

        private static void WriteStringArray(BufferWriter writer, string[] values)
        {
            if (values == null)
            {
                writer.WriteInt32(0);
                return;
            }

            writer.WriteInt32(values.Length);
            for (int i = 0; i < values.Length; i++)
            {
                writer.WriteString(values[i] ?? string.Empty);
            }
        }
    }
}
