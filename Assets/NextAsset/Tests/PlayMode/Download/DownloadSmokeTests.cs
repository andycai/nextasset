using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NextAsset.AsyncOperation;
using NextAsset.FileAccess;
using NextAsset.Manifest;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NextAsset.Download.Smoke
{
    [TestFixture]
    public class DownloadSmokeTests
    {
        private const string PackageName = "com.nextasset.smoke";

        private static byte[] BundleContent()
        {
            var data = new byte[64];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte)((i * 13) % 251);
            }

            return data;
        }

        private string m_Root;
        private SandboxFileAccess m_Writable;
        private LocalHttpServer m_Server;
        private RemoteService m_Service;
        private byte[] m_Content;
        private PackageManifest m_Manifest;

        [SetUp]
        public void SetUp()
        {
            m_Root = Path.Combine(Path.GetTempPath(), "NextAssetDownloadSmoke", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Root);
            m_Writable = new SandboxFileAccess(m_Root, PackageName);
            m_Content = BundleContent();
            m_Manifest = new PackageManifest(
                PackageManifest.CurrentFormatVersion,
                PackageName,
                "1.2.3",
                new[] { new AssetEntry("ui/main", 0, "main", new int[0]) },
                new[]
                {
                    new BundleEntry(
                        "bundle-main",
                        DownloadHash.Compute(m_Content),
                        m_Content.Length,
                        new[] { "ui/main" },
                        new[] { "base" }),
                });

            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                { "/" + PackageName + "/version", Encoding.UTF8.GetBytes("1.2.3\n") },
                { "/" + PackageName + "/1.2.3/manifest", ManifestSerializer.ToBytes(m_Manifest) },
                { "/bundle-main", m_Content },
            };
            m_Server = new LocalHttpServer(files);
            m_Service = new RemoteService(m_Server.BaseUrl, PackageName);
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Server != null)
            {
                m_Server.Dispose();
                m_Server = null;
            }

            if (Directory.Exists(m_Root))
            {
                Directory.Delete(m_Root, true);
            }
        }

        /// <summary>
        /// 推进直到完成。上限按真实时间而非帧数：本用例依赖回环 HTTP 往返，
        /// 帧数上限在快速帧或并行负载下会先于网络往返耗尽，导致偶发失败。
        /// </summary>
        private static IEnumerator RunUntilDone(AsyncOperationBase operation, Action tick)
        {
            float deadline = Time.realtimeSinceStartup + 60f;
            while (!operation.IsDone && Time.realtimeSinceStartup < deadline)
            {
                tick();
                yield return null;
            }

            Assert.IsTrue(operation.IsDone, "操作在限定时间内未完成：" + operation.Error);
        }

        // AC-16 / REQ-13 / REQ-14：请求版本、更新清单、构造下载器三步可独立观测，任一步失败不隐式执行后续步骤。
        [UnityTest]
        public IEnumerator AC16_UpdatePrimitives_AreIndependentlyObservable()
        {
            var backend = new UnityWebDownloadBackend();
            var settings = new DownloadSettings(totalConcurrency: 4, vipReservedSlots: 1, maxStartsPerFrame: 4);

            var versionOperation = new RemoteVersionOperation(m_Service, backend);
            versionOperation.Begin();
            yield return RunUntilDone(versionOperation, versionOperation.Tick);
            Assert.IsTrue(versionOperation.IsSucceeded, versionOperation.Error);
            Assert.AreEqual("1.2.3", versionOperation.Version);

            var updateOperation = new UpdateManifestOperation(m_Service, "1.2.3", backend, m_Writable);
            updateOperation.Begin();
            yield return RunUntilDone(updateOperation, updateOperation.Tick);
            Assert.IsTrue(updateOperation.IsSucceeded, updateOperation.Error);
            Assert.IsNotNull(updateOperation.Manifest);
            Assert.AreEqual("1.2.3", updateOperation.Manifest.PackageVersion);
            Assert.IsTrue(m_Writable.Exists(UpdateManifestOperation.ManifestFilePath), "清单校验通过后应落地");

            byte[] manifestOnDisk = m_Writable.ReadAllBytes(UpdateManifestOperation.ManifestFilePath).Value;
            var failingOperation = new UpdateManifestOperation(m_Service, "9.9.9", backend, m_Writable);
            failingOperation.Begin();
            yield return RunUntilDone(failingOperation, failingOperation.Tick);
            Assert.IsFalse(failingOperation.IsSucceeded, "缺失版本的清单请求必须失败");
            Assert.IsNotEmpty(failingOperation.Error);
            CollectionAssert.AreEqual(manifestOnDisk, m_Writable.ReadAllBytes(UpdateManifestOperation.ManifestFilePath).Value, "失败时不得改写本地清单");

            DownloaderOperation downloader = DownloaderOperation.FromTags(
                updateOperation.Manifest,
                new[] { "base" },
                m_Service,
                settings,
                backend,
                m_Writable);
            Assert.AreEqual(1, downloader.Tasks.Count);
            Assert.AreEqual(EDownloadTaskState.Waiting, downloader.Tasks[0].State, "构造下载器不得自动开始传输");

            downloader.Begin();
            yield return RunUntilDone(downloader, downloader.Tick);
            Assert.IsTrue(downloader.IsSucceeded, downloader.Error);
            Assert.IsTrue(m_Writable.Exists("bundle-main"), "包体文件名等于包名");
            CollectionAssert.AreEqual(m_Content, m_Writable.ReadAllBytes("bundle-main").Value);
            Assert.IsFalse(m_Writable.Exists("bundle-main.downloading"), "完成后清理临时文件");
        }

        // AC-17 / REQ-15：编辑器限速下实际速率受约束，且下载流程仍可完成。
        [UnityTest]
        public IEnumerator AC17_SimulatedBackend_HonorsConfiguredRate()
        {
            byte[] content = BundleContent();
            double now = 0;
            var settings = new DownloadSettings(
                totalConcurrency: 1,
                vipReservedSlots: 0,
                maxStartsPerFrame: 1,
                maxRetries: 0,
                backoffSeconds: new double[] { 0 });
            var simulated = new SimulatedDownloadBackend(
                url => url == "http://sim/bundle-sim" ? content : null,
                bytesPerSecond: 100,
                timeProvider: () => now,
                supportsRange: true);
            var request = new DownloadRequest("bundle-sim", "http://sim/bundle-sim", DownloadHash.Compute(content), content.Length);
            var task = new DownloadTask(request, settings, simulated, m_Writable, () => now);
            var scheduler = new DownloadScheduler(settings, () => now);
            scheduler.Submit(task);

            int guard = 0;
            while (!task.IsTerminal && guard++ < 500)
            {
                now += 0.1;
                scheduler.Tick();
                long rateBound = (long)(100.0 * now) + 1;
                Assert.LessOrEqual(task.DownloadedBytes, rateBound, "传输速率不得超过配置速率");
                yield return null;
            }

            Assert.IsTrue(task.IsTerminal, "限速下载应在限定帧数内完成");
            Assert.AreEqual(EDownloadTaskState.Succeeded, task.State, task.Error);
            CollectionAssert.AreEqual(content, m_Writable.ReadAllBytes("bundle-sim").Value);
        }
    }

    /// <summary>测试用本地静态文件服务：支持 Range 请求，验证区间续传与普通下载。</summary>
    internal sealed class LocalHttpServer : IDisposable
    {
        private readonly TcpListener m_Listener;
        private readonly Thread m_AcceptThread;
        private readonly Dictionary<string, byte[]> m_Files;
        private volatile bool m_Stopped;

        public LocalHttpServer(Dictionary<string, byte[]> files)
        {
            m_Files = files;
            m_Listener = new TcpListener(IPAddress.Loopback, 0);
            m_Listener.Start();
            Port = ((IPEndPoint)m_Listener.LocalEndpoint).Port;
            m_AcceptThread = new Thread(AcceptLoop) { IsBackground = true };
            m_AcceptThread.Start();
        }

        public int Port { get; }

        public string BaseUrl => "http://127.0.0.1:" + Port;

        public void Dispose()
        {
            m_Stopped = true;
            try
            {
                m_Listener.Stop();
            }
            catch (Exception)
            {
                // 关闭阶段的异常不影响测试结论。
            }
        }

        private void AcceptLoop()
        {
            while (!m_Stopped)
            {
                try
                {
                    TcpClient client = m_Listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(Handle, client);
                }
                catch (SocketException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (InvalidOperationException)
                {
                    return;
                }
            }
        }

        private void Handle(object state)
        {
            using (var client = (TcpClient)state)
            {
                try
                {
                    client.ReceiveTimeout = 5000;
                    client.SendTimeout = 5000;
                    NetworkStream stream = client.GetStream();
                    string request = ReadHeaders(stream);
                    if (string.IsNullOrEmpty(request))
                    {
                        return;
                    }

                    string[] lines = request.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    string[] requestLine = lines[0].Split(' ');
                    if (requestLine.Length < 2)
                    {
                        return;
                    }

                    string path = Uri.UnescapeDataString(requestLine[1]);
                    int queryIndex = path.IndexOf('?');
                    if (queryIndex >= 0)
                    {
                        path = path.Substring(0, queryIndex);
                    }

                    if (!m_Files.TryGetValue(path, out byte[] content))
                    {
                        Write(stream, "HTTP/1.1 404 Not Found", null, Array.Empty<byte>(), 0, 0, 0);
                        return;
                    }

                    long start = 0;
                    bool partial = false;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (!lines[i].StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string spec = lines[i].Substring(6).Trim();
                        if (!spec.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string range = spec.Substring(6);
                        int dash = range.IndexOf('-');
                        if (dash > 0 && long.TryParse(range.Substring(0, dash), out long parsed))
                        {
                            start = parsed;
                            partial = true;
                        }
                    }

                    if (start > content.Length - 1)
                    {
                        Write(stream, "HTTP/1.1 416 Range Not Satisfiable", null, Array.Empty<byte>(), 0, 0, content.Length);
                        return;
                    }

                    var slice = new byte[content.Length - start];
                    Array.Copy(content, start, slice, 0, slice.Length);
                    if (partial)
                    {
                        Write(stream, "HTTP/1.1 206 Partial Content", "bytes " + start + "-" + (content.Length - 1) + "/" + content.Length, slice, start, content.Length - 1, content.Length);
                    }
                    else
                    {
                        Write(stream, "HTTP/1.1 200 OK", null, slice, start, content.Length - 1, content.Length);
                    }
                }
                catch (Exception)
                {
                    // 单个连接的异常不影响其它请求与测试结论。
                }
            }
        }

        private static string ReadHeaders(NetworkStream stream)
        {
            var builder = new StringBuilder();
            var buffer = new byte[2048];
            int total = 0;
            while (total < 65536)
            {
                int read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                total += read;
                builder.Append(Encoding.ASCII.GetString(buffer, 0, read));
                if (builder.ToString().Contains("\r\n\r\n"))
                {
                    break;
                }
            }

            return builder.ToString();
        }

        private static void Write(NetworkStream stream, string status, string contentRange, byte[] body, long start, long end, long total)
        {
            var header = new StringBuilder();
            header.Append(status).Append("\r\n");
            header.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            header.Append("Content-Type: application/octet-stream\r\n");
            if (contentRange != null)
            {
                header.Append("Content-Range: ").Append(contentRange).Append("\r\n");
            }

            header.Append("Connection: close\r\n\r\n");
            byte[] head = Encoding.ASCII.GetBytes(header.ToString());
            stream.Write(head, 0, head.Length);
            if (body.Length > 0)
            {
                stream.Write(body, 0, body.Length);
            }

            stream.Flush();
        }
    }
}
