using System.IO;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>
    /// 收集配置的结构性编辑必须可撤销：窗口里误删一个收集组、改错包名，
    /// 原先 Ctrl+Z 完全无效（整个 Editor 目录 0 处 Undo.RecordObject）。
    /// 这些断言要求真资产：撤销记录依赖资产身份，纯内存实例测不出真实行为。
    /// </summary>
    [TestFixture]
    public sealed class CollectorConfigEditTests
    {
        private const string TempFolder = "Assets/NextAssetTests_Temp";
        private CollectorConfig m_Config;
        private string m_AssetPath;

        [SetUp]
        public void SetUp()
        {
            Undo.ClearAll();
            if (!AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.CreateFolder("Assets", "NextAssetTests_Temp");
            }

            m_AssetPath = AssetDatabase.GenerateUniqueAssetPath(TempFolder + "/CollectorConfig.asset");
            m_Config = ScriptableObject.CreateInstance<CollectorConfig>();
            AssetDatabase.CreateAsset(m_Config, m_AssetPath);
            AssetDatabase.SaveAssets();
        }

        [TearDown]
        public void TearDown()
        {
            Undo.ClearAll();
            if (m_Config != null)
            {
                AssetDatabase.DeleteAsset(m_AssetPath);
            }

            m_Config = null;

            // 目录也要清掉：只删资产会留下一个空目录与 .meta，污染工作树。
            if (AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.DeleteAsset(TempFolder);
            }

            AssetDatabase.SaveAssets();
        }

        // 添加收集组可撤销：撤销后组数回到 0。
        [Test]
        public void AddGroup_IsUndoable()
        {
            CollectorPackage package = m_Config.FirstPackage;
            Assert.AreEqual(0, package.Groups.Count);

            CollectGroup created = CollectorConfigEdit.AddGroup(m_Config, package, "art");
            Assert.IsNotNull(created);
            Assert.AreEqual(1, package.Groups.Count);

            Undo.PerformUndo();

            Assert.AreEqual(0, m_Config.FirstPackage.Groups.Count, "撤销后收集组没有回退");
        }

        // 删除收集组可撤销：撤销后组名回来。
        [Test]
        public void RemoveGroupAt_IsUndoable()
        {
            CollectorPackage package = m_Config.FirstPackage;
            CollectorConfigEdit.AddGroup(m_Config, package, "art");
            Undo.ClearAll();

            Assert.IsTrue(CollectorConfigEdit.RemoveGroupAt(m_Config, package, 0));
            Assert.AreEqual(0, package.Groups.Count);

            Undo.PerformUndo();

            Assert.AreEqual(1, m_Config.FirstPackage.Groups.Count, "撤销后收集组没有恢复");
            Assert.AreEqual("art", m_Config.FirstPackage.Groups[0].Name, "恢复的组名不对");
        }

        // 调整组顺序可撤销。
        [Test]
        public void MoveGroup_IsUndoable()
        {
            CollectorPackage package = m_Config.FirstPackage;
            CollectorConfigEdit.AddGroup(m_Config, package, "a");
            CollectorConfigEdit.AddGroup(m_Config, package, "b");
            Undo.ClearAll();

            Assert.IsTrue(CollectorConfigEdit.MoveGroup(m_Config, package, 0, 1));
            Assert.AreEqual("b", m_Config.FirstPackage.Groups[0].Name);

            Undo.PerformUndo();

            Assert.AreEqual("a", m_Config.FirstPackage.Groups[0].Name, "撤销后组顺序没有回退");
        }

        // 添加收集包可撤销。
        [Test]
        public void AddPackage_IsUndoable()
        {
            int before = m_Config.Packages.Count;
            CollectorPackage created = CollectorConfigEdit.AddPackage(m_Config, "extra");
            Assert.IsNotNull(created);
            Assert.AreEqual(before + 1, m_Config.Packages.Count);

            Undo.PerformUndo();

            Assert.AreEqual(before, m_Config.Packages.Count, "撤销后收集包没有回退");
        }

        // 删除收集包可撤销；但「删到只剩 0 个」必须拒绝，且不留下空撤销步。
        [Test]
        public void RemovePackageAt_RefusesLastPackageWithoutRecordingUndo()
        {
            Assert.AreEqual(1, m_Config.Packages.Count);

            // 只剩一个包时拒绝：配置必须始终有可用容器。
            Assert.IsFalse(CollectorConfigEdit.RemovePackageAt(m_Config, 0));
            Assert.AreEqual(1, m_Config.Packages.Count);

            // 越界同样拒绝。
            Assert.IsFalse(CollectorConfigEdit.RemovePackageAt(m_Config, 5));
            Assert.IsFalse(CollectorConfigEdit.RemovePackageAt(m_Config, -1));
        }

        // 重名包必须拒绝（且不改动配置）：重名会让构建与运行期按名取包时产生歧义。
        [Test]
        public void AddPackage_RejectsDuplicateAndEmptyName()
        {
            int before = m_Config.Packages.Count;

            Assert.IsNull(CollectorConfigEdit.AddPackage(m_Config, m_Config.Packages[0].Name));
            Assert.IsNull(CollectorConfigEdit.AddPackage(m_Config, string.Empty));
            Assert.IsNull(CollectorConfigEdit.AddPackage(m_Config, null));
            Assert.AreEqual(before, m_Config.Packages.Count, "被拒绝的添加不应改变包数");

            // 被拒绝的添加也不应留下撤销步：撤销一次不该把已有包撤掉。
            Undo.PerformUndo();
            Assert.AreEqual(before, m_Config.Packages.Count, "被拒绝的操作留下了撤销步");
        }

        // 越界删除不记录撤销：否则每点一次误操作都要多按一次 Ctrl+Z 才恢复。
        [Test]
        public void RemoveGroupAt_OutOfRange_DoesNotRecordUndo()
        {
            CollectorPackage package = m_Config.FirstPackage;
            CollectorConfigEdit.AddGroup(m_Config, package, "art");
            Undo.ClearAll();

            Assert.IsFalse(CollectorConfigEdit.RemoveGroupAt(m_Config, package, 9));
            Assert.AreEqual(1, package.Groups.Count);

            Undo.PerformUndo();
            Assert.AreEqual(1, m_Config.FirstPackage.Groups.Count, "越界删除留下了撤销步");
        }

        // null 配置不抛异常：窗口在资产被删后仍可能触发回调。
        [Test]
        public void NullConfig_IsSafe()
        {
            Assert.IsNull(CollectorConfigEdit.AddPackage(null, "x"));
            Assert.IsNull(CollectorConfigEdit.AddGroup(null, null, "x"));
            Assert.IsFalse(CollectorConfigEdit.RemovePackageAt(null, 0));
            Assert.IsFalse(CollectorConfigEdit.MoveGroup(null, null, 0, 1));
            Assert.DoesNotThrow(() => CollectorConfigEdit.RecordFieldEdit(null, "x"));
        }
    }
}
