using System.Collections.Generic;

namespace NextAsset.Download
{
    /// <summary>
    /// 下载统计：持有任务集合，按任务当前状态实时汇总总量、已完成量、失败量与失败清单。
    /// 属性从任务状态即时读取，任务状态变化后无需显式刷新。
    /// </summary>
    public sealed class DownloadStatistics
    {
        private readonly List<DownloadTask> m_Tasks = new List<DownloadTask>();
        private readonly List<string> m_FailedBundles = new List<string>();

        public int TotalCount => m_Tasks.Count;

        public int CompletedCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < m_Tasks.Count; i++)
                {
                    if (m_Tasks[i].State == EDownloadTaskState.Succeeded)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public int FailedCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < m_Tasks.Count; i++)
                {
                    if (m_Tasks[i].State == EDownloadTaskState.Failed)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public long TotalBytes
        {
            get
            {
                long total = 0;
                for (int i = 0; i < m_Tasks.Count; i++)
                {
                    long size = m_Tasks[i].TotalBytes;
                    if (size > 0)
                    {
                        total += size;
                    }
                }

                return total;
            }
        }

        public long CompletedBytes
        {
            get
            {
                long total = 0;
                for (int i = 0; i < m_Tasks.Count; i++)
                {
                    total += m_Tasks[i].DownloadedBytes;
                }

                return total;
            }
        }

        public float Progress
        {
            get
            {
                long total = TotalBytes;
                if (total <= 0)
                {
                    return 0f;
                }

                double value = (double)CompletedBytes / total;
                return value >= 1.0 ? 1f : (float)value;
            }
        }

        public IReadOnlyList<string> FailedBundles
        {
            get
            {
                m_FailedBundles.Clear();
                for (int i = 0; i < m_Tasks.Count; i++)
                {
                    if (m_Tasks[i].State == EDownloadTaskState.Failed)
                    {
                        m_FailedBundles.Add(m_Tasks[i].BundleName);
                    }
                }

                return m_FailedBundles;
            }
        }

        public void Add(DownloadTask task)
        {
            if (task != null && !m_Tasks.Contains(task))
            {
                m_Tasks.Add(task);
            }
        }

        public bool Contains(DownloadTask task)
        {
            return task != null && m_Tasks.Contains(task);
        }

        public IReadOnlyList<DownloadTask> Tasks => m_Tasks;
    }
}
