using System;
using NUnit.Framework;
using NextAsset.DiagnosticsPlayer.Editor;

namespace NextAsset.Diagnostics.Tests
{
    /// <summary>
    /// 真机冒烟：构建一个真实播放器，在里面验诊断快照采集与变体集合是否随包生效。
    /// 要构建播放器、耗时数分钟，因此标 <c>Explicit</c>——按名字过滤时才跑：
    /// <code>
    /// Unity -batchmode -projectPath . -runTests -testPlatform EditMode \
    ///   -testFilter NextAsset.Diagnostics.Tests.PlayerSmokeTests -testResults /tmp/player-smoke.xml
    /// </code>
    /// </summary>
    public sealed class PlayerSmokeTests
    {
        [Test]
        [Explicit("构建并运行真实播放器，耗时数分钟")]
        public void Player_CapturesDiagnosticsAndKeepsShaderVariants()
        {
            Assert.IsTrue(
                DiagnosticSmokeBuilder.TryRun(out string detail),
                "真机冒烟失败：\n" + detail);
            TestContext.Out.WriteLine(detail);
        }
    }
}
