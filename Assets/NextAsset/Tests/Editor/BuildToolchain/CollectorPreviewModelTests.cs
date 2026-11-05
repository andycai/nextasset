using System.Collections.Generic;
using NextAsset.Editor.Collector;
using NUnit.Framework;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>
    /// 收集预览的下钻：从「N 个包」进到「这个包里有哪些资源、寻址键是什么」。
    /// 抽屉逻辑抽成纯模型才能断言；放在 OnGUI 里就只剩肉眼验收。
    /// </summary>
    [TestFixture]
    public sealed class CollectorPreviewModelTests
    {
        private static CollectResult Result(params CollectedBundle[] bundles)
        {
            var result = new CollectResult { Success = true };
            for (int i = 0; i < bundles.Length; i++)
            {
                result.Bundles.Add(bundles[i]);
                for (int a = 0; a < bundles[i].AssetPaths.Count; a++)
                {
                    result.Assets.Add(bundles[i].AssetPaths[a]);
                }
            }

            return result;
        }

        private static CollectedBundle Bundle(string name, params string[] assets)
        {
            return new CollectedBundle(name, assets, new[] { "base" });
        }

        // 未设关键词时两个列表完整可见，默认选中第一个包。
        [Test]
        public void Bind_ShowsEveryBundleAndFirstBundleAssets()
        {
            var model = new CollectorPreviewModel();
            model.Bind(Result(
                Bundle("art", "Assets/Art/a.png", "Assets/Art/b.png"),
                Bundle("ui", "Assets/UI/c.png")));

            Assert.AreEqual(2, model.VisibleBundles.Count);
            Assert.AreEqual("art", model.SelectedBundle.BundleName);
            Assert.AreEqual(2, model.VisibleAssets.Count);
        }

        // 关键词命中包名，或命中包内某条资源路径；两种都要能筛出来。
        [Test]
        public void Filter_MatchesBundleNameOrAnyAssetPath()
        {
            var model = new CollectorPreviewModel();
            model.Bind(Result(
                Bundle("art", "Assets/Art/a.png"),
                Bundle("ui", "Assets/UI/button.png")));

            model.SetFilter("button");
            Assert.AreEqual(1, model.VisibleBundles.Count, "按资源路径筛选失败");
            Assert.AreEqual("ui", model.SelectedBundle.BundleName);

            model.SetFilter("art");
            Assert.AreEqual(1, model.VisibleBundles.Count, "按包名筛选失败");
            Assert.AreEqual("art", model.SelectedBundle.BundleName);

            model.SetFilter(string.Empty);
            Assert.AreEqual(2, model.VisibleBundles.Count, "清空关键词后应恢复全部");
        }

        // 切换选中包时资源列表跟着换，且筛选关键词仍然生效。
        [Test]
        public void SelectVisibleBundle_SwitchesAssetsAndKeepsFilter()
        {
            var model = new CollectorPreviewModel();
            model.Bind(Result(
                Bundle("art", "Assets/Art/a.png", "Assets/Art/keep.png"),
                Bundle("ui", "Assets/UI/keep.png")));

            model.SelectVisibleBundle(1);
            Assert.AreEqual("ui", model.SelectedBundle.BundleName);
            Assert.AreEqual(1, model.VisibleAssets.Count);

            model.SetFilter("keep");
            Assert.AreEqual(2, model.VisibleBundles.Count);
            model.SelectVisibleBundle(0);
            Assert.AreEqual("art", model.SelectedBundle.BundleName);
            Assert.AreEqual(1, model.VisibleAssets.Count, "关键词 keep 应把 a.png 过滤掉");
            Assert.AreEqual("Assets/Art/keep.png", model.VisibleAssets[0]);
        }

        // 越界选择被忽略，不能把 VisibleBundleIndex 弄坏；没有匹配时 SelectedBundle 为 null。
        [Test]
        public void OutOfRangeSelection_IsIgnored_AndEmptyFilterYieldsNullSelection()
        {
            var model = new CollectorPreviewModel();
            model.Bind(Result(Bundle("art", "Assets/Art/a.png")));

            model.SelectVisibleBundle(99);
            Assert.AreEqual("art", model.SelectedBundle.BundleName);

            model.SetFilter("nothing-matches-this");
            Assert.AreEqual(0, model.VisibleBundles.Count);
            Assert.IsNull(model.SelectedBundle);
            Assert.AreEqual(0, model.VisibleAssets.Count);
        }

        // 绑定 null 必须清空而不是抛异常：收集失败时窗口仍要能重绘。
        [Test]
        public void BindNull_ClearsInsteadOfThrowing()
        {
            var model = new CollectorPreviewModel();
            model.Bind(Result(Bundle("art", "Assets/Art/a.png")));
            model.Bind(null);

            Assert.AreEqual(0, model.VisibleBundles.Count);
            Assert.IsNull(model.SelectedBundle);
            Assert.AreEqual(0, model.VisibleAssets.Count);
        }

        // 空关键词必须匹配一切（含 null 包名），否则清空筛选后列表会空。
        [Test]
        public void MatchesBundle_EmptyKeywordMatchesEverything()
        {
            Assert.IsTrue(CollectorPreviewModel.MatchesBundle(Bundle("art", "Assets/Art/a.png"), string.Empty));
            Assert.IsFalse(CollectorPreviewModel.MatchesBundle(null, string.Empty));
        }

        // 大小写不敏感：工程里路径大小写混用是常态。
        [Test]
        public void Filter_IsCaseInsensitive()
        {
            var model = new CollectorPreviewModel();
            model.Bind(Result(Bundle("Art", "Assets/Art/A.PNG")));

            model.SetFilter("assets/art");
            Assert.AreEqual(1, model.VisibleBundles.Count);
        }

        // 包内资源同时受关键词约束：预览里看到的就是筛选后的结果，不是全量。
        [Test]
        public void AssetList_IsAlsoFilteredByKeyword()
        {
            var model = new CollectorPreviewModel();
            model.Bind(Result(Bundle("art", "Assets/Art/a.png", "Assets/Art/a.mat", "Assets/Art/b.png")));

            model.SetFilter("a.png");
            Assert.AreEqual(1, model.VisibleBundles.Count);
            Assert.AreEqual(1, model.VisibleAssets.Count);
            Assert.AreEqual("Assets/Art/a.png", model.VisibleAssets[0]);
        }
    }
}
