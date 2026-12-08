using System;
using NextAsset.Utility;

namespace NextAsset.Manifest
{
    /// <summary>
    /// 清单二进制写入：固定字段序 + 尾部 CRC32；不写入资源标识（GUID）。资源条目写入的包内加载键
    /// 是小写工程路径，因此清单字节里会出现小写的工程路径，而不是仅供编辑器使用的绝对路径。
    /// 只写当前格式版本一种布局，版本号与布局不允许错位。
    /// </summary>
    public static class ManifestSerializer
    {
        public static byte[] ToBytes(PackageManifest manifest)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            if (manifest.FormatVersion != PackageManifest.CurrentFormatVersion)
            {
                throw new ArgumentException(
                    "只能写出格式版本 " + PackageManifest.CurrentFormatVersion + " 的清单，收到 " + manifest.FormatVersion,
                    nameof(manifest));
            }

            var writer = new BufferWriter();
            writer.WriteInt32(manifest.FormatVersion);
            writer.WriteString(manifest.PackageName ?? string.Empty);
            writer.WriteString(manifest.PackageVersion ?? string.Empty);
            writer.WriteInt32((int)manifest.OutputNameStyle);

            var assets = manifest.Assets;
            writer.WriteInt32(assets.Count);
            for (int i = 0; i < assets.Count; i++)
            {
                AssetEntry asset = assets[i];
                if (asset == null)
                {
                    throw new ArgumentException("资源条目不得为 null", nameof(manifest));
                }

                writer.WriteString(asset.Address);
                writer.WriteInt32(asset.BundleIndex);
                writer.WriteString(asset.AssetName);
                writer.WriteString(asset.AssetPath);

                writer.WriteInt32(asset.DependencyBundleIndices.Count);
                foreach (int dependency in asset.DependencyBundleIndices) writer.WriteInt32(dependency);
            }

            var bundles = manifest.Bundles;
            writer.WriteInt32(bundles.Count);
            for (int i = 0; i < bundles.Count; i++)
            {
                BundleEntry bundle = bundles[i];
                if (bundle == null)
                {
                    throw new ArgumentException("包条目不得为 null", nameof(manifest));
                }

                writer.WriteString(bundle.BundleName);
                writer.WriteString(bundle.FileHash ?? string.Empty);
                writer.WriteUInt32(bundle.FileCrc);
                writer.WriteInt64(bundle.FileSize);
                WriteStringArray(writer, bundle.AssetAddresses);
                WriteStringArray(writer, bundle.Tags);
            }

            // 末尾是已移除的原生文件计数位，恒写 0。删掉它要抬版本号，而抬版本号会让已发布的
            // 清单全部失效；一个 Int32 换一次全量重建，不划算。
            writer.WriteInt32(0);

            return IntegrityCheck.Wrap(writer.ToArray());
        }

        private static void WriteStringArray(BufferWriter writer, System.Collections.Generic.IReadOnlyList<string> values)
        {
            if (values == null)
            {
                writer.WriteInt32(0);
                return;
            }

            writer.WriteInt32(values.Count);
            for (int i = 0; i < values.Count; i++)
            {
                writer.WriteString(values[i] ?? string.Empty);
            }
        }
    }
}
