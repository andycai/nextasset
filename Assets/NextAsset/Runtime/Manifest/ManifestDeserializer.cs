using System;
using NextAsset.Utility;

namespace NextAsset.Manifest
{
    /// <summary>清单二进制读取：首字段为格式版本；任何越界、长度不符或高版本一律失败且不返回部分填充对象。</summary>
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

            if (formatVersion < PackageManifest.MinSupportedFormatVersion
                || formatVersion > PackageManifest.CurrentFormatVersion)
            {
                error = "不支持的清单格式版本 " + formatVersion
                    + "（支持 " + PackageManifest.MinSupportedFormatVersion + ".." + PackageManifest.CurrentFormatVersion + "）";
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

            // v1 没有命名样式字段：历史产物按包名命名，样式一律按 BundleName 补齐。
            EFileNameStyle outputNameStyle = EFileNameStyle.BundleName;
            if (formatVersion >= 2)
            {
                if (!reader.TryReadInt32(out int styleValue))
                {
                    error = "清单缺少包体命名样式：" + reader.Error;
                    return false;
                }

                outputNameStyle = (EFileNameStyle)styleValue;
                if (!BundleFileNaming.IsDefined(outputNameStyle))
                {
                    error = "未知的包体命名样式 " + styleValue;
                    return false;
                }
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
                    || !reader.TryReadString(out string assetName))
                {
                    error = "资源条目 " + i + " 读取失败：" + reader.Error;
                    return false;
                }

                // v1/v2 没有独立的包内加载键：按展示名补齐。这类历史产物必须重新构建才能正确加载同名资源。
                string assetPath = assetName;
                if (formatVersion >= 3 && !reader.TryReadString(out assetPath))
                {
                    error = "资源条目 " + i + " 的包内加载键读取失败：" + reader.Error;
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

                // v1 没有 CRC32 字段：补 0，下载侧据此退回按 FileHash 校验。
                uint fileCrc = 0u;
                if (formatVersion >= 2 && !reader.TryReadUInt32(out fileCrc))
                {
                    error = "包条目 " + i + " 的 CRC32 读取失败：" + reader.Error;
                    return false;
                }

                if (!reader.TryReadInt64(out long fileSize)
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

            // v1-v3 没有原生文件表：补空数组，旧产物照常可读。
            RawFileEntry[] rawFiles = Array.Empty<RawFileEntry>();
            if (formatVersion >= 4)
            {
                if (!reader.TryReadInt32(out int rawFileCount) || rawFileCount < 0 || rawFileCount > reader.Remaining)
                {
                    error = "清单原生文件数量非法：" + reader.Error;
                    return false;
                }

                rawFiles = new RawFileEntry[rawFileCount];
                for (int i = 0; i < rawFileCount; i++)
                {
                    if (!reader.TryReadString(out string address)
                        || !reader.TryReadString(out string fileName)
                        || !reader.TryReadInt64(out long fileSize)
                        || !reader.TryReadUInt32(out uint fileCrc))
                    {
                        error = "原生文件条目 " + i + " 读取失败：" + reader.Error;
                        return false;
                    }

                    rawFiles[i] = new RawFileEntry(address, fileName, fileSize, fileCrc);
                }
            }

            if (reader.Remaining != 0)
            {
                error = "清单含多余尾部字节";
                return false;
            }

            var addresses = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            var files = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
            foreach (var raw in rawFiles)
            {
                if (string.IsNullOrWhiteSpace(raw.Address) || !addresses.Add(raw.Address)
                    || !IsSafeFileName(raw.FileName) || raw.FileSize < 0 || !files.Add(raw.FileName))
                {
                    error = "原生文件地址、大小或物理文件冲突: " + raw.Address;
                    return false;
                }
            }
            manifest = new PackageManifest(
                formatVersion, packageName, packageVersion, assets, bundles, outputNameStyle, rawFiles);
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