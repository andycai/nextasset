using System;
using System.IO;
using System.Security.Cryptography;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEditor;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>
    /// 包体字节的确定性：交付文件名由内容哈希派生，同一批输入两次构建的字节必须相等，
    /// 否则换机器或清缓存重建会让文件名、清单与包哈希全部变化。
    /// </summary>
    public sealed class BundleDeterminismTests
    {
        private const string FixturePath = "Assets/NextAsset/Tests/Fixtures/DuplicateNames/a/icon.png";

        private const string SettingsFolder = "Assets/Settings";

        private string[] m_SettingsPaths;
        private string[] m_SettingsContents;

        /// <summary>
        /// URP 在真实包体构建时会把着色器预过滤开关回写到画质资产（9→11 字段与 prefilter 值都会变），
        /// 这是构建的副作用而非本仓库的改动：跑前存盘、跑完原样写回，回归后工作树才干净。
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            m_SettingsPaths = Directory.GetFiles(SettingsFolder, "URP-*.asset");
            m_SettingsContents = new string[m_SettingsPaths.Length];
            for (int i = 0; i < m_SettingsPaths.Length; i++)
            {
                m_SettingsContents[i] = File.ReadAllText(m_SettingsPaths[i]);
            }
        }

        [TearDown]
        public void TearDown()
        {
            bool changed = false;
            for (int i = 0; i < m_SettingsPaths.Length; i++)
            {
                if (File.ReadAllText(m_SettingsPaths[i]) != m_SettingsContents[i])
                {
                    File.WriteAllText(m_SettingsPaths[i], m_SettingsContents[i]);
                    changed = true;
                }
            }

            if (changed)
            {
                AssetDatabase.Refresh();
            }
        }

        private static string NewOutputDirectory()
        {
            string directory = Path.Combine(
                BuildPaths.ProjectRoot, "Bundles", "NextAssetTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }

        private static string Md5Of(string path)
        {
            using (MD5 md5 = MD5.Create())
            {
                return BitConverter.ToString(md5.ComputeHash(File.ReadAllBytes(path))).Replace("-", string.Empty);
            }
        }

        // NA-6：连续两次整批构建（强制重建，绕开引擎缓存）必须逐文件字节相等。
        // 实测（2022.3.60f1）：本用例在加选项之前已经是绿的——本版本内置管线对同输入的两次强制重建
        // 产出的字节已经一致，所以它是回归守卫而不是红例；跨机器与清缓存重建本机无法验证，属于已知限制。
        [Test]
        public void TwoConsecutiveBuilds_ProduceIdenticalBundleFiles()
        {
            AssertTwoBuildsAreIdentical(new AssetBundlePayloadWriter(
                EditorUserBuildSettings.activeBuildTarget,
                EBundleCompression.LZ4,
                EFileNameStyle.HashName,
                forceRebuild: true));
        }

        // 默认管线是 SBP（可脚本化构建管线），所以确定性不能只由内置管线的用例代表。
        [Test]
        public void TwoConsecutiveScriptableBuilds_ProduceIdenticalBundleFiles()
        {
            AssertTwoBuildsAreIdentical(new ScriptableBundlePayloadWriter(
                EditorUserBuildSettings.activeBuildTarget,
                EBundleCompression.LZ4,
                EFileNameStyle.HashName,
                forceRebuild: true));
        }

        private static void AssertTwoBuildsAreIdentical(IBundlePayloadWriter writer)
        {
            string firstDirectory = NewOutputDirectory();
            string secondDirectory = NewOutputDirectory();
            try
            {
                var bundles = new[] { new CollectedBundle("det.bundle", new[] { FixturePath }, Array.Empty<string>()) };

                BundleWriteResult first = writer.WriteAll(bundles, firstDirectory);
                BundleWriteResult second = writer.WriteAll(bundles, secondDirectory);

                Assert.AreEqual(1, first.Artifacts.Count);
                Assert.AreEqual(1, second.Artifacts.Count);
                Assert.AreEqual(first.Artifacts[0].Hash, second.Artifacts[0].Hash, "两次构建的内容哈希必须相等");
                Assert.AreEqual(
                    Md5Of(first.Artifacts[0].FilePath),
                    Md5Of(second.Artifacts[0].FilePath),
                    "两次构建的包体字节必须相等，交付文件名才能稳定");
            }
            finally
            {
                BuildPaths.DeleteDirectory(firstDirectory);
                BuildPaths.DeleteDirectory(secondDirectory);
            }
        }
    }
}
