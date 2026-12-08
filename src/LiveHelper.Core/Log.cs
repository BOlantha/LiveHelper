using System;
using System.IO;

namespace LiveHelper.Core
{
    /// <summary>
    /// 日志级别
    /// </summary>
    public enum LogLevel
    {
        Trace = 0,
        Debug = 1,
        Info = 2,
        Warn = 3,
        Error = 4
    }

    /// <summary>
    /// 日志：按天分文件，保留 N 天，多线程安全。
    /// 位置：%LOCALAPPDATA%\LiveHelper\logs\yyyy-MM-dd.log
    /// </summary>
    public static class Log
    {
        private static readonly object _lock = new object();
        private static string _dir;
        private static string _currentFile;
        private static DateTime _currentDate;
        private static LogLevel _minLevel = LogLevel.Info;

        public static LogLevel MinLevel
        {
            get => _minLevel;
            set => _minLevel = value;
        }

        public static string LogDirectory => _dir;

        public static void Init(string dataRoot, LogLevel level = LogLevel.Info, int keepDays = 7)
        {
            _minLevel = level;
            _dir = Path.Combine(dataRoot, "logs");
            Directory.CreateDirectory(_dir);
            _currentDate = DateTime.MinValue;
            CleanupOld(keepDays);
            Info("Log", $"日志已启动，级别={level}，目录={_dir}");
        }

        public static void Trace(string module, string msg) => Write(LogLevel.Trace, module, msg);
        public static void Debug(string module, string msg) => Write(LogLevel.Debug, module, msg);
        public static void Info(string module, string msg) => Write(LogLevel.Info, module, msg);
        public static void Warn(string module, string msg) => Write(LogLevel.Warn, module, msg);
        public static void Error(string module, string msg) => Write(LogLevel.Error, module, msg);

        public static void Error(string module, string msg, Exception ex)
            => Write(LogLevel.Error, module, msg + (ex == null ? "" : " | " + ex));

        /// <summary>
        /// 记录「被忽略的异常」。
        ///
        /// 很多地方用 catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); } 兜底：UI 细节出错不该让整个程序崩。
        /// 但完全不留痕迹的话，功能坏了根本查不出来。
        ///
        /// 这里统一走 Debug 级别：
        ///   · 正常用（Info 级别）→ 什么都不写，日志保持干净
        ///   · 排查问题（切 Debug）→ 全部浮现，一眼看到哪儿出了问题
        ///
        /// 用法：catch (Exception ex) { Log.Ignore("模块", "在做什么", ex); }
        /// </summary>
        public static void Ignore(string module, string doing, Exception ex = null)
        {
            if (MinLevel > LogLevel.Debug) return;   // 没开 Debug 就直接返回，零开销

            try
            {
                Write(LogLevel.Debug, module,
                    "[已忽略] " + doing + (ex == null ? "" : " | " + ex.Message));
            }
            catch { }
            // ↑ 这里必须是空 catch：
            //   日志自身失败时不能再调 Log，否则递归。
        }

        private static void Write(LogLevel level, string module, string msg)
        {
            if (level < _minLevel) return;
            if (_dir == null) return;

            string line = string.Format(
                "[{0:yyyy-MM-dd HH:mm:ss.fff}] [{1,-5}] [{2,-7}] {3}",
                DateTime.Now, LevelText(level), Pad(module, 7), msg);

            lock (_lock)
            {
                try
                {
                    RollIfNeeded();

                    // ⚠ 用持久 StreamWriter，不要每条 File.AppendAllText。
                    //
                    //   AppendAllText 每次都要打开 + 关闭文件，在全局锁下同步写盘。
                    //   B 站消息密的时候，磁盘 IO 会变成瓶颈 ——
                    //   消息处理线程排队等锁，用户看到的就是「消息来得很慢」。
                    //
                    //   改成保持一个打开的 writer，AutoFlush 仍然开着
                    //   （日志必须及时落盘，不能丢）。
                    if (_writer == null || _writerFile != _currentFile)
                    {
                        try { _writer?.Dispose(); } catch { }
                        _writer = new StreamWriter(_currentFile, append: true,
                            System.Text.Encoding.UTF8) { AutoFlush = true };
                        _writerFile = _currentFile;
                    }

                    _writer.WriteLine(line);
                }
                catch { /* 日志失败不能影响主流程 */ }
            }
        }

        /// <summary>持久化 writer（避免每条日志开关文件）</summary>
        private static StreamWriter _writer;
        private static string _writerFile;

        private static string LevelText(LogLevel l) => l switch
        {
            LogLevel.Trace => "TRACE",
            LogLevel.Debug => "DEBUG",
            LogLevel.Info => "INFO",
            LogLevel.Warn => "WARN",
            _ => "ERROR"
        };

        private static string Pad(string s, int n)
            => (s ?? "").Length >= n ? (s ?? "").Substring(0, n) : (s ?? "").PadRight(n);

        private static void RollIfNeeded()
        {
            var today = DateTime.Today;
            if (today == _currentDate && _currentFile != null) return;
            _currentDate = today;
            _currentFile = Path.Combine(_dir, today.ToString("yyyy-MM-dd") + ".log");
        }

        private static void CleanupOld(int keepDays)
        {
            try
            {
                var limit = DateTime.Today.AddDays(-keepDays);
                foreach (var f in Directory.GetFiles(_dir, "*.log"))
                {
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (DateTime.TryParseExact(name, "yyyy-MM-dd",
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var d))
                    {
                        if (d < limit) File.Delete(f);
                    }
                }
            }
            catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }
        }

        /// <summary>确保缓冲写盘（崩溃前调用）</summary>
        public static void Flush()
        {
            lock (_lock) { /* File.AppendAllText 每次即写盘，无需额外 flush */ }
        }
    }
}
