using System;
using UnityEngine;

namespace NextAsset.Utility
{
    /// <summary>日志级别：数值越大越严重。</summary>
    public enum ELogLevel
    {
        Debug = 0,
        Info = 1,
        Warning = 2,
        Error = 3,
    }

    /// <summary>分级日志：低于最低级别的调用不产生输出；输出带模块名与级别前缀，不引入第三方依赖。</summary>
    public sealed class NextLogger
    {
        private readonly string m_Module;
        private readonly ELogLevel m_MinLevel;
        private readonly Action<ELogLevel, string> m_Sink;

        /// <param name="sink">输出目标；未配置时输出到 Unity 控制台（按级别选择 Log/Warning/Error）。</param>
        public NextLogger(string module, ELogLevel minLevel, Action<ELogLevel, string> sink = null)
        {
            m_Module = module ?? string.Empty;
            m_MinLevel = minLevel;
            m_Sink = sink ?? WriteToUnityConsole;
        }

        public bool IsEnabled(ELogLevel level)
        {
            return level >= m_MinLevel;
        }

        public void Debug(string message)
        {
            Write(ELogLevel.Debug, message);
        }

        public void Info(string message)
        {
            Write(ELogLevel.Info, message);
        }

        public void Warning(string message)
        {
            Write(ELogLevel.Warning, message);
        }

        public void Error(string message)
        {
            Write(ELogLevel.Error, message);
        }

        private void Write(ELogLevel level, string message)
        {
            if (!IsEnabled(level))
            {
                return;
            }

            m_Sink(level, "[" + m_Module + "][" + level + "] " + message);
        }

        private static void WriteToUnityConsole(ELogLevel level, string line)
        {
            switch (level)
            {
                case ELogLevel.Error:
                    UnityEngine.Debug.LogError(line);
                    break;
                case ELogLevel.Warning:
                    UnityEngine.Debug.LogWarning(line);
                    break;
                default:
                    UnityEngine.Debug.Log(line);
                    break;
            }
        }
    }
}
