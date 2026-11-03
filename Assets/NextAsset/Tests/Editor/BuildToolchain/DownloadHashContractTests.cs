// 跨切片契约测试：构建期写出的 BundleEntry.FileHash 与下载切片的校验算法必须一致。
// 直接引用 NextAsset.Download.DownloadHash（位于 Runtime，测试程序集已引用 NextAsset.Runtime），
// 让两端口径不一致在测试阶段失败，而不是留到真机下载校验时才暴露。
using System.Collections.Generic;
using System.IO;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.BuildToolchain.Tests
{
    [TestFixture]
    public sealed class DownloadHashContractTests
    {
        // 跨切片契约：构建管线写出的 BundleEntry.FileHash 必须等于下载切片同一算法的结果。
        [Test]
        public void FileHash_EqualsDownloadHash_ForSameBundleBytes()
        {
            CollectorConfig config = ScriptableObject.CreateInstance<CollectorConfig>();
            config.AddGroup(new CollectGroup
            {
                Name = "textures",
                CollectPath = "Assets/Textures",
                PackStrategy = EBundlePackStrategy.PerAsset,
                Tags = new[] { "base" },
            });

            var source = new TestAssetSource().Add("Assets/Textures/a.png");
            CollectResult result = CollectorRunner.Run(config, new CollectorContext { Source = source });
            Assert.IsTrue(result.Success, result.ErrorMessage);

            string outputDirectory = Path.Combine(BuildPaths.ProjectRoot, "Bundles", "NextAssetTests", System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outputDirectory);
            BuildOutput build = new BuildPipelineRunner().Run(result, outputDirectory, new StubBundleWriter());
            PackageManifest manifest = ManifestWriter.BuildManifest(result, build, "com.nextasset.test", "1.0.0");

            for (int i = 0; i < manifest.Bundles.Count; i++)
            {
                BundleArtifact artifact = null;
                for (int b = 0; b < build.Bundles.Count; b++)
                {
                    if (build.Bundles[b].BundleName == manifest.Bundles[i].BundleName)
                    {
                        artifact = build.Bundles[b];
                    }
                }

                Assert.IsNotNull(artifact);
                byte[] bytes = File.ReadAllBytes(artifact.FilePath);
                Assert.AreEqual(
                    NextAsset.Download.DownloadHash.Compute(bytes),
                    manifest.Bundles[i].FileHash,
                    "构建期 FileHash 必须等于下载切片 DownloadHash.Compute 的结果");
                Assert.AreEqual(
                    NextAsset.Download.DownloadHash.Compute(bytes),
                    manifest.Bundles[i].FileHash.ToLowerInvariant());
            }
        }
    }
}
