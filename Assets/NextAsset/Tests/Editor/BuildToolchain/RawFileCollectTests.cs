using System.IO;
using NextAsset.Editor.Build;
using NextAsset.Editor.Collector;
using NextAsset.Manifest;
using NUnit.Framework;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>
    /// 原生文件收集策略：组上选 RawFile 时文件不进 AssetBundle，
    /// 只登记地址与落盘文件名，并原样拷进交付目录、写进清单 v4 的原生文件表。
    /// <para>
    /// 热更 dll 与配置表走这条通道：它们不是 Unity 资源，交给 AssetBundle 只会多一层装载开销。
    /// </para>
    /// </summary>
    public sealed class RawFileCollectTests
    {
        private static CollectorConfig NewConfig(params CollectGroup[] groups)
        {
            CollectorConfig config = UnityEngine.ScriptableObject.CreateInstance<CollectorConfig>();
            for (int i = 0; i < groups.Length; i++)
            {
                // EnsurePackages 会先建出名为 core 的默认包；AddPackage("core") 因重名返回 null。
                // 这里用 AddGroup 写进既有包，与仓库其它构建用例一致。
                config.FirstPackage.Groups.Add(groups[i]);
            }

            return config;
        }

        private static CollectGroup Group(string name, string collectPath, EBundlePackStrategy strategy)
        {
            return new CollectGroup
            {
                Name = name,
                CollectPath = collectPath,
                PackStrategy = strategy,
                AddressRule = EAddressRule.AddressByFileName,
            };
        }

        private static CollectorContext Context(ICollectorAssetSource source)
        {
            return new CollectorContext { Source = source };
        }

        // 选 RawFile 的文件不得出现在包划分里：它没有包体，进包只会让构建失败或产出空包。
        [Test]
        public void RawFileStrategy_ProducesNoBundles()
        {
            var source = new TestAssetSource()
                .Add("Assets/Raw/hotfix.dll")
                .Add("Assets/Raw/config.bytes");

            CollectResult collect = CollectorRunner.Run(
                NewConfig(Group("raw", "Assets/Raw", EBundlePackStrategy.RawFile)),
                Context(source));

            Assert.IsTrue(collect.Success, collect.ErrorMessage);
            Assert.AreEqual(0, collect.Bundles.Count, "原生文件不参与包划分");
            Assert.AreEqual(2, collect.RawFiles.Count, "两个文件都应登记为原生文件");
        }

        // 登记项必须带地址与落盘文件名：运行期按地址读、远端按文件名取，两者缺一不可。
        [Test]
        public void RawFileStrategy_RecordsAddressAndFileName()
        {
            var source = new TestAssetSource().Add("Assets/Raw/hotfix.dll");

            CollectResult collect = CollectorRunner.Run(
                NewConfig(Group("raw", "Assets/Raw", EBundlePackStrategy.RawFile)),
                Context(source));

            Assert.IsTrue(collect.Success, collect.ErrorMessage);
            Assert.AreEqual(1, collect.RawFiles.Count);

            CollectedRawFile rawFile = collect.RawFiles[0];
            Assert.IsNotEmpty(rawFile.Address);
            Assert.AreEqual("hotfix.dll", rawFile.FileName);
            Assert.AreEqual("Assets/Raw/hotfix.dll", rawFile.SourcePath);
        }

        // 清单只记地址，不记工程路径：真机不该看到 Assets/ 下的绝对位置。
        [Test]
        public void RawFileStrategy_AddressHasNoProjectExtension()
        {
            var source = new TestAssetSource().Add("Assets/Raw/config.bytes");

            CollectResult collect = CollectorRunner.Run(
                NewConfig(Group("raw", "Assets/Raw", EBundlePackStrategy.RawFile)),
                Context(source));

            Assert.IsTrue(collect.Success, collect.ErrorMessage);
            string address = collect.RawFiles[0].Address;
            Assert.IsFalse(address.EndsWith(".bytes"), "按文件名寻址应去掉扩展名，实际: " + address);
        }
    }
}
