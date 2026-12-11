using System.IO;
using NextAsset.Editor.Collector;
using NextAsset.Editor.Tools;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NextAsset.ShaderVariants.Tests
{
    /// <summary>
    /// 变体收集器的端到端用例：在临时资产目录里造材质，真实渲染一遍，
    /// 断言输出集合非空且覆盖这些材质用到的着色器。
    /// </summary>
    public sealed class ShaderVariantCollectorTests
    {
        private const string GeneratedRoot = "Assets/NextAssetGenerated";
        private const string RootFolder = GeneratedRoot + "/SvcTest";
        private const string MaterialFolder = RootFolder + "/Materials";
        private const string ExtraFolder = RootFolder + "/Extra";
        private const string OutputPath = RootFolder + "/collected.shadervariants";

        private CollectorConfig m_Config;

        [SetUp]
        public void SetUp()
        {
            DeleteGeneratedFolders();
            EnsureFolder(GeneratedRoot);
            EnsureFolder(RootFolder);
            EnsureFolder(MaterialFolder);
            EnsureFolder(ExtraFolder);

            CreateMaterial(MaterialFolder + "/probe_a.mat");
            CreateMaterial(ExtraFolder + "/probe_b.mat");

            m_Config = ScriptableObject.CreateInstance<CollectorConfig>();
            CollectorPackage package = m_Config.FirstPackage;
            CollectGroup group = m_Config.AddGroup(package, "probe");
            group.CollectPath = MaterialFolder;
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Config != null)
            {
                Object.DestroyImmediate(m_Config);
                m_Config = null;
            }

            DeleteGeneratedFolders();
        }

        [Test]
        public void Collect_WritesNonEmptyCollectionCoveringCollectedShaders()
        {
            ShaderVariantCollectResult result = ShaderVariantCollector.Collect(
                m_Config, m_Config.FirstPackage.Name, OutputPath);

            Assert.IsTrue(result.Success, result.Error);
            Assert.AreEqual(1, result.MaterialCount, "只应照到收集组路径下的材质");
            Assert.GreaterOrEqual(result.ShaderCount, 1, "集合里至少要有一个着色器");
            Assert.Greater(result.VariantCount, 0, "渲染后必须记录到变体");

            var collection = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(result.SavePath);
            Assert.IsNotNull(collection, "输出资产应能被 AssetDatabase 读到");
            Assert.Greater(collection.variantCount, 0);
            Assert.Contains("Unlit/Color", result.Shaders);
        }

        [Test]
        public void Collect_ExtraFoldersAddTheirMaterials()
        {
            ShaderVariantCollectResult result = ShaderVariantCollector.Collect(
                m_Config,
                m_Config.FirstPackage.Name,
                OutputPath,
                new[] { ExtraFolder });

            Assert.IsTrue(result.Success, result.Error);
            Assert.AreEqual(2, result.MaterialCount, "额外目录里的材质也应进入球阵");
            Assert.Contains(ExtraFolder + "/probe_b.mat", result.Materials);
        }

        [Test]
        public void AddToGroup_CreatesSingleFileGroupAndReusesIt()
        {
            ShaderVariantCollectResult result = ShaderVariantCollector.Collect(
                m_Config, m_Config.FirstPackage.Name, OutputPath);
            Assert.IsTrue(result.Success, result.Error);

            CollectGroup first = ShaderVariantCollector.AddToGroup(
                m_Config, m_Config.FirstPackage.Name, result.SavePath);
            CollectGroup second = ShaderVariantCollector.AddToGroup(
                m_Config, m_Config.FirstPackage.Name, result.SavePath);

            Assert.AreSame(first, second, "同一路径重复纳入应复用原组");
            Assert.AreEqual(result.SavePath, first.CollectPath);
            Assert.AreEqual("shader_variants", first.Name);

            CollectResult collected = CollectorRunner.Run(
                m_Config,
                new CollectorContext { Source = new AssetDatabaseCollectorSource(Directory.GetCurrentDirectory()) },
                m_Config.FirstPackage.Name);
            Assert.IsTrue(collected.Success, collected.ErrorMessage);
            Assert.Contains(result.SavePath, collected.Assets);
        }

        private static void CreateMaterial(string path)
        {
            Shader shader = Shader.Find("Unlit/Color");
            Assert.IsNotNull(shader, "测试依赖内置 Unlit/Color 着色器");
            var material = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
            AssetDatabase.CreateAsset(material, path);
        }

        /// <summary>只建缺失的那一级：目录已存在时 <c>CreateFolder</c> 会造出带序号的副本。</summary>
        private static void EnsureFolder(string path)
        {
            if (!AssetDatabase.IsValidFolder(path))
            {
                AssetDatabase.CreateFolder(Path.GetDirectoryName(path), Path.GetFileName(path));
            }
        }

        /// <summary>删掉生成根与历史残留（带序号副本、孤立 meta），让回归后工作树保持干净。</summary>
        private static void DeleteGeneratedFolders()
        {
            if (AssetDatabase.IsValidFolder(GeneratedRoot))
            {
                AssetDatabase.DeleteAsset(GeneratedRoot);
            }

            foreach (string folder in Directory.GetDirectories("Assets", "NextAssetGenerated*"))
            {
                AssetDatabase.DeleteAsset(folder.Replace('\\', '/'));
            }

            foreach (string meta in Directory.GetFiles("Assets", "NextAssetGenerated*.meta"))
            {
                AssetDatabase.DeleteAsset(meta.Replace('\\', '/'));
            }
        }
    }
}
