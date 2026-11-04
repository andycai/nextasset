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
    }
}
