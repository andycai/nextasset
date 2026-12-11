using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Editor.Build.Tests
{
    /// <summary>命令行覆盖：CI 只会传参数，映射错一个值就构建到错误目录或错误管线。</summary>
    public sealed class BuildCommandTests
    {
        private BuildSettings m_Settings;

        [SetUp]
        public void SetUp()
        {
            m_Settings = ScriptableObject.CreateInstance<BuildSettings>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(m_Settings);
        }

        [Test]
        public void 输出目录与命名样式按命令行覆盖()
        {
            bool ok = BuildCommand.TryApplyCommandLineOverrides(
                m_Settings,
                new[] { "-nextAssetOutput", "Builds/Out", "-nextAssetNameStyle", "BundleName_HashName" },
                out string error);

            Assert.IsTrue(ok, error);
            Assert.AreEqual("Builds/Out", m_Settings.OutputDirectory);
            Assert.AreEqual(EFileNameStyle.BundleName_HashName, m_Settings.FileNameStyle);
        }

        [Test]
        public void 未知命名样式直接失败而不是静默沿用()
        {
            bool ok = BuildCommand.TryApplyCommandLineOverrides(
                m_Settings, new[] { "-nextAssetNameStyle", "NoSuchStyle" }, out string error);

            Assert.IsFalse(ok);
            StringAssert.Contains("NoSuchStyle", error);
        }

        [Test]
        public void 未知构建管线直接失败()
        {
            bool ok = BuildCommand.TryApplyCommandLineOverrides(
                m_Settings, new[] { "-nextAssetPipeline", "NoSuchPipeline" }, out string error);

            Assert.IsFalse(ok);
            StringAssert.Contains("NoSuchPipeline", error);
        }

        [Test]
        public void 未知拷贝选项直接失败()
        {
            bool ok = BuildCommand.TryApplyCommandLineOverrides(
                m_Settings, new[] { "-nextAssetCopy", "NoSuchOption" }, out string error);

            Assert.IsFalse(ok);
            StringAssert.Contains("NoSuchOption", error);
        }

        [Test]
        public void 不拷贝开关压过拷贝选项且与顺序无关()
        {
            bool ok = BuildCommand.TryApplyCommandLineOverrides(
                m_Settings,
                new[] { "-nextAssetNoCopy", "-nextAssetCopy", "ClearAndCopyAll" },
                out string error);

            Assert.IsTrue(ok, error);
            Assert.AreEqual(EBundledCopyOption.None, m_Settings.BundledCopyOption);
        }

        [Test]
        public void 拷贝标签原样传入()
        {
            bool ok = BuildCommand.TryApplyCommandLineOverrides(
                m_Settings, new[] { "-nextAssetCopyTags", "ui;audio" }, out string error);

            Assert.IsTrue(ok, error);
            Assert.AreEqual("ui;audio", m_Settings.BundledCopyTags);
        }

        [Test]
        public void 未给出的参数保持设置资产原值()
        {
            m_Settings.PackageName = "keep";

            bool ok = BuildCommand.TryApplyCommandLineOverrides(
                m_Settings, new[] { "-nextAssetOutput", "Out" }, out string error);

            Assert.IsTrue(ok, error);
            Assert.AreEqual("keep", m_Settings.PackageName);
            Assert.AreEqual(EFileNameStyle.HashName, m_Settings.FileNameStyle);
        }
    }
}
