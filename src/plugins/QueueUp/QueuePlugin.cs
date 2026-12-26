using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using LiveHelper.PluginApi;

namespace QueueUp
{
    public sealed class QueueConfig
    {
        public string JoinKeyword { get; set; } = "排队";
        public string LeaveKeyword { get; set; } = "取消排队";
        public bool GuardPriority { get; set; } = true;
        public bool AnnounceInChat { get; set; } = false;
        public int MaxSize { get; set; } = 30;
    }

    internal sealed class QueuePersistState
    {
        public QueueMember Current { get; set; }
        public List<QueueMember> Items { get; set; } = new();
    }

    public sealed class QueueMember
    {
        public long Uid { get; set; }
        public string UserName { get; set; } = "";
        public int GuardLevel { get; set; }
        public string Medal { get; set; } = "";
        public DateTime JoinedAt { get; set; } = DateTime.Now;
    }

    public sealed class QueuePlugin : IPlugin
    {
        public string Name => "水友排队";
        public string Version => "0.2.0";

        private IPluginContext _ctx;
        private QueueConfig _config;
        private readonly object _lock = new();
        private readonly List<QueueMember> _queue = new();
        private DateTime _lastChatAt = DateTime.MinValue;

        public bool IsOpen { get; private set; } = true;
        public QueueMember CurrentPlayer { get; private set; }
        public QueueConfig Config => _config;
        public event Action Changed;

        public void OnLoad(IPluginContext context)
        {
            _ctx = context;
            _config = _ctx.GetConfig<QueueConfig>();
            LoadState();
            _ctx.DanmakuReceived += OnDanmaku;
            _ctx.Log($"水友排队插件已加载（口令={_config.JoinKeyword}，舰长优先={_config.GuardPriority}，恢复队列={_queue.Count}人）");
        }

        public void OnUnload()
        {
            if (_ctx != null) _ctx.DanmakuReceived -= OnDanmaku;
        }

        public object CreateMainView() => new QueueView(this);
        public object CreateSettingsView() => null;

        public List<QueueMember> Snapshot()
        {
            lock (_lock) return _queue.ToList();
        }

        public void SetOpen(bool open)
        {
            IsOpen = open;
            Changed?.Invoke();
        }

        public QueueMember Next()
        {
            lock (_lock)
            {
                if (_queue.Count == 0)
                {
                    CurrentPlayer = null;
                }
                else
                {
                    CurrentPlayer = _queue[0];
                    _queue.RemoveAt(0);
                }
            }
            SaveState();
            Changed?.Invoke();
            if (CurrentPlayer != null)
                TryChatAnnounce($"有请下一位 {CurrentPlayer.UserName} 上车！", bypassCooldown: true);
            return CurrentPlayer;
        }

        public void Remove(QueueMember m)
        {
            if (m == null) return;
            lock (_lock) _queue.Remove(m);
            SaveState();
            Changed?.Invoke();
        }

        public void Clear()
        {
            lock (_lock)
            {
                _queue.Clear();
                CurrentPlayer = null;
            }
            SaveState();
            Changed?.Invoke();
        }

        private string StateFile => string.IsNullOrEmpty(_ctx?.DataDirectory)
            ? null
            : Path.Combine(_ctx.DataDirectory, "queue_state.json");

        private void LoadState()
        {
            try
            {
                var path = StateFile;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                var json = File.ReadAllText(path);
                var st = JsonSerializer.Deserialize<QueuePersistState>(json);
                if (st == null) return;
                lock (_lock)
                {
                    CurrentPlayer = st.Current;
                    _queue.Clear();
                    if (st.Items != null) _queue.AddRange(st.Items);
                }
            }
            catch { }
        }

        private void SaveState()
        {
            try
            {
                var path = StateFile;
                if (string.IsNullOrEmpty(path)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                QueuePersistState st;
                lock (_lock)
                {
                    st = new QueuePersistState
                    {
                        Current = CurrentPlayer,
                        Items = _queue.ToList()
                    };
                }
                File.WriteAllText(path, JsonSerializer.Serialize(st));
            }
            catch { }
        }

        private void TryChatAnnounce(string msg, bool bypassCooldown = false)
        {
            if (_config == null || !_config.AnnounceInChat || string.IsNullOrWhiteSpace(msg)) return;
            var w = _ctx?.Writer;
            if (w == null || !w.CanWrite || !_ctx.IsLive) return;
            var now = DateTime.UtcNow;
            if (!bypassCooldown && (now - _lastChatAt).TotalSeconds < 6) return;
            _lastChatAt = now;
            _ = Task.Run(async () =>
            {
                try { await w.SendDanmakuAsync(msg); }
                catch (Exception ex) { _ctx?.LogIgnore("排队公屏通知失败", ex); }
            });
        }

        public void SaveConfig()
        {
            try { _ctx?.SaveConfig(_config); } catch { }
            Changed?.Invoke();
        }

        private void OnDanmaku(object sender, DanmakuMessage m)
        {
            if (m == null || string.IsNullOrWhiteSpace(m.Text)) return;
            string text = m.Text.Trim();

            string leaveKw = (_config.LeaveKeyword ?? "取消排队").Trim();
            if (!string.IsNullOrEmpty(leaveKw) &&
                (text.Equals(leaveKw, StringComparison.OrdinalIgnoreCase) || text == "下车"))
            {
                bool removed;
                lock (_lock)
                {
                    removed = _queue.RemoveAll(x =>
                        (m.UserId > 0 && x.Uid == m.UserId) ||
                        string.Equals(x.UserName, m.UserName, StringComparison.OrdinalIgnoreCase)) > 0;
                }
                if (removed)
                {
                    SaveState();
                    Changed?.Invoke();
                }
                return;
            }

            if (!IsOpen) return;

            string joinKw = (_config.JoinKeyword ?? "排队").Trim();
            if (string.IsNullOrEmpty(joinKw)) return;
            if (!text.Equals(joinKw, StringComparison.OrdinalIgnoreCase) && text != "上车") return;

            bool added = false;
            int joinedPos = 0;
            string joinedUser = "";
            lock (_lock)
            {
                bool exists = _queue.Any(x =>
                    (m.UserId > 0 && x.Uid == m.UserId) ||
                    string.Equals(x.UserName, m.UserName, StringComparison.OrdinalIgnoreCase));
                if (!exists && _queue.Count < Math.Max(1, _config.MaxSize))
                {
                    var item = new QueueMember
                    {
                        Uid = m.UserId,
                        UserName = m.UserName ?? "未知观众",
                        GuardLevel = m.GuardLevel,
                        Medal = string.IsNullOrEmpty(m.FanMedalName) ? "" : $"{m.FanMedalName} Lv{m.FanMedalLevel}",
                        JoinedAt = DateTime.Now
                    };

                    if (_config.GuardPriority && item.GuardLevel > 0)
                    {
                        int idx = _queue.FindIndex(x => x.GuardLevel == 0);
                        if (idx >= 0) { _queue.Insert(idx, item); joinedPos = idx + 1; }
                        else { _queue.Add(item); joinedPos = _queue.Count; }
                    }
                    else
                    {
                        _queue.Add(item);
                        joinedPos = _queue.Count;
                    }
                    joinedUser = item.UserName;
                    added = true;
                }
            }
            if (added)
            {
                SaveState();
                Changed?.Invoke();
                TryChatAnnounce($"已为 {joinedUser} 排第 {joinedPos} 位");
            }
        }
    }
}
