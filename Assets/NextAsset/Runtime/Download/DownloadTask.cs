using System;
using System.Collections.Generic;
using System.IO;
using NextAsset.FileAccess;
using NextAsset.Utility;

namespace NextAsset.Download
{
    /// <summary>下载任务状态：等待、传输中、校验中、写入中、成功、失败、已取消、已暂停。</summary>
    public enum EDownloadTaskState
    {
        Waiting = 0,
        Transferring = 1,
        Verifying = 2,
        Writing = 3,
        Succeeded = 4,
        Failed = 5,
        Cancelled = 6,
        Paused = 7,
    }

    /// <summary>
    /// 单个包文件的下载请求：逻辑包名、落盘文件名（由清单命名样式派生）、远端地址、期望哈希、期望 CRC32 与期望大小。
    /// 可以携带一组有序地址；重试时按尝试次数轮转。
    /// </summary>
    public readonly struct DownloadRequest
    {
        private readonly string[] m_Urls;

        public string BundleName { get; }

        /// <summary>落盘文件名；旧调用方不传时等于包名。</summary>
        public string FileName { get; }

        /// <summary>主地址（首次尝试用的地址）。</summary>
        public string Url => m_Urls[0];

        /// <summary>全部候选地址，主地址在下标 0。</summary>
        public IReadOnlyList<string> Urls => m_Urls;

        public string FileHash { get; }

        /// <summary>期望的 CRC32；为 0 表示清单没有记录，退回按 <see cref="FileHash"/> 校验。</summary>
        public uint FileCrc { get; }

        /// <summary>清单记录的整文件大小；未知时为负数。</summary>
        public long FileSize { get; }

        public DownloadRequest(string bundleName, string url, string fileHash, long fileSize)
            : this(bundleName, bundleName, url, fileHash, 0u, fileSize)
        {
        }

        public DownloadRequest(string bundleName, string fileName, string url, string fileHash, uint fileCrc, long fileSize)
            : this(bundleName, fileName, url == null ? null : new[] { url }, fileHash, fileCrc, fileSize)
        {
        }

        public DownloadRequest(string bundleName, string fileName, string[] urls, string fileHash, uint fileCrc, long fileSize)
        {
            BundleName = string.IsNullOrEmpty(bundleName) ? throw new ArgumentException("包名不得为空", nameof(bundleName)) : bundleName;
            FileName = string.IsNullOrEmpty(fileName) ? BundleName : fileName;
            if (urls == null || urls.Length == 0 || string.IsNullOrEmpty(urls[0]))
            {
                throw new ArgumentNullException(nameof(urls));
            }

            m_Urls = urls;
            FileHash = fileHash ?? string.Empty;
            FileCrc = fileCrc;
            FileSize = fileSize;
        }

        /// <summary>按尝试次数取地址：超出地址数时从主地址重新开始轮转。</summary>
        public string GetUrl(int attempt)
        {
            if (m_Urls == null || m_Urls.Length <= 1)
            {
                return Url;
            }

            int index = attempt < 0 ? 0 : attempt % m_Urls.Length;
            return m_Urls[index];
        }
    }

    /// <summary>
    /// 单文件传输任务：持有一次文件传输的完整生命周期（请求、进度、校验、写盘、重试与续传）。
    /// 续传状态只存在内存与本任务的临时文件里，不读取任何既有残留临时文件；应用重启后从零开始。
    /// </summary>
    public sealed class DownloadTask
    {
        private readonly DownloadRequest m_Request;
        private readonly DownloadSettings m_Settings;
        private readonly IDownloadBackend m_Backend;
        private readonly IFileAccess m_Writable;
        private readonly Func<double> m_TimeProvider;
        private readonly Dictionary<string, int> m_RequesterCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> m_RequesterPriorities = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly int m_BasePriority;
        private readonly double m_EnqueueTime;

        /// <summary>已下载内容的完整镜像（始终从文件起点开始），校验与落盘都以它为准。</summary>
        private byte[] m_Content = Array.Empty<byte>();
        private string m_RequestId;
        private string m_Error = string.Empty;
        private EDownloadTaskState m_State = EDownloadTaskState.Waiting;
        private long m_TotalBytes;
        private long m_DownloadedBytes;
        private int m_RetryAttempts;
        private double m_NextStartTime;
        private bool m_StaleArtifactsCleaned;
        private double m_LastProgressAt;
        private int m_LastObservedLength;
        private string m_PhysicalTempPath;
        private long m_StreamedBytes;

        /// <summary>本次落盘请求向服务端请求的起始偏移；用于识别「区间被忽略」的响应。</summary>
        private long m_RequestedOffset;

        /// <summary>是否已因「区间被忽略」从零重下过一次：只重来一次，不无限重试。</summary>
        private bool m_RangeRewound;

        public DownloadTask(
            DownloadRequest request,
            DownloadSettings settings,
            IDownloadBackend backend,
            IFileAccess writable,
            Func<double> timeProvider = null,
            int basePriority = 0)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            if (backend == null)
            {
                throw new ArgumentNullException(nameof(backend));
            }

            if (writable == null)
            {
                throw new ArgumentNullException(nameof(writable));
            }

            m_Request = request;
            m_Settings = settings;
            m_Backend = backend;
            m_Writable = writable;
            m_TimeProvider = timeProvider ?? DefaultTime;
            m_BasePriority = basePriority;
            m_EnqueueTime = m_TimeProvider();
            m_TotalBytes = request.FileSize;

            // 只有三件能力同时具备时才走落盘路径：后端能把响应写进文件、可写来源能给出物理路径、
            // 可写来源能在校验后原子地换名。任一缺失就回落到驻留内存的旧语义，行为不变。
            string physicalTarget = null;
            StreamsToFile = backend is IStreamingDownloadBackend
                && writable is IPhysicalPathProvider pathProvider
                && writable is IFileMover
                && pathProvider.TryGetPhysicalPath(request.FileName, out physicalTarget, out _)
                && !string.IsNullOrEmpty(physicalTarget);

            if (StreamsToFile)
            {
                m_PhysicalTempPath = physicalTarget + ".downloading";
            }
        }

        public string BundleName => m_Request.BundleName;

        /// <summary>落盘文件名：由清单的命名样式派生，包名只作逻辑标识。</summary>
        public string FileName => m_Request.FileName;

        public string Url => m_Request.GetUrl(m_RetryAttempts);

        /// <summary>最终落盘路径。</summary>
        public string TargetPath => m_Request.FileName;

        /// <summary>
        /// 是否走「直接落盘」路径。为真时内存里不保留整包副本，进度与校验都以磁盘为准；
        /// 为假时沿用「整包读入内存再写盘」的旧语义（平台来源、测试替身等）。
        /// </summary>
        public bool StreamsToFile { get; }

        /// <summary>传输期间的内存镜像临时文件路径；只在传输中出现，完成、失败与取消后清理。</summary>
        public string TempPath => m_Request.FileName + ".downloading";

        public long TotalBytes => m_TotalBytes;

        /// <summary>已下载字节数的高水位：只在取得新字节时上升，取消释放内存后仍可用于统计。</summary>
        public long DownloadedBytes => m_DownloadedBytes;

        public float Progress
        {
            get
            {
                if (m_TotalBytes <= 0)
                {
                    return 0f;
                }

                long received = StreamsToFile ? m_StreamedBytes : m_Content.Length;
                double value = (double)received / m_TotalBytes;
                return value >= 1.0 ? 1f : (float)value;
            }
        }

        public EDownloadTaskState State => m_State;

        public string Error => m_Error;

        public bool IsTerminal => m_State == EDownloadTaskState.Succeeded
            || m_State == EDownloadTaskState.Failed
            || m_State == EDownloadTaskState.Cancelled;

        /// <summary>有效优先级：任务自身基础优先级与全部请求者优先级的最大值。</summary>
        public int EffectivePriority
        {
            get
            {
                int priority = m_BasePriority;
                foreach (KeyValuePair<string, int> pair in m_RequesterPriorities)
                {
                    if (pair.Value > priority)
                    {
                        priority = pair.Value;
                    }
                }

                return priority;
            }
        }

        public int RequesterCount
        {
            get
            {
                int count = 0;
                foreach (KeyValuePair<string, int> pair in m_RequesterCounts)
                {
                    count += pair.Value;
                }

                return count;
            }
        }

        public void AddRequester(string requesterId, int priority)
        {
            if (string.IsNullOrEmpty(requesterId))
            {
                throw new ArgumentException("请求者标识不得为空", nameof(requesterId));
            }

            m_RequesterCounts.TryGetValue(requesterId, out int count);
            m_RequesterCounts[requesterId] = count + 1;
            m_RequesterPriorities.TryGetValue(requesterId, out int existing);
            m_RequesterPriorities[requesterId] = Math.Max(existing, priority);
        }

        /// <summary>释放一次请求；请求者归零时取消任务并清理未完成产物。</summary>
        public bool RemoveRequester(string requesterId)
        {
            if (string.IsNullOrEmpty(requesterId) || !m_RequesterCounts.TryGetValue(requesterId, out int count))
            {
                return false;
            }

            if (count <= 1)
            {
                m_RequesterCounts.Remove(requesterId);
                m_RequesterPriorities.Remove(requesterId);
            }
            else
            {
                m_RequesterCounts[requesterId] = count - 1;
            }

            if (RequesterCount == 0 && !IsTerminal)
            {
                Cancel();
                m_Error = "请求者已全部释放";
            }

            return true;
        }

        /// <summary>暂停：停止继续传输并保留已下载内容；等待中的任务暂停后不会被准入。</summary>
        public bool Pause()
        {
            if (m_State != EDownloadTaskState.Transferring && m_State != EDownloadTaskState.Waiting)
            {
                return false;
            }

            DetachRequest();
            m_State = EDownloadTaskState.Paused;
            m_Error = string.Empty;
            return true;
        }

        /// <summary>恢复：回到等待状态，由调度器按当前槽位重新准入，并从已下载位置继续。</summary>
        public bool Resume()
        {
            if (m_State != EDownloadTaskState.Paused)
            {
                return false;
            }

            m_State = EDownloadTaskState.Waiting;
            m_NextStartTime = m_TimeProvider();
            return true;
        }

        /// <summary>取消：终止传输并清理未完成产物；目标位置不残留该文件对应的半成品。</summary>
        public bool Cancel()
        {
            if (IsTerminal)
            {
                return false;
            }

            DetachRequest();
            m_State = EDownloadTaskState.Cancelled;
            m_Error = "已取消";
            m_Content = Array.Empty<byte>();
            DeleteFileIfExists(TempPath);
            return true;
        }

        /// <summary>调度器准入前的判断：等待状态且退避时间已到。</summary>
        public bool CanStart(double now)
        {
            return m_State == EDownloadTaskState.Waiting && now >= m_NextStartTime;
        }

        /// <summary>发起一次传输请求；重试时携带从已下载字节位置开始的字节区间请求头。</summary>
        public void StartTransfer()
        {
            if (m_State != EDownloadTaskState.Waiting)
            {
                return;
            }

            m_State = EDownloadTaskState.Transferring;
            m_Error = string.Empty;
            CleanupStaleArtifacts();
            m_LastProgressAt = m_TimeProvider();
            m_LastObservedLength = m_Content.Length;
            if (StreamsToFile)
            {
                StartStreamingTransfer();
                return;
            }

            long startOffset = m_Content.Length;
            if (m_Backend.TryStart(m_Request.GetUrl(m_RetryAttempts), startOffset, out string requestId, out string error))
            {
                m_RequestId = requestId;
                return;
            }

            m_RequestId = null;
            HandleTransferFailure(error);
        }

        /// <summary>推进一次传输；校验通过后写入目标位置，失败则按退避重试直到耗尽。</summary>
        public void Step()
        {
            if (m_State != EDownloadTaskState.Transferring || m_RequestId == null)
            {
                return;
            }

            if (!m_Backend.TryQuery(m_RequestId, out DownloadBackendProgress progress, out string queryError))
            {
                m_RequestId = null;
                HandleTransferFailure(queryError);
                return;
            }

            if (StreamsToFile)
            {
                if (progress.ReceivedBytes > 0)
                {
                    m_StreamedBytes = progress.ReceivedBytes;
                }

                if (progress.TotalLength >= 0)
                {
                    m_TotalBytes = progress.TotalLength;
                }

                if (DetectStall())
                {
                    return;
                }

                if (progress.Status == EDownloadBackendStatus.Failed)
                {
                    m_RequestId = null;
                    if (TryRewindIgnoredRange(progress))
                    {
                        return;
                    }

                    HandleTransferFailure(progress.Error);
                    return;
                }

                if (progress.Status == EDownloadBackendStatus.Completed)
                {
                    m_RequestId = null;
                    m_StreamedBytes = ExistingTempLength();
                    VerifyAndPersistStreamed();
                }

                return;
            }

            ApplyProgress(progress);
            if (IsTerminal) { return; } // 进度应用已判定失败（如服务端偏移越界）时不得继续走校验与落盘分支。

            if (DetectStall())
            {
                return;
            }
            switch (progress.Status)
            {
                case EDownloadBackendStatus.Pending:
                    return;

                case EDownloadBackendStatus.Failed:
                    m_RequestId = null;
                    HandleTransferFailure(progress.Error);
                    return;

                default:
                    m_RequestId = null;
                    VerifyAndPersist();
                    return;
            }
        }

        private void ApplyProgress(DownloadBackendProgress progress)
        {
            if (progress.TotalLength >= 0)
            {
                m_TotalBytes = progress.TotalLength;
            }

            long servedFrom = progress.ServedFromOffset;
            byte[] data = progress.Data;
            if (servedFrom <= 0)
            {
                // 服务端忽略区间请求或首次传输：整体替换，不把两次内容拼接。
                m_Content = data;
                TrackDownloaded();
                return;
            }

            if (m_Content.Length < servedFrom) { Fail("服务端起始偏移超出已收内容：偏移 " + servedFrom + "，已收 " + m_Content.Length); return; }
            var combined = new byte[servedFrom + data.Length];
            Array.Copy(m_Content, 0, combined, 0, m_Content.Length);
            Array.Copy(data, 0, combined, servedFrom, data.Length);
            m_Content = combined;
            TrackDownloaded();
        }

        /// <summary>更新下载字节高水位。</summary>
        private void TrackDownloaded()
        {
            if (m_Content.Length > m_DownloadedBytes)
            {
                m_DownloadedBytes = m_Content.Length;
            }
        }


        /// <summary>
        /// 落盘传输：把响应直接写进 `<目标>.downloading`，重试时从已落盘位置继续追加。
        /// 已收到的字节数只从磁盘读取，内存里不留副本。
        /// </summary>
        private void StartStreamingTransfer()
        {
            long startOffset = ExistingTempLength();
            if (m_Request.FileSize > 0 && startOffset >= m_Request.FileSize && startOffset != 0)
            {
                // 上次已经收满：直接进入校验，不再重复下载。
                m_StreamedBytes = startOffset;
                VerifyAndPersistStreamed();
                return;
            }

            if (startOffset > 0)
            {
                // 追加语义要求文件长度恰好等于偏移；超出说明上次写入不可信，从零开始。
                m_StreamedBytes = startOffset;
            }

            m_RequestedOffset = startOffset;
            if (((IStreamingDownloadBackend)m_Backend).TryStartToFile(
                    m_Request.GetUrl(m_RetryAttempts), startOffset, m_PhysicalTempPath, out string requestId, out string error))
            {
                m_RequestId = requestId;
                return;
            }

            m_RequestId = null;
            HandleTransferFailure(error);
        }

        private long ExistingTempLength()
        {
            if (m_PhysicalTempPath == null || !File.Exists(m_PhysicalTempPath))
            {
                return 0L;
            }

            return new FileInfo(m_PhysicalTempPath).Length;
        }

        /// <summary>
        /// 识别并处置「区间被忽略」：这次失败报告服务端从 0 开始服务，而本次请求要的是更靠后的偏移，
        /// 说明整份响应已经被追加到半成品之后，临时文件不可信。丢弃它并从零重下，只重来一次——
        /// 再被忽略就按普通失败走重试与失败判定，不无限重来。
        /// </summary>
        private bool TryRewindIgnoredRange(DownloadBackendProgress progress)
        {
            if (m_RangeRewound || m_RequestedOffset <= 0 || progress.ServedFromOffset >= m_RequestedOffset)
            {
                return false;
            }

            m_RangeRewound = true;
            m_StreamedBytes = 0L;
            DeleteFileIfExists(TempPath);
            m_Error = progress.Error;
            m_NextStartTime = m_TimeProvider();
            m_State = EDownloadTaskState.Waiting;
            return true;
        }

        private void VerifyAndPersistStreamed()
        {
            m_State = EDownloadTaskState.Verifying;
            long length = ExistingTempLength();
            if (m_Request.FileSize > 0 && length != m_Request.FileSize)
            {
                Fail("文件大小不符：期望 " + m_Request.FileSize + "，实际 " + length);
                return;
            }

            if (m_Request.FileCrc != 0u)
            {
                uint actualCrc = ComputeFileCrc(m_PhysicalTempPath);
                if (actualCrc != m_Request.FileCrc)
                {
                    Fail("CRC32 不符：期望 " + m_Request.FileCrc.ToString("x8") + "，实际 " + actualCrc.ToString("x8"));
                    return;
                }
            }
            else if (!string.IsNullOrEmpty(m_Request.FileHash))
            {
                string actualHash = ComputeFileHash(m_PhysicalTempPath);
                if (!string.Equals(actualHash, m_Request.FileHash, StringComparison.OrdinalIgnoreCase))
                {
                    Fail("内容哈希不符：期望 " + m_Request.FileHash + "，实际 " + actualHash);
                    return;
                }
            }

            m_State = EDownloadTaskState.Writing;
            var mover = (IFileMover)m_Writable;
            FileAccessResult move = mover.Move(TempPath, TargetPath);
            if (!move.Success)
            {
                Fail("移动到目标位置失败：" + move.Error);
                return;
            }

            m_State = EDownloadTaskState.Succeeded;
            m_Error = string.Empty;
        }

        /// <summary>流式校验：分段读盘算 CRC32，峰值内存与包体大小无关。</summary>
        private static uint ComputeFileCrc(string path)
        {
            uint crc = 0;
            var buffer = new byte[64 * 1024];
            using (FileStream stream = File.OpenRead(path))
            {
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    crc = CRC32.Update(crc, buffer, 0, read);
                }
            }

            return crc;
        }

        /// <summary>
        /// 无 CRC 的旧清单退回按内容哈希校验；哈希口径是整段字节的函数，这里只能读出文件，
        /// 属于历史产物的兼容路径（新构建的清单都带 CRC32，走上面的分段校验）。
        /// </summary>
        private string ComputeFileHash(string path)
        {
            return m_Settings.HashProvider(File.ReadAllBytes(path));
        }

        private void VerifyAndPersist()
        {
            m_State = EDownloadTaskState.Verifying;
            byte[] content = m_Content;
            if (m_Request.FileSize > 0 && content.Length != m_Request.FileSize)
            {
                Fail("文件大小不符：期望 " + m_Request.FileSize + "，实际 " + content.Length);
                return;
            }

            // 清单同时记录 CRC32 与内容哈希：有 CRC 时按 CRC 校验（与 YooAsset 下载端一致），
            // 旧清单没有 CRC 才退回按内容哈希校验。
            if (m_Request.FileCrc != 0u)
            {
                uint actualCrc = CRC32.Compute(content);
                if (actualCrc != m_Request.FileCrc)
                {
                    Fail("CRC32 不符：期望 " + m_Request.FileCrc.ToString("x8") + "，实际 " + actualCrc.ToString("x8"));
                    return;
                }
            }
            else
            {
                string actualHash = m_Settings.HashProvider(content);
                if (!string.IsNullOrEmpty(m_Request.FileHash)
                    && !string.Equals(actualHash, m_Request.FileHash, StringComparison.OrdinalIgnoreCase))
                {
                    Fail("内容哈希不符：期望 " + m_Request.FileHash + "，实际 " + actualHash);
                    return;
                }
            }

            m_State = EDownloadTaskState.Writing;
            // 直接覆盖写：同名文件由写入实现截断，避免先删后写时写失败会连已被校验通过的旧包体一起丢掉。
            FileAccessResult write = m_Writable.WriteAllBytes(TargetPath, content);
            if (!write.Success)
            {
                Fail("写入目标位置失败：" + write.Error);
                return;
            }

            DeleteFileIfExists(TempPath);
            m_State = EDownloadTaskState.Succeeded;
            m_Error = string.Empty;
        }


        /// <summary>
        /// 传输看门狗：连接半开时后端会一直报「进行中」而不报失败，任务将永远停在传输中。
        /// 判定口径是「连续一段时间没有收到任何新字节」，而不是总时长——大包本来就可能下很久。
        /// 判定后把结论交给既有重试逻辑，重试有上限、有退避，最终不会无限挂起。
        /// </summary>
        private bool DetectStall()
        {
            if (m_State != EDownloadTaskState.Transferring)
            {
                return false;
            }

            double now = m_TimeProvider();
            long observed = StreamsToFile ? m_StreamedBytes : m_Content.Length;
            if (observed > m_LastObservedLength)
            {
                m_LastObservedLength = (int)observed;
                m_LastProgressAt = now;
            }

            if (m_Settings.StallTimeoutSeconds > 0)
            {
                double idle = now - m_LastProgressAt;
                if (idle > m_Settings.StallTimeoutSeconds)
                {
                    m_RequestId = DetachAndCancel();
                    HandleTransferFailure("传输停滞：" + idle.ToString("0.0") + " 秒未收到新字节（上限 " + m_Settings.StallTimeoutSeconds.ToString("0.0") + " 秒）");
                    return true;
                }
            }

            return false;
        }

        /// <summary>取消在途请求并返回空请求标识；看门狗与重试路径共用。</summary>
        private string DetachAndCancel()
        {
            string requestId = m_RequestId;
            if (requestId != null)
            {
                m_Backend.TryCancel(requestId, out _);
            }

            return null;
        }

        private void HandleTransferFailure(string error)
        {
            if (m_RetryAttempts < m_Settings.MaxRetries)
            {
                double backoff = m_Settings.BackoffSeconds[Math.Min(m_RetryAttempts, m_Settings.BackoffSeconds.Length - 1)];
                m_RetryAttempts++;
                m_NextStartTime = m_TimeProvider() + backoff;
                m_State = EDownloadTaskState.Waiting;
                m_Error = error ?? string.Empty;
                return;
            }

            Fail("重试次数已耗尽：" + (error ?? string.Empty));
        }

        private void Fail(string error)
        {
            m_State = EDownloadTaskState.Failed;
            m_Error = error ?? string.Empty;
            DeleteFileIfExists(TempPath);
        }

        /// <summary>
        /// 残留临时文件不作为续传依据（续传状态只在内存中），首次发起传输时清理一次，
        /// 避免上一次运行留下的半成品影响后续下载。
        /// </summary>
        private void CleanupStaleArtifacts()
        {
            if (m_StaleArtifactsCleaned)
            {
                return;
            }

            m_StaleArtifactsCleaned = true;
            DeleteFileIfExists(TempPath);
        }

        private void DetachRequest()
        {
            if (m_RequestId == null)
            {
                return;
            }

            m_Backend.TryCancel(m_RequestId, out _);
            m_RequestId = null;
        }

        private void DeleteFileIfExists(string path)
        {
            if (m_Writable.Exists(path))
            {
                m_Writable.Delete(path);
            }
        }

        private static double DefaultTime()
        {
            return UnityEngine.Time.realtimeSinceStartupAsDouble;
        }
    }

    /// <summary>
    /// 文件级任务登记表：同一包只允许一个任务；重复请求增加请求者计数并重算有效优先级，
    /// 请求者归零时取消任务并清理产物。
    /// </summary>
    public sealed class DownloadTaskRegistry
    {
        private readonly Dictionary<string, DownloadTask> m_Tasks = new Dictionary<string, DownloadTask>(StringComparer.Ordinal);
        private readonly List<DownloadTask> m_Order = new List<DownloadTask>();
        private readonly DownloadSettings m_Settings;
        private readonly IDownloadBackend m_Backend;
        private readonly IFileAccess m_Writable;
        private readonly Func<double> m_TimeProvider;
        private readonly DownloadScheduler m_Scheduler;

        public DownloadStatistics Statistics { get; }

        public IReadOnlyList<DownloadTask> Tasks => m_Order;

        public DownloadTaskRegistry(
            DownloadSettings settings,
            IDownloadBackend backend,
            IFileAccess writable,
            Func<double> timeProvider = null,
            DownloadStatistics statistics = null,
            DownloadScheduler scheduler = null)
        {
            m_Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            m_Backend = backend ?? throw new ArgumentNullException(nameof(backend));
            m_Writable = writable ?? throw new ArgumentNullException(nameof(writable));
            m_TimeProvider = timeProvider;
            m_Scheduler = scheduler;
            Statistics = statistics ?? new DownloadStatistics();
        }

        /// <summary>取得包对应的唯一任务；已存在时只增加请求者与其优先级。</summary>
        public DownloadTask Acquire(DownloadRequest request, string requesterId, int priority)
        {
            if (m_Tasks.TryGetValue(request.BundleName, out DownloadTask existing) && !existing.IsTerminal)
            {
                existing.AddRequester(requesterId, priority);
                return existing;
            }

            var task = new DownloadTask(request, m_Settings, m_Backend, m_Writable, m_TimeProvider, priority);
            task.AddRequester(requesterId, priority);
            m_Tasks[request.BundleName] = task;
            m_Order.Add(task);
            Statistics.Add(task);
            m_Scheduler?.Submit(task);
            return task;
        }

        /// <summary>
        /// 归档已终结的任务：从登记表移除其条目，但不从统计里删除——失败清单还要能被人看到。
        /// 长会话里每次热更都会新增一批任务，不归档会让每帧遍历成本随时间线性增长。
        /// </summary>
        public int ArchiveTerminal()
        {
            int archived = 0;
            for (int i = m_Order.Count - 1; i >= 0; i--)
            {
                // 只按「是否终结」判定：终结任务的请求者计数已无意义，留着会让表永远清不掉。
                DownloadTask task = m_Order[i];
                if (!task.IsTerminal)
                {
                    continue;
                }

                m_Tasks.Remove(task.BundleName);
                m_Order.RemoveAt(i);
                archived++;
            }

            return archived;
        }

        public bool Release(string bundleName, string requesterId)
        {
            return !string.IsNullOrEmpty(bundleName)
                && m_Tasks.TryGetValue(bundleName, out DownloadTask task)
                && task.RemoveRequester(requesterId);
        }

    }
}
