using NUnit.Framework;

namespace NextAsset.Editor.Tools.Tests
{
    /// <summary>对比结果的 JSON 导出：给 CI 与工单粘贴用，字段名与数值必须可被机器读取。</summary>
    public sealed class PackageComparisonJsonTests
    {
        [Test]
        public void 导出包含汇总与逐包体行()
        {
            var result = new PackageComparisonResult
            {
                Success = true,
                OldVersion = "1.0.0",
                NewVersion = "1.1.0",
                OldTotalBytes = 100,
                NewTotalBytes = 150,
                DownloadBytes = 60,
                AddedCount = 1,
                ChangedCount = 1,
                RemovedCount = 0,
            };
            result.Changes.Add(new BundleChange { BundleName = "core", Change = EBundleChange.Changed, OldSize = 100, NewSize = 150 });
            result.Changes.Add(new BundleChange { BundleName = "new", Change = EBundleChange.Added, OldSize = 0, NewSize = 60 });

            string json = result.ToJson();

            StringAssert.Contains("\"oldVersion\":\"1.0.0\"", json);
            StringAssert.Contains("\"newVersion\":\"1.1.0\"", json);
            StringAssert.Contains("\"downloadBytes\":60", json);
            StringAssert.Contains("\"addedCount\":1", json);
            StringAssert.Contains("\"bundleName\":\"core\"", json);
            StringAssert.Contains("\"change\":\"changed\"", json);
            StringAssert.Contains("\"bundleName\":\"new\"", json);
        }

        [Test]
        public void 导出转义引号与反斜杠()
        {
            var result = new PackageComparisonResult { Success = false, Error = "路径 \"C:\\out\" 不可读" };

            string json = result.ToJson();

            StringAssert.Contains("路径 \\\"C:\\\\out\\\" 不可读", json);
        }
    }
}
