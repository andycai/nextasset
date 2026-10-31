using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using NextAsset.Utility;

namespace NextAsset.Editor.Build
{
    /// <summary>编辑器模拟清单：真机清单模型 + 资源工程路径与资源标识。</summary>
    public sealed class SimulateManifest
    {
        public SimulateManifest(
            PackageManifest baseManifest,
            IReadOnlyDictionary<string, string> projectPathsByAddress,
            IReadOnlyDictionary<string, string> identifiersByAddress)
        {
            BaseManifest = baseManifest ?? throw new ArgumentNullException(nameof(baseManifest));
            ProjectPathsByAddress = projectPathsByAddress ?? new Dictionary<string, string>(StringComparer.Ordinal);
            IdentifiersByAddress = identifiersByAddress ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }

        public PackageManifest BaseManifest { get; }

        public IReadOnlyDictionary<string, string> ProjectPathsByAddress { get; }

        public IReadOnlyDictionary<string, string> IdentifiersByAddress { get; }
    }

    /// <summary>模拟清单序列化：复用真机清单序列化器作为基础段，尾部追加工程路径与标识表。</summary>
    public static class SimulateManifestSerializer
    {
        public const int Magic = 0x4E41534D;

        public const int FormatVersion = 1;

        public static byte[] ToBytes(SimulateManifest manifest)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            byte[] baseBytes = ManifestSerializer.ToBytes(manifest.BaseManifest);
            var writer = new BufferWriter();
            writer.WriteInt32(Magic);
            writer.WriteInt32(FormatVersion);
            writer.WriteBytes(baseBytes);
            WriteMap(writer, manifest.ProjectPathsByAddress);
            WriteMap(writer, manifest.IdentifiersByAddress);
            return writer.ToArray();
        }

        public static bool TryFromBytes(byte[] data, out SimulateManifest manifest, out string error)
        {
            manifest = null;
            if (data == null)
            {
                error = "模拟清单字节序列为空";
                return false;
            }

            var reader = new BufferReader(data);
            if (!reader.TryReadInt32(out int magic) || magic != Magic)
            {
                error = "模拟清单魔数不正确";
                return false;
            }

            if (!reader.TryReadInt32(out int formatVersion) || formatVersion != FormatVersion)
            {
                error = "不支持的模拟清单格式版本 " + formatVersion;
                return false;
            }

            if (!reader.TryReadBytes(out byte[] baseBytes))
            {
                error = "模拟清单缺少基础清单：" + reader.Error;
                return false;
            }

            if (!ManifestDeserializer.TryRead(baseBytes, ManifestReadOptions.Default, out PackageManifest baseManifest, out string baseError))
            {
                error = "模拟清单基础段读取失败：" + baseError;
                return false;
            }

            if (!TryReadMap(reader, out Dictionary<string, string> projectPaths)
                || !TryReadMap(reader, out Dictionary<string, string> identifiers))
            {
                error = "模拟清单附加字段读取失败：" + reader.Error;
                return false;
            }

            manifest = new SimulateManifest(baseManifest, projectPaths, identifiers);
            error = string.Empty;
            return true;
        }

        private static void WriteMap(BufferWriter writer, IReadOnlyDictionary<string, string> map)
        {
            var keys = new List<string>();
            if (map != null)
            {
                keys.AddRange(map.Keys);
            }

            keys.Sort(StringComparer.Ordinal);
            writer.WriteInt32(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                writer.WriteString(keys[i]);
                writer.WriteString(map[keys[i]] ?? string.Empty);
            }
        }

        private static bool TryReadMap(BufferReader reader, out Dictionary<string, string> map)
        {
            map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!reader.TryReadInt32(out int count) || count < 0 || count > reader.Remaining)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                if (!reader.TryReadString(out string key) || !reader.TryReadString(out string value))
                {
                    return false;
                }

                map[key] = value;
            }

            return true;
        }
    }

    /// <summary>
    /// 清单写出：真机清单（二进制 + 可读 JSON）、模拟清单、版本记录与包哈希。
    /// 包级文件名统一由 <see cref="PackageFileNaming"/> 派生，都以包名为前缀。
    /// </summary>
    public static class ManifestWriter
    {
        /// <summary>由收集结果与包体产物构造真机清单；不含资源工程路径。</summary>
        public static PackageManifest BuildManifest(
            CollectResult collect,
            BuildOutput build,
            string packageName,
            string packageVersion,
            EFileNameStyle fileNameStyle = EFileNameStyle.HashName)
        {
            if (collect == null)
            {
                throw new ArgumentNullException(nameof(collect));
            }

            if (build == null)
            {
                throw new ArgumentNullException(nameof(build));
            }

            return BuildManifestCore(collect, build, packageName, packageVersion, GetAssetName, GetLoadKey, fileNameStyle);
        }

        /// <summary>
        /// 编辑器模拟清单：包划分与依赖关系同真机清单一致，但场景条目的包内加载名保留工程路径，
        /// 因为本机场景加载接口接受工程路径而不是包内文件名。真机清单不得携带工程路径。
        /// </summary>
        public static PackageManifest BuildEditorSimulationManifest(
            CollectResult collect,
            string packageName,
            string packageVersion,
            EFileNameStyle fileNameStyle = EFileNameStyle.HashName)
        {
            if (collect == null)
            {
                throw new ArgumentNullException(nameof(collect));
            }

            if (!collect.Success)
            {
                throw new InvalidOperationException("收集未成功，拒绝生成编辑器模拟清单");
            }

            return BuildManifestCore(
                collect,
                null,
                packageName,
                packageVersion,
                path => IsScene(path) ? path : GetAssetName(path),
                path => path,
                fileNameStyle);
        }

        private static PackageManifest BuildManifestCore(
            CollectResult collect,
            BuildOutput build,
            string packageName,
            string packageVersion,
            Func<string, string> assetNameOf,
            Func<string, string> loadKeyOf,
            EFileNameStyle fileNameStyle)
        {
            var bundleIndexByName = new Dictionary<string, int>(StringComparer.Ordinal);
            var bundleEntries = new List<BundleEntry>();
            for (int i = 0; i < collect.Bundles.Count; i++)
            {
                CollectedBundle bundle = collect.Bundles[i];
                BundleArtifact artifact = build != null ? FindArtifact(build, bundle.BundleName) : null;
                string[] addresses = AddressesOf(collect, bundle);
                bundleIndexByName[bundle.BundleName] = bundleEntries.Count;
                bundleEntries.Add(new BundleEntry(
                    bundle.BundleName,
                    artifact != null ? artifact.Hash : bundle.BundleName,
                    artifact != null ? artifact.FileCrc : 0u,
                    artifact != null ? artifact.Size : 0L,
                    addresses,
                    bundle.Tags));
            }

            var assetEntries = new List<AssetEntry>();
            for (int i = 0; i < collect.Assets.Count; i++)
            {
                string path = collect.Assets[i];
                if (!collect.AddressByPath.TryGetValue(path, out string address))
                {
                    continue;
                }

                string bundleName = FindBundleNameOf(collect, path);
                if (bundleName == null || !bundleIndexByName.TryGetValue(bundleName, out int bundleIndex))
                {
                    continue;
                }

                assetEntries.Add(new AssetEntry(
                    address,
                    bundleIndex,
                    assetNameOf(path),
                    loadKeyOf(path),
                    DependencyBundleIndices(collect, path, bundleIndexByName, bundleIndex)));
            }

            // 包内加载键在同一个包里必须唯一：重复意味着引擎只会命中其中一个，另一条寻址键会静默拿错对象。
            // 真机键是完整资源路径，正常情况下必然唯一；这条断言用来拦住把键退化成文件名的回归。
            if (build != null)
            {
                EnsureUniqueLoadKeys(assetEntries);
            }

            // 原生文件：大小与 CRC32 在构建期算出并写进清单，运行期读它时才有可校验的期望值。
            var rawFileEntries = new List<RawFileEntry>();
            for (int i = 0; i < collect.RawFiles.Count; i++)
            {
                CollectedRawFile rawFile = collect.RawFiles[i];
                if (rawFile == null || !File.Exists(rawFile.SourcePath))
                {
                    continue;
                }

                byte[] content = File.ReadAllBytes(rawFile.SourcePath);
                rawFileEntries.Add(new RawFileEntry(
                    rawFile.Address,
                    rawFile.FileName,
                    content.LongLength,
                    NextAsset.Utility.CRC32.Compute(content)));
            }

            return new PackageManifest(
                PackageManifest.CurrentFormatVersion,
                packageName,
                packageVersion,
                assetEntries.ToArray(),
                bundleEntries.ToArray(),
                fileNameStyle,
                rawFileEntries.ToArray());
        }

        /// <summary>由同一收集结果构造模拟清单，额外填充资源工程路径与资源标识。</summary>
        public static SimulateManifest BuildSimulateManifest(CollectResult collect, PackageManifest manifest)
        {
            if (collect == null)
            {
                throw new ArgumentNullException(nameof(collect));
            }

            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            var addressToPath = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in collect.AddressByPath)
            {
                addressToPath[pair.Value] = pair.Key;
            }

            var projectPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            var identifiers = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < manifest.Assets.Count; i++)
            {
                string address = manifest.Assets[i].Address;
                if (addressToPath.TryGetValue(address, out string path))
                {
                    projectPaths[address] = path;
                    identifiers[address] = path;
                }
            }

            return new SimulateManifest(manifest, projectPaths, identifiers);
        }


        /// <summary>校验同一包内的包内加载键互不重复；重复即拒绝构建并列出冲突路径。</summary>
        private static void EnsureUniqueLoadKeys(List<AssetEntry> assets)
        {
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < assets.Count; i++)
            {
                AssetEntry entry = assets[i];
                string key = (entry.BundleIndex + "|" + entry.AssetPath).ToLowerInvariant();
                if (seen.TryGetValue(key, out string existing))
                {
                    throw new InvalidOperationException(
                        "包内加载键重复，引擎只会加载到其中一个资源：包下标 " + entry.BundleIndex
                        + " 的键 " + entry.AssetPath + " 同时属于寻址键 " + existing + " 与 " + entry.Address);
                }

                seen[key] = entry.Address;
            }
        }

        private static BundleArtifact FindArtifact(BuildOutput build, string bundleName)
        {
            for (int i = 0; i < build.Bundles.Count; i++)
            {
                if (string.Equals(build.Bundles[i].BundleName, bundleName, StringComparison.Ordinal))
                {
                    return build.Bundles[i];
                }
            }

            return null;
        }

        private static string[] AddressesOf(CollectResult collect, CollectedBundle bundle)
        {
            var addresses = new List<string>();
            for (int i = 0; i < bundle.AssetPaths.Count; i++)
            {
                if (collect.AddressByPath.TryGetValue(bundle.AssetPaths[i], out string address) && !addresses.Contains(address))
                {
                    addresses.Add(address);
                }
            }

            addresses.Sort(StringComparer.Ordinal);
            return addresses.ToArray();
        }

        private static string FindBundleNameOf(CollectResult collect, string assetPath)
        {
            for (int i = 0; i < collect.Bundles.Count; i++)
            {
                if (collect.Bundles[i].AssetPaths.Contains(assetPath))
                {
                    return collect.Bundles[i].BundleName;
                }
            }

            return null;
        }

        /// <summary>
        /// 资源加载前必须就绪的其它包下标：取依赖的传递闭包，并排除资源自己所在的包。
        /// 传递闭包是必需的——共享资源被挪到单独的包后，它的依赖不会自动出现在同一包里；
        /// 排除自身则避免加载器把自己登记成自己的依赖。
        /// </summary>
        private static int[] DependencyBundleIndices(
            CollectResult collect,
            string assetPath,
            Dictionary<string, int> bundleIndexByName,
            int ownerBundleIndex)
        {
            var indices = new SortedSet<int>();
            var visited = new HashSet<string>(StringComparer.Ordinal) { assetPath };
            var queue = new Queue<string>();
            queue.Enqueue(assetPath);
            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                if (!collect.DependenciesByPath.TryGetValue(current, out string[] dependencies) || dependencies == null)
                {
                    continue;
                }

                for (int i = 0; i < dependencies.Length; i++)
                {
                    string dependency = dependencies[i];
                    if (!visited.Add(dependency))
                    {
                        continue;
                    }

                    queue.Enqueue(dependency);
                    string bundleName = FindBundleNameOf(collect, dependency);
                    if (bundleName != null
                        && bundleIndexByName.TryGetValue(bundleName, out int index)
                        && index != ownerBundleIndex)
                    {
                        indices.Add(index);
                    }
                }
            }

            return new List<int>(indices).ToArray();
        }

        /// <summary>
        /// 真机清单的包内加载键：与 AssetBundle 内部资源键同一口径，即小写的完整资源路径。
        /// 不能用文件名——同包内的同名资源用文件名加载时引擎只返回其中一个。
        /// </summary>
        private static string GetLoadKey(string assetPath)
        {
            return PathUtility.Normalize(assetPath).ToLowerInvariant();
        }

        private static string GetAssetName(string assetPath)
        {
            int slash = assetPath.LastIndexOf('/');
            return slash >= 0 ? assetPath.Substring(slash + 1) : assetPath;
        }

        private static bool IsScene(string assetPath)
        {
            return assetPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 写出真机清单（二进制 + 可读 JSON）、模拟清单、版本记录与包级哈希；构建失败时拒绝写出。
        /// 逐包哈希不再单独落盘——它已经在清单的包条目里，单独文件既冗余又可能与清单不同步。
        /// </summary>
        public static void WriteRuntimeArtifacts(
            CollectResult collect,
            BuildOutput build,
            string outputDirectory,
            string packageName,
            string packageVersion,
            EFileNameStyle fileNameStyle = EFileNameStyle.HashName,
            IManifestEncryptor encryptor = null)
        {
            if (collect == null || !collect.Success)
            {
                throw new InvalidOperationException("收集未成功，拒绝写出运行期产物");
            }

            if (build == null || !build.Success)
            {
                throw new InvalidOperationException(
                    "构建未成功，拒绝写出运行期产物: " + (build != null ? build.ErrorMessage : "构建结果为空"));
            }

            if (string.IsNullOrEmpty(outputDirectory))
            {
                throw new ArgumentException("输出目录不得为空", nameof(outputDirectory));
            }

            BuildPaths.RequireManagedPath(outputDirectory);
            BuildPaths.ValidateSegment(packageName);
            BuildPaths.ValidateSegment(packageVersion);
            if (!Directory.Exists(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            PackageManifest manifest = BuildManifest(collect, build, packageName, packageVersion, fileNameStyle);
            byte[] manifestBytes = ManifestSerializer.ToBytes(manifest);
            if (encryptor != null)
            {
                manifestBytes = encryptor.Encrypt(manifestBytes);
            }
            File.WriteAllBytes(
                Path.Combine(outputDirectory, PackageFileNaming.GetManifestBinaryFileName(packageName, packageVersion)),
                manifestBytes);
            File.WriteAllText(
                Path.Combine(outputDirectory, PackageFileNaming.GetManifestJsonFileName(packageName, packageVersion)),
                ManifestJsonSerializer.ToJson(manifest));
            File.WriteAllBytes(
                Path.Combine(outputDirectory, PackageFileNaming.GetSimulateManifestFileName(packageName, packageVersion)),
                SimulateManifestSerializer.ToBytes(BuildSimulateManifest(collect, manifest)));

            PackageVersionFile.WriteVersion(
                Path.Combine(outputDirectory, PackageFileNaming.GetPackageVersionFileName(packageName)),
                packageVersion);

            // 包级哈希是清单二进制自身的 CRC32，供远端版本校验；逐包哈希只存在清单里。
            PackageVersionFile.WriteHash(
                Path.Combine(outputDirectory, PackageFileNaming.GetPackageHashFileName(packageName, packageVersion)),
                CRC32.Compute(manifestBytes).ToString("x8"));
        }
    }
}