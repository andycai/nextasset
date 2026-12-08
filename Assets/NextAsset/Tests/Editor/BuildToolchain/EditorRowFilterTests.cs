using System;
using NextAsset.Editor;
using NUnit.Framework;

namespace NextAsset.BuildToolchain.Tests
{
    /// <summary>
    /// 编辑器列表过滤缓存。IMGUI 的 OnGUI 每次鼠标移动都会跑，
    /// 过滤写在 Draw 里就是每帧 O(n)；这里钉住「输入没变就不该重算」。
    /// </summary>
    [TestFixture]
    public sealed class EditorRowFilterTests
    {
        private static bool Contains(string keyword, string value)
        {
            return value.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // 同一份数据、同样的关键词、同样的行数：只应重算一次。
        [Test]
        public void Ensure_DoesNotRecomputeWhenNothingChanged()
        {
            var filter = new EditorRowFilter();
            object source = new object();
            string[] rows = { "alpha", "beta", "gamma" };

            for (int frame = 0; frame < 10; frame++)
            {
                filter.Ensure(source, "a", rows.Length, i => Contains("a", rows[i]));
            }

            Assert.AreEqual(1, filter.RecomputeCount, "输入没变却重算了：每帧 O(n) 没有解决");
        }

        // 关键词变化必须重算，且结果跟着变。
        [Test]
        public void Ensure_RecomputesWhenKeywordChanges()
        {
            var filter = new EditorRowFilter();
            object source = new object();
            string[] rows = { "alpha", "beta", "gamma" };

            filter.Ensure(source, "a", rows.Length, i => Contains("a", rows[i]));
            Assert.AreEqual(3, filter.Rows.Count);

            filter.Ensure(source, "et", rows.Length, i => Contains("et", rows[i]));
            Assert.AreEqual(1, filter.Rows.Count);
            Assert.AreEqual(1, filter.Rows[0], "应命中 beta（下标 1）");

            filter.Ensure(source, string.Empty, rows.Length, i => Contains(string.Empty, rows[i]));
            Assert.AreEqual(3, filter.Rows.Count, "空关键词应命中全部");
        }

        // 换了数据源实例（重新载入报告）必须重算，不能读到上一份报告的行。
        [Test]
        public void Ensure_RecomputesWhenSourceInstanceChanges()
        {
            var filter = new EditorRowFilter();
            object first = new object();
            object second = new object();
            string[] rows = { "keep", "drop" };

            filter.Ensure(first, "keep", rows.Length, i => Contains("keep", rows[i]));
            Assert.AreEqual(1, filter.Rows.Count);

            filter.Ensure(second, "keep", rows.Length, i => Contains("keep", rows[i]));
            Assert.AreEqual(2, filter.RecomputeCount, "换数据源实例没有重算");
        }

        // 行数变化（运行期包体增减）必须重算，否则会漏掉新增的行。
        [Test]
        public void Ensure_RecomputesWhenRowCountChanges()
        {
            var filter = new EditorRowFilter();
            object source = new object();

            filter.Ensure(source, "x", 1, i => true);
            Assert.AreEqual(1, filter.Rows.Count);

            filter.Ensure(source, "x", 5, i => true);
            Assert.AreEqual(5, filter.Rows.Count, "行数增加后没有重算");
            Assert.AreEqual(2, filter.RecomputeCount);
        }

        // null 数据源与 null 断言不得抛异常：窗口在报告被关掉后仍会重绘。
        [Test]
        public void Ensure_HandlesNullSourceAndMatcher()
        {
            var filter = new EditorRowFilter();

            Assert.DoesNotThrow(() => filter.Ensure(null, "a", 3, i => true));
            Assert.AreEqual(0, filter.Rows.Count);

            Assert.DoesNotThrow(() => filter.Ensure(new object(), "a", 3, null));
            Assert.AreEqual(0, filter.Rows.Count);

            Assert.DoesNotThrow(() => filter.Ensure(new object(), null, 0, i => true));
            Assert.AreEqual(0, filter.Rows.Count);
        }

        // Invalidate 后必须重算（窗口显式要求刷新时用）。
        [Test]
        public void Invalidate_ForcesRecompute()
        {
            var filter = new EditorRowFilter();
            object source = new object();

            filter.Ensure(source, "a", 2, i => true);
            Assert.AreEqual(1, filter.RecomputeCount);

            filter.Invalidate();
            filter.Ensure(source, "a", 2, i => true);
            Assert.AreEqual(2, filter.RecomputeCount, "Invalidate 之后没有重算");
        }

        // 反向检查：重算次数真的是 1 而不是「每次都算但结果相同」——
        // 用计数断言而不是结果断言，才能区分「缓存生效」与「碰巧答案一样」。
        [Test]
        public void Ensure_CountsRecomputeNotResultIdentity()
        {
            var filter = new EditorRowFilter();
            object source = new object();

            for (int i = 0; i < 100; i++)
            {
                filter.Ensure(source, "same", 3, j => true);
            }

            Assert.AreEqual(1, filter.RecomputeCount);
            Assert.AreEqual(3, filter.Rows.Count);
        }

        // Matches 是四个窗口共用的判定：原来在报告窗口、收集预览、包体列表各写一遍，语义必须一字不差。
        [Test]
        public void Matches_EmptyKeyword_AcceptsEverythingIncludingNull()
        {
            Assert.IsTrue(EditorRowFilter.Matches(null, null));
            Assert.IsTrue(EditorRowFilter.Matches(string.Empty, null));
            Assert.IsTrue(EditorRowFilter.Matches(string.Empty, "Assets/a.prefab"));
        }

        [Test]
        public void Matches_Keyword_IsCaseInsensitiveSubstring()
        {
            Assert.IsTrue(EditorRowFilter.Matches("prefab", "Assets/UI/Root.prefab"));
            Assert.IsTrue(EditorRowFilter.Matches("ASSETS/ui", "Assets/UI/Root.prefab"));
        }

        [Test]
        public void Matches_Keyword_DoesNotMatchNullOrAbsentValue()
        {
            Assert.IsFalse(EditorRowFilter.Matches("prefab", null), "null 不是命中");
            Assert.IsFalse(EditorRowFilter.Matches("prefab", "Assets/UI/Root.mat"));
        }
    }
}
