using System;
using NextAsset.Utility;

namespace NextAsset.Manifest
{
    /// <summary>清单二进制写入：固定字段序 + 尾部 CRC32；不写入资源工程路径与资源标识。</summary>
    public static class ManifestSerializer
    {
        public static byte[] ToBytes(PackageManifest manifest)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            var writer = new BufferWriter();
            writer.WriteInt32(manifest.FormatVersion);
            writer.WriteString(manifest.PackageName ?? string.Empty);
            writer.WriteString(manifest.PackageVersion ?? string.Empty);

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
                writer.WriteInt64(bundle.FileSize);
                WriteStringArray(writer, bundle.AssetAddresses);
                WriteStringArray(writer, bundle.Tags);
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
