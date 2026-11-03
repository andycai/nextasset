using System;
using System.IO;
using System.Linq;
using NextAsset.FileAccess;
using NUnit.Framework;
using UnityEngine;

namespace NextAsset.Platforms.Tests
{
    /// <summary>
    /// 平台适配的默认回落语义与选择逻辑验收。平台真机/浏览器行为为人工验收项，
    /// 相关用例以显式跳过标记，不在本套件中断言通过。
    /// </summary>
    [TestFixture]
    public class PlatformBridgeFallbackTests
    {
        /// <summary>平台判定只允许出现在平台实现目录内的编译符号。</summary>
        private static readonly string[] PlatformTokens =
        {
            "UNITY_WEBGL",
            "UNITY_WECHAT_MINI_GAME",
            "WEIXINMINIGAME",
            "UNITY_DOUYIN_MINIGAME",
            "DOUYINMINIGAME",
        };

        [SetUp]
        public void SetUp()
        {
            PlatformBridgeSelector.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            PlatformBridgeSelector.Reset();
        }

        // AC-6 / REQ-6：未启用任何平台定义时选择默认桥接，工程可编译且默认实现走失败结论路径。
        [Test]
        public void NoPlatformDefine_SelectsUnavailableBridge_AndCachesResult()
        {
            IPlatformBridge bridge = PlatformBridgeSelector.Select();
            Assert.IsNotNull(bridge);
            Assert.IsInstanceOf<UnavailablePlatformBridge>(bridge);
            Assert.AreEqual(EPlatformBridgeKind.Unavailable, PlatformBridgeSelector.SelectedKind);
            Assert.AreSame(bridge, PlatformBridgeSelector.Select(), "选择结果应在装配阶段缓存，不每次重判");

            FileAccessSet set = FileAccessFactory.Create(EFileAccessMode.Online, "com.nextasset.test", bridge);
            Assert.IsNotNull(set.ReadOnly);
            Assert.IsInstanceOf<PlatformFileAccess>(set.Writable);
            Assert.DoesNotThrow(() =>
            {
                Assert.IsFalse(set.Writable.ReadAllBytes("pkg/data.bin").Success);
            });
        }

        // AC-8 / REQ-9：未提供实现的平台得到明确不可用结论并携带描述，不产生未捕获异常。
        [Test]
        public void UnavailableBridge_ReportsFailuresWithReason_WithoutThrowing()
        {
            IPlatformBridge bridge = PlatformBridgeSelector.Select();
            Assert.DoesNotThrow(() =>
            {
                Assert.IsFalse(bridge.Exists("pkg/data.bin"));

                Assert.IsFalse(bridge.TryReadAllBytes("pkg/data.bin", out byte[] data, out string readError));
                Assert.IsNull(data);
                Assert.IsNotEmpty(readError);

                Assert.IsFalse(bridge.TryWriteAllBytes("pkg/data.bin", new byte[] { 1 }, out string writeError));
                Assert.IsNotEmpty(writeError);

                Assert.IsFalse(bridge.TryDelete("pkg/data.bin", out string deleteError));
                Assert.IsNotEmpty(deleteError);

                Assert.IsFalse(bridge.TryListFiles("pkg", out string[] files, out string listError));
                Assert.IsNull(files);
                Assert.IsNotEmpty(listError);

                Assert.IsFalse(bridge.TryGetSize("pkg/data.bin", out long size, out string sizeError));
                Assert.AreEqual(0L, size);
                Assert.IsNotEmpty(sizeError);

                Assert.IsFalse(bridge.TryStartRequest("https://example.invalid/pkg.bin", out string requestId, out string requestError));
                Assert.IsNull(requestId);
                Assert.IsNotEmpty(requestError);

                Assert.IsFalse(bridge.TryGetRequestProgress("req-0", out float progress, out string progressError));
                Assert.AreEqual(0f, progress);
                Assert.IsNotEmpty(progressError);

                Assert.IsFalse(bridge.TryCancelRequest("req-0", out string cancelError));
                Assert.IsNotEmpty(cancelError);
            });
        }

        // AC-7 / REQ-7：平台条件编译只落在平台实现目录，上层加载与下载代码不含平台判定。
        [Test]
        public void PlatformConditionals_AreConfinedToPlatformsDirectory()
        {
            string runtimeRoot = Path.Combine(Application.dataPath, "NextAsset", "Runtime");
            string platformsRoot = Path.Combine(runtimeRoot, "Platforms");
            Assert.IsTrue(Directory.Exists(platformsRoot), "平台实现目录应存在: " + platformsRoot);

            string platformPrefix = platformsRoot + Path.DirectorySeparatorChar;
            string[] upperLayerFiles = Directory
                .GetFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.StartsWith(platformPrefix, StringComparison.Ordinal))
                .ToArray();
            Assert.IsNotEmpty(upperLayerFiles, "应存在上层运行时源文件以校验边界");

            foreach (string file in upperLayerFiles)
            {
                string source = File.ReadAllText(file);
                foreach (string token in PlatformTokens)
                {
                    Assert.IsFalse(source.Contains(token), "上层文件不得出现平台判定 " + token + ": " + file);
                }
            }

            string selectorPath = Path.Combine(platformsRoot, "PlatformBridgeSelector.cs");
            Assert.IsTrue(File.Exists(selectorPath), "选择器源文件应存在: " + selectorPath);
            string selectorSource = File.ReadAllText(selectorPath);
            Assert.IsTrue(PlatformTokens.Any(token => selectorSource.Contains(token)), "平台条件编译应收口在 PlatformBridgeSelector");
        }

        // AC-1 / REQ-1：微信真机文件读写与列目录为人工验收项，未验证前显式跳过。
        [Test]
        public void WechatFileAndList_IsPendingManualAcceptance()
        {
            Assert.Ignore("待验收：微信小游戏真机上的写入/读回/列目录未执行；实现位于 WechatPlatformBridge.cs，本轮不断言通过。");
        }

        // AC-2 / REQ-2：微信真机下载为人工验收项。
        [Test]
        public void WechatDownload_IsPendingManualAcceptance()
        {
            Assert.Ignore("待验收：微信小游戏真机上的远端下载写入平台可写目录未执行；实现位于 WechatPlatformBridge.cs。");
        }

        // AC-3 / REQ-3：抖音真机文件与下载为人工验收项。
        [Test]
        public void DouyinFileAndDownload_IsPendingManualAcceptance()
        {
            Assert.Ignore("待验收：抖音小游戏真机上的文件与下载行为未执行；实现位于 DouyinPlatformBridge.cs。");
        }

        // AC-4 / REQ-4：WebGL 包体不落盘为浏览器人工验收项。
        [Test]
        public void WebGLPackageNotPersisted_IsPendingManualAcceptance()
        {
            Assert.Ignore("待验收：WebGL 浏览器中包体不进入本地持久化存储未执行；实现位于 WebGLPlatformBridge.cs。");
        }

        // AC-5 / REQ-5：WebGL 版本记录与清单读回为浏览器人工验收项。
        [Test]
        public void WebGLVersionRoundTrip_IsPendingManualAcceptance()
        {
            Assert.Ignore("待验收：WebGL 浏览器中版本记录与清单的写入读回未执行（设计决策 3 将其归入可写存储）。");
        }

        // AC-9 / REQ-1：微信真机人工验证结论未记录前保持待验收。
        [Test]
        public void WechatManualVerification_IsPendingAcceptance()
        {
            Assert.Ignore("待验收：AC-9 要求微信真机验证结论记录在案，当前无真机执行结果。");
        }
    }
}
