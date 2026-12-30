using System;
using System.Collections.Generic;
using System.Linq;
using LiveHelper.PluginApi;

namespace VotePoll
{
    public sealed class VoteOption
    {
        public int Number { get; set; }
        public string Label { get; set; } = "";
        public int Votes { get; set; }
    }

    public sealed class VotePollPlugin : IPlugin
    {
        public string Name => "弹幕投票与抽奖";
        public string Version => "0.2.0";

        private IPluginContext _ctx;
        private readonly object _lock = new();
        private readonly Random _rng = new();

        // 投票状态
        private readonly List<VoteOption> _options = new();
        private readonly HashSet<string> _voters = new(StringComparer.OrdinalIgnoreCase);
        public bool VoteActive { get; private set; }

        // 抽奖状态
        private readonly List<string> _pool = new();
        private readonly HashSet<string> _poolSet = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _winners = new();
        public bool RaffleActive { get; private set; }
        public bool RequireMedal { get; set; }
        public string RaffleKeyword { get; private set; } = "抽奖";
        public string LastWinner { get; private set; } = "";

        public List<string> WinnerHistory()
        {
            lock (_lock) return new List<string>(_winners);
        }

        public void ClearWinners()
        {
            lock (_lock)
            {
                _winners.Clear();
                LastWinner = "";
            }
            Changed?.Invoke();
        }

        public event Action Changed;

        public void OnLoad(IPluginContext context)
        {
            _ctx = context;
            _ctx.DanmakuReceived += OnDanmaku;
            _ctx.Log("弹幕投票与抽奖插件已加载");
        }

        public void OnUnload()
        {
            if (_ctx != null) _ctx.DanmakuReceived -= OnDanmaku;
        }

        public object CreateMainView() => new VotePollView(this);
        public object CreateSettingsView() => null;

        public void StartVote(IEnumerable<string> labels)
        {
            lock (_lock)
            {
                _options.Clear();
                _voters.Clear();
                int idx = 1;
                foreach (var raw in labels)
                {
                    var s = raw?.Trim();
                    if (string.IsNullOrEmpty(s)) continue;
                    _options.Add(new VoteOption { Number = idx++, Label = s, Votes = 0 });
                    if (idx > 6) break;
                }
                VoteActive = _options.Count >= 2;
            }
            Changed?.Invoke();
        }

        public void StopVote()
        {
            lock (_lock) VoteActive = false;
            Changed?.Invoke();
        }

        public List<VoteOption> VoteSnapshot()
        {
            lock (_lock) return _options.Select(o => new VoteOption { Number = o.Number, Label = o.Label, Votes = o.Votes }).ToList();
        }

        public void StartRaffle(string keyword)
        {
            lock (_lock)
            {
                RaffleKeyword = string.IsNullOrWhiteSpace(keyword) ? "抽奖" : keyword.Trim();
                _pool.Clear();
                _poolSet.Clear();
                LastWinner = "";
                RaffleActive = true;
            }
            Changed?.Invoke();
        }

        public void StopRaffle()
        {
            lock (_lock) RaffleActive = false;
            Changed?.Invoke();
        }

        public string DrawWinner()
        {
            string winner = "";
            lock (_lock)
            {
                if (_pool.Count > 0)
                {
                    int idx = _rng.Next(_pool.Count);
                    winner = _pool[idx];
                    // 抽中后移出当前待抽池，避免连抽多名中奖者时重复抽中同一人
                    _pool.RemoveAt(idx);
                    LastWinner = winner;
                    _winners.Insert(0, $"{DateTime.Now:HH:mm:ss} · {winner}");
                }
            }
            Changed?.Invoke();
            return winner;
        }

        public int RaffleCount
        {
            get { lock (_lock) return _pool.Count; }
        }

        private void OnDanmaku(object sender, DanmakuMessage m)
        {
            if (m == null || string.IsNullOrWhiteSpace(m.Text)) return;
            string text = m.Text.Trim();
            string userKey = m.UserId > 0 ? m.UserId.ToString() : (m.UserName ?? "");
            bool dirty = false;

            lock (_lock)
            {
                if (VoteActive && int.TryParse(text, out int num) && num >= 1 && num <= _options.Count)
                {
                    if (_voters.Add(userKey))
                    {
                        _options[num - 1].Votes++;
                        dirty = true;
                    }
                }

                if (RaffleActive && !string.IsNullOrEmpty(RaffleKeyword) &&
                    text.Equals(RaffleKeyword, StringComparison.OrdinalIgnoreCase))
                {
                    if (RequireMedal && m.FanMedalLevel <= 0)
                    {
                        // 仅限粉丝牌参与
                    }
                    else if (_poolSet.Add(userKey))
                    {
                        _pool.Add(m.UserName ?? userKey);
                        dirty = true;
                    }
                }
            }

            if (dirty) Changed?.Invoke();
        }
    }
}
