using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NextAsset.Loading.Tests
{
    /// <summary>
    /// 驱动所有权：自动驱动生效时宿主再调 <c>Tick()</c> 会同一帧推进两次。
    /// <para>
    /// 这里锁的是「重复调用会被看见」而不是「被静默接受」——静默接受过的症状是
    /// 准入翻倍、延迟卸载提前，而现场离原因很远，看不出是驱动装了两份。
    /// </para>
    /// </summary>
    public sealed class TickOwnershipTests
    {
        [SetUp]
        public void SetUp()
        {
            NextAssetSystem.ResetAutoDriveForTests();
            NextAssetSystem.EnsureAutoDrive();
        }

        [TearDown]
        public void TearDown()
        {
            // 重置回自动驱动，避免污染同域后续用例（编辑器编辑态默认就是自动驱动）。
            NextAssetSystem.ResetAutoDriveForTests();
            NextAssetSystem.EnsureAutoDrive();
        }

        /// <summary>自动驱动已生效时宿主重复调 Tick：必须发出一次可被测试捕获的警告。</summary>
        [Test]
        public void Host_Tick_While_Auto_Drive_Is_Active_Warns()
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("自动驱动已生效"));
            NextAssetSystem.Tick();
        }

        /// <summary>警告只发一次：每帧刷屏会把真正的告警埋掉。</summary>
        [Test]
        public void Warning_Is_Emitted_Only_Once()
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("自动驱动已生效"));
            NextAssetSystem.Tick();
            NextAssetSystem.Tick();
            NextAssetSystem.Tick();

            // 若上面三次里多发了警告，Unity 会把「没有 Expect 的 Warning」判为用例失败。
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>接管节拍之后不再警告：ManualTick 是合法用法，不该被当成误用。</summary>
        [Test]
        public void Manual_Tick_Does_Not_Warn()
        {
            NextAssetSystem.ManualTick();
            NextAssetSystem.ManualTick();

            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>
        /// Awake 里做的接管不能被 AfterSceneLoad 的启动钩子静默撤销：
        /// 撤销之后自动驱动重新挂上，宿主随后每帧的 Tick 变成同帧推两次，还会背一条「重复调用」的警告。
        /// </summary>
        [Test]
        public void Manual_Takeover_Survives_After_Scene_Load_Bootstrap()
        {
            NextAssetSystem.ManualTick();
            Assert.IsFalse(NextAssetSystem.IsAutoDriveActive, "ManualTick 之后自动驱动必须已拆掉。");

            // AfterSceneLoad 的钩子是私有静态：用反射调它，避免为测试在生产代码上开口子。
            System.Reflection.MethodInfo bootstrap = typeof(NextAssetSystem).GetMethod(
                "RuntimeBootstrap", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.IsNotNull(bootstrap, "找不到 RuntimeBootstrap：钩子改名后这条用例会失效，必须同时更新。");
            bootstrap.Invoke(null, null);

            Assert.IsFalse(
                NextAssetSystem.IsAutoDriveActive,
                "AfterSceneLoad 不许撤销 Awake 里做的接管，否则宿主每帧 Tick 会变成同帧推两次。");

            NextAssetSystem.Tick();
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>新一次播放会话的清理（SubsystemRegistration）仍然要能清掉接管：关域重载时会跨会话残留。</summary>
        [Test]
        public void New_Play_Session_Reset_Clears_Takeover()
        {
            NextAssetSystem.ManualTick();

            System.Reflection.MethodInfo reset = typeof(NextAssetSystem).GetMethod(
                "ResetForNewPlaySession", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.IsNotNull(reset, "找不到 ResetForNewPlaySession：会话清理被删掉后这条用例会失效。");
            reset.Invoke(null, null);

            NextAssetSystem.EnsureAutoDrive();
            Assert.IsTrue(NextAssetSystem.IsAutoDriveActive, "新会话必须能重新挂上自动驱动。");
        }
    }
}
