using System;
using NextAsset.Utility;

namespace NextAsset.Manifest
{
    /// <summary>清单二进制读取：首字段为格式版本；只接受当前版本，任何越界、长度不符或版本不符一律失败且不返回部分填充对象。</summary>
    public static class ManifestDeserializer
    {
        public static bool TryRead(byte[] data, ManifestReadOptions options, out PackageManifest manifest, out string error)
        {
            manifest = null;
            if (data == null)
            {
                error = "清单字节序列为空";
                return false;
            }

            options = options ?? ManifestReadOptions.Default;

            byte[] plain = data;
            if (options.Decrypt)
            {
                if (options.Decryptor == null)
                {
                    error = "解密失败：已启用解密但未挂载解密器";
                    return false;
                }

                if (!options.Decryptor.TryDecrypt(data, options.PackageName, out plain, out string decryptError) || plain == null)
                {
                    error = "解密失败：" + (decryptError ?? "解密器未返回明文");
                    return false;
                }
            }

            byte[] payload;
            if (options.VerifyIntegrity)
            {
                if (!IntegrityCheck.TryUnwrap(plain, out payload, out string integrityError))
                {
                    error = "完整性校验失败：" + integrityError;
                    return false;
                }
            }
            else
            {
                // 未校验模式也识别标准 CRC 封装；裸字段布局仍供工具和测试使用。
                payload = IntegrityCheck.TryUnwrap(plain, out var unwrapped, out _) ? unwrapped : plain;
            }

            var reader = new BufferReader(payload);
            if (!reader.TryReadInt32(out int formatVersion))
            {
                error = "清单缺少格式版本：" + reader.Error;
                return false;
            }

            if (formatVersion != PackageManifest.CurrentFormatVersion)
            {
                error = "不支持的清单格式版本 " + formatVersion
                    + "（只支持 " + PackageManifest.CurrentFormatVersion + "）";
                return false;
            }

            if (!reader.TryReadString(out string packageName))
            {
                error = "清单缺少包名：" + reader.Error;
                return false;
            }

            if (!reader.TryReadString(out string packageVersion))
            {
                error = "清单缺少包版本：" + reader.Error;
                return false;
            }

            if (!IsSafeFileName(packageName) || !IsSafeFileName(packageVersion))
            {
                error = "清单包名或版本不是安全单段名称";
                return false;
            }

            if (!reader.TryReadInt32(out int styleValue))
            {
                error = "清单缺少包体命名样式：" + reader.Error;
                return false;
            }

            EFileNameStyle outputNameStyle = (EFileNameStyle)styleValue;
            if (!BundleFileNaming.IsDefined(outputNameStyle))
            {
                error = "未知的包体命名样式 " + styleValue;
                return false;
            }

            if (!reader.TryReadInt32(out int assetCount) || assetCount < 0 || assetCount > reader.Remaining)
            {
                error = "清单资源数量非法：" + reader.Error;
                return false;
            }

            var assets = new AssetEntry[assetCount];
            for (int i = 0; i < assetCount; i++)
            {
                if (!reader.TryReadString(out string address)
                    || !reader.TryReadInt32(out int bundleIndex)
                    || !reader.TryReadString(out string assetName)
                    || !reader.TryReadString(out string assetPath))
                {
                    error = "资源条目 " + i + " 读取失败：" + reader.Error;
                    return false;
                }

                if (!reader.TryReadInt32Array(out int[] dependencies))
                {
                    error = "资源条目 " + i + " 读取失败：" + reader.Error;
                    return false;
                }

                assets[i] = new AssetEntry(address, bundleIndex, assetName, assetPath, dependencies);
            }

            if (!reader.TryReadInt32(out int bundleCount) || bundleCount < 0 || bundleCount > reader.Remaining)
            {
                error = "清单包数量非法：" + reader.Error;
                return false;
            }

            var bundles = new BundleEntry[bundleCount];
            for (int i = 0; i < bundleCount; i++)
            {
                if (!reader.TryReadString(out string bundleName) || !reader.TryReadString(out string fileHash))
                {
                    error = "包条目 " + i + " 读取失败：" + reader.Error;
                    return false;
                }

                if (!reader.TryReadUInt32(out uint fileCrc)
                    || !reader.TryReadInt64(out long fileSize)
                    || !ReadStringArray(reader, out string[] assetAddresses)
                    || !ReadStringArray(reader, out string[] tags))
                {
                    error = "包条目 " + i + " 读取失败：" + reader.Error;
                    return false;
                }

                bundles[i] = new BundleEntry(bundleName, fileHash, fileCrc, fileSize, assetAddresses, tags);
            }

            for (int i = 0; i < assets.Length; i++)
            {
                if (assets[i].BundleIndex < 0 || assets[i].BundleIndex >= bundleCount)
                {
                    error = "资源条目 " + i + " 的所属包下标越界：" + assets[i].BundleIndex;
                    return false;
                }

                var dependencies = assets[i].DependencyBundleIndices;
                for (int d = 0; d < dependencies.Count; d++)
                {
                    if (dependencies[d] < 0 || dependencies[d] >= bundleCount)
                    {
                        error = "资源条目 " + i + " 的依赖包下标越界：" + dependencies[d];
                        return false;
                    }
                }
            }

            // 末尾的原生文件计数位：能力已移除、写端恒写 0，但历史上（v4 引入到能力移除之间）确有带条目的
            // 产物。条目已没有任何读路径，整段读出后丢弃，而不是把这类同版本号的产物判成损坏。
            // 见 docs/mozi/agent-notes/implemented/simplification/2026-11-04-drop-raw-file-delivery.md。
            if (!reader.TryReadInt32(out int rawFileCount) || rawFileCount < 0 || rawFileCount > reader.Remaining)
            {
                error = "清单原生文件数量非法：" + reader.Error;
                return false;
            }

            for (int i = 0; i < rawFileCount; i++)
            {
                if (!reader.TryReadString(out _)
                    || !reader.TryReadString(out _)
                    || !reader.TryReadInt64(out _)
                    || !reader.TryReadUInt32(out _))
                {
                    error = "原生文件条目 " + i + " 读取失败：" + reader.Error;
                    return false;
                }
            }

            if (reader.Remaining != 0)
            {
                error = "清单含多余尾部字节";
                return false;
            }

            var addresses = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            var files = PackageManifest.ReservedFileNames(packageName, packageVersion);
            foreach (var asset in assets)
            {
                if (string.IsNullOrWhiteSpace(asset.Address) || !addresses.Add(asset.Address))
                {
                    error = "资源地址为空或重复: " + asset.Address;
                    return false;
                }
            }
            foreach (var bundle in bundles)
            {
                if (!IsSafeFileName(bundle.BundleName) || !names.Add(bundle.BundleName)
                    || bundle.FileSize < 0 || !IsSafeFileName(bundle.GetFileName(outputNameStyle))
                    || !files.Add(bundle.GetFileName(outputNameStyle)))
                {
                    error = "包条目名称、大小或物理文件冲突: " + bundle.BundleName;
                    return false;
                }
            }
            manifest = new PackageManifest(
                formatVersion, packageName, packageVersion, assets, bundles, outputNameStyle);
            error = string.Empty;
            return true;
        }

        private static bool IsSafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name == "." || name == ".."
                || name.EndsWith(".", StringComparison.Ordinal)
                || name.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0) return false;
            foreach (char c in name) if (char.IsControl(c)) return false;
            return true;
        }

        private static bool ReadStringArray(BufferReader reader, out string[] values)
        {
            values = null;
            if (!reader.TryReadInt32(out int length) || length < 0 || length > reader.Remaining)
            {
                return false;
            }

            var result = new string[length];
            for (int i = 0; i < length; i++)
            {
                if (!reader.TryReadString(out result[i]))
                {
                    return false;
                }
            }

            values = result;
            return true;
        }
    }
}