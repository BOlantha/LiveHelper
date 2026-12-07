using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiveHelper.PluginApi;

namespace LiveHelper.Core
{
    /// <summary>
    /// 发弹幕服务。
    ///
    /// 安全设计：
    ///  - 强制最小间隔 5 秒（B 站服务端限制，rnd 参数决定）
    ///  - 每分钟最多 20 条
    ///  - 只允许手动触发，不提供自动循环
    /// </summary>
    public sealed class LiveWriter : ILiveWriter
    {
        private const int MinIntervalSeconds = 5;
        private const int MaxPerMinute = 20;

        private readonly BiliApi _api;
        private long _roomId;
        private DateTime _lastSend = DateTime.MinValue;
        private readonly Queue<DateTime> _recent = new Queue<DateTime>();
        private readonly object _lock = new object();

        public LiveWriter(BiliApi api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
        }

        public void SetRoom(long roomId) => _roomId = roomId;

        public bool CanWrite => _api.IsLoggedIn && !string.IsNullOrEmpty(_api.CSRF) && _roomId > 0;

        public int CooldownSeconds
        {
            get
            {
                lock (_lock)
                {
                    // 还没发送过 → 没有冷却
                    // （不判断的话 DateTime.Now - DateTime.MinValue 会溢出成负数）
                    if (_lastSend == DateTime.MinValue) return 0;

                    double sinceLast = (DateTime.Now - _lastSend).TotalSeconds;
                    double wait = MinIntervalSeconds - sinceLast;
                    return wait > 0 ? (int)Math.Ceiling(wait) : 0;
                }
            }
        }

        public async Task SendDanmakuAsync(string text)
        {
            if (!CanWrite)
                throw new InvalidOperationException(
                    _roomId <= 0 ? "尚未连接直播间" : "未登录或缺少 csrf");

            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("弹幕内容为空");

            if (text.Length > 40)
                throw new ArgumentException($"弹幕最长 40 字，当前 {text.Length} 字");

            lock (_lock)
            {
                // 间隔检查
                // 注意：_lastSend 初始是 DateTime.MinValue，
                // 直接算差值会溢出成负数（出现「还需等待 -2147483643 秒」这种鬼话），
                // 所以必须先判断「有没有发过」。
                if (_lastSend != DateTime.MinValue)
                {
                    double sinceLast = (DateTime.Now - _lastSend).TotalSeconds;
                    if (sinceLast < MinIntervalSeconds)
                    {
                        int remain = (int)Math.Ceiling(MinIntervalSeconds - sinceLast);
                        throw new InvalidOperationException($"发送太快，还需等待 {remain} 秒");
                    }
                }

                // 每分钟上限
                var cutoff = DateTime.Now.AddMinutes(-1);
                while (_recent.Count > 0 && _recent.Peek() < cutoff) _recent.Dequeue();
                if (_recent.Count >= MaxPerMinute)
                    throw new InvalidOperationException("已达每分钟 20 条上限，请稍后再试");

                _lastSend = DateTime.Now;
                _recent.Enqueue(DateTime.Now);
            }

            // rnd 必须是「秒级时间戳」，带上它冷却才是 5 秒（不带是 90 秒）
            string rnd = DateTimeOffset.Now.ToUnixTimeSeconds().ToString();

            var json = await _api.PostFormAsync(
                "https://api.live.bilibili.com/msg/send",
                ("msg", text),
                ("roomid", _roomId.ToString()),
                ("csrf", _api.CSRF),
                ("csrf_token", _api.CSRF),
                ("color", "16777215"),
                ("fontsize", "25"),
                ("mode", "1"),
                ("bubble", "0"),
                ("rnd", rnd));

            int code = ParseCode(json);
            if (code != 0)
            {
                string msg = code switch
                {
                    -101 => "账号未登录",
                    -111 => "csrf 校验失败",
                    -400 => "请求参数错误",
                    -403 => "被禁言或权限不足",
                    -500 => "服务器错误",
                    10030 => "重复弹幕或发送过快",
                    _ => $"发送失败 code={code}"
                };
                Log.Warn("Writer", msg);
                throw new InvalidOperationException(msg);
            }

            Log.Info("Writer", $"弹幕已发送: {text}");
        }

        private static int ParseCode(string json)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                return doc.RootElement.TryGetProperty("code", out var c) ? c.GetInt32() : -1;
            }
            catch { return -1; }
        }
    }
}
