using System;
using System.Text.Json;
using LiveHelper.PluginApi;

namespace LiveHelper.Core
{
    /// <summary>
    /// 把 B 站的 JSON 消息解析成强类型对象。
    /// 未知 cmd 直接返回 null，不抛异常 —— 这是协议演进的保险。
    /// </summary>
    public static class MessageParser
    {
        public sealed class Parsed
        {
            public DanmakuMessage Danmaku;
            public GiftMessage Gift;
            public GuardMessage Guard;
            public SuperChatMessage SuperChat;
            public EnterMessage Enter;

            /// <summary>在线榜（ONLINE_RANK_V2/V3）。</summary>
            public System.Collections.Generic.List<OnlineViewerInfo> OnlineRank;

            /// <summary>
            /// 房间人数变化（WATCHED_CHANGE / ONLINE_RANK_COUNT）。
            /// B 站 不推「某某退房」，这是唯一能反映有人离开的信号。
            /// </summary>
            public bool WatchedChanged;

            /// <summary>直播状态变化：true=开播 false=下播 null=无变化</summary>
            public bool? LiveStatusChanged;
        }

        public static Parsed Parse(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (!root.TryGetProperty("cmd", out var cmdEl)) return null;
                string cmd = cmdEl.GetString() ?? "";

                // 有些 cmd 带后缀，如 "DANMU_MSG:4:0:2:2:2:0"
                int colon = cmd.IndexOf(':');
                if (colon > 0) cmd = cmd.Substring(0, colon);

                return cmd switch
                {
                    "DANMU_MSG" => new Parsed { Danmaku = ParseDanmaku(root) },
                    "SEND_GIFT" => new Parsed { Gift = ParseGift(root) },
                    "GUARD_BUY" => new Parsed { Guard = ParseGuard(root) },
                    "USER_TOAST_MSG" => new Parsed { Guard = ParseGuardToast(root) },
                    "SUPER_CHAT_MESSAGE" => new Parsed { SuperChat = ParseSuperChat(root) },
                    "ENTRY_EFFECT" => new Parsed { Enter = ParseEntryEffect(root) },
                    "INTERACT_WORD_V2" => new Parsed { Enter = ParseInteractV2(root) },
                    "INTERACT_WORD" => new Parsed { Enter = ParseInteractLegacy(root) },
                    "ONLINE_RANK_V2" => new Parsed { OnlineRank = ParseOnlineRank(root, "ONLINE_RANK_V2") },
                    "ONLINE_RANK_V3" => new Parsed { OnlineRank = ParseOnlineRank(root, "ONLINE_RANK_V3") },
                    "WATCHED_CHANGE" => new Parsed { WatchedChanged = true },
                    "ONLINE_RANK_COUNT" => new Parsed { WatchedChanged = true },
                    "LIVE" => new Parsed { LiveStatusChanged = true },
                    "PREPARING" => new Parsed { LiveStatusChanged = false },
                    _ => null
                };
            }
            catch (Exception ex)
            {
                Log.Error("Parser", "解析消息失败", ex);
                return null;
            }
        }

        // ── DANMU_MSG ────────────────────────────
        // info[1] = 文本
        // info[2][0] = uid, info[2][1] = uname
        // info[3] = [guard_level, medal_level, medal_name, ...]
        private static DanmakuMessage ParseDanmaku(JsonElement root)
        {
            if (!root.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Array)
                return null;

            var msg = new DanmakuMessage { Time = DateTime.Now };

            if (info.GetArrayLength() > 1 && info[1].ValueKind == JsonValueKind.String)
                msg.Text = info[1].GetString() ?? "";

            if (info.GetArrayLength() > 2 && info[2].ValueKind == JsonValueKind.Array)
            {
                var u = info[2];
                if (u.GetArrayLength() > 0 && u[0].ValueKind == JsonValueKind.Number)
                    msg.UserId = u[0].GetInt64();
                if (u.GetArrayLength() > 1 && u[1].ValueKind == JsonValueKind.String)
                    msg.UserName = u[1].GetString() ?? "";
            }

            // 诊断：打印 info[3] 的真实结构，确认 guard_level 在第几位
            if (info.GetArrayLength() > 3 && info[3].ValueKind == JsonValueKind.Array)
            {
                var dbg = info[3];
                var sb = new System.Text.StringBuilder();
                sb.Append($"[info3] len={dbg.GetArrayLength()} ");
                for (int i = 0; i < dbg.GetArrayLength(); i++)
                {
                    var el = dbg[i];
                    string raw = el.GetRawText();
                    if (raw == "null" || raw == "\"\"") continue;
                    sb.Append($"[{i}]={raw} ");
                }
                Log.Info("Parser", sb.ToString());
            }

            // info[3] = 粉丝牌 + 舰队信息
            //
            // ⚠ 索引不是从 0 开始的 guard_level！
            //   实测结构：
            //     [0]  = 0（历史遗留，恒为 0）
            //     [1]  = 粉丝牌等级
            //     [2]  = 粉丝牌名称
            //     [3]  = 粉丝牌所属主播的房间号
            //     [4]  ~ [9] = 其他粉丝牌字段
            //     [10] = 舰队等级（0=无，1=总督，2=提督，3=舰长）← 真正的 guard_level
            //
            //   以前误把 [0] 当 guard_level，读到的是恒为 0 的值 ——
            //   所以「没舰长的人显示舰长」这种情况不该出现，
            //   更可能是 [0] 偶尔不是 0 导致误判。
            if (info.GetArrayLength() > 3 && info[3].ValueKind == JsonValueKind.Array)
            {
                var m = info[3];

                if (m.GetArrayLength() > 1 && m[1].ValueKind == JsonValueKind.Number)
                    msg.FanMedalLevel = m[1].GetInt32();
                if (m.GetArrayLength() > 2 && m[2].ValueKind == JsonValueKind.String)
                    msg.FanMedalName = m[2].GetString() ?? "";

                // 舰队等级：优先取 [10]，取不到就认为不是舰长
                if (m.GetArrayLength() > 10 && m[10].ValueKind == JsonValueKind.Number)
                {
                    int g = m[10].GetInt32();
                    msg.GuardLevel = (g >= 1 && g <= 3) ? g : 0;
                }
                else
                {
                    msg.GuardLevel = 0;
                }
            }

            // info[9] = { "id_str": "弹幕唯一ID", ... } —— 删弹幕要用
            if (info.GetArrayLength() > 9 && info[9].ValueKind == JsonValueKind.Object)
            {
                var ext = info[9];
                if (ext.TryGetProperty("id_str", out var idStr) &&
                    idStr.ValueKind == JsonValueKind.String)
                    msg.DanmakuId = idStr.GetString() ?? "";
            }

            // info[0][13] = { "emoticon_unique": "...", "url": "...", ... } —— 表情
            ParseEmoticons(info, msg);

            return msg;
        }

        /// <summary>
        /// 解析弹幕里的表情。
        ///
        /// B 站把表情信息放在 info[0][13]：
        ///   { "url": "https://.../tv_doge.png",
        ///     "emoticon_unique": "tv_doge",
        ///     "width": 162, "height": 162, ... }
        ///
        /// 而 info[1] 的文本里对应位置是占位符：「[tv_doge]」。
        /// 我们记录「占位符 → 图片」的映射，渲染时把占位符换成图片。
        ///
        /// ⚠ width/height 是原始表情图的尺寸（可能是 162x162），
        ///   直接按这个显示会撑爆行高，所以缩放成 20~30px。
        /// </summary>
        /// <summary>
        /// 解析弹幕里的表情。
        ///
        /// B 站真实结构（实测 + 社区文档确认）：
        ///   info[0][15].extra.emots = {
        ///       "[热]": { "descript":"[热]", "emoji":"[热]",
        ///                 "emoticon_unique":"emoji_278",
        ///                 "url":"https://...", "width":20, "height":20 },
        ///       ...
        ///   }
        ///
        /// ⚠ 键名（"[热]"）就是弹幕文本里出现的占位符，
        ///   不是 emoticon_unique —— 之前用 emoticon_unique 拼占位符，
        ///   和文本对不上，所以表情永远显示成 "[xxx]" 文字。
        ///
        /// 另外 info[0][13] 是 dm_type/emoticon_options，
        /// 仅在「大表情」（dm_type=1，msg 是 fileId）时才有意义，
        /// 这里不处理那种情况。
        /// </summary>
        /// <summary>
        /// 解析弹幕里的表情。
        ///
        /// 实测结构和文档不一样，以实测为准：
        ///   info[0][13] = {
        ///       "bulge_display": 1,
        ///       "emoticon_unique": "upower_[鸣潮·共鸣与群星_逼近]",
        ///       "height": 20,
        ///       "url": "https://...",
        ///       "is_dynamic": 0,
        ///       ...
        ///   }
        ///
        /// 而弹幕文本 info[1] = "[鸣潮·共鸣与群星_逼近]"
        /// —— 正好是 emoticon_unique 去掉 "upower_" 前缀。
        ///
        /// 所以占位符可以直接用文本里的方括号内容推断，
        /// 但更稳妥的做法是：从 emoticon_unique 去掉已知前缀后，
        /// 用「文本里是否包含它」来验证。
        /// </summary>
        private static void ParseEmoticons(JsonElement info, DanmakuMessage msg)
        {
            try
            {
                if (info.GetArrayLength() < 2) return;
                if (info[0].ValueKind != JsonValueKind.Array) return;

                var head = info[0];

                string text = info[1].ValueKind == JsonValueKind.String
                    ? (info[1].GetString() ?? "") : "";

                if (!string.IsNullOrEmpty(text) && text.Contains('['))
                {
                    var hs = new System.Text.StringBuilder();
                    hs.Append($"[表情诊断] text='{text}' info[0].len={info[0].GetArrayLength()} 有emots=");
                    bool hasEmots = false;
                    if (info[0].GetArrayLength() > 15 &&
                        info[0][15].ValueKind == JsonValueKind.Object &&
                        info[0][15].TryGetProperty("extra", out var ep) &&
                        ep.ValueKind == JsonValueKind.String)
                    {
                        var ej = ep.GetString() ?? "";
                        hasEmots = ej.Contains("\"emots\"");
                    }
                    hs.Append(hasEmots ? "是" : "否");

                    if (info[0].GetArrayLength() > 13 && info[0][13].ValueKind == JsonValueKind.Object)
                    {
                        var r13 = info[0][13].GetRawText();
                        hs.Append($" #13={(r13.Length > 200 ? r13.Substring(0, 200) : r13)}");
                    }
                    else
                    {
                        hs.Append(" #13=不是对象");
                    }
                    Log.Info("Parser", hs.ToString());
                }

                // ① 主路径：info[0][15].extra.emots
                //    extra 是「字符串形式的 JSON」，emots 的键就是文本里的占位符
                if (head.GetArrayLength() > 15 &&
                    head[15].ValueKind == JsonValueKind.Object &&
                    head[15].TryGetProperty("extra", out var exProp) &&
                    exProp.ValueKind == JsonValueKind.String)
                {
                    string extraJson = exProp.GetString();
                    if (!string.IsNullOrWhiteSpace(extraJson))
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(extraJson);
                            if (doc.RootElement.TryGetProperty("emots", out var emots) &&
                                emots.ValueKind == JsonValueKind.Object)
                            {
                                foreach (var emo in emots.EnumerateObject())
                                    AddEmoticon(msg, emo.Name, emo.Value);
                            }
                        }
                        catch (Exception ex) { Log.Ignore("Parser", "解析 extra.emots", ex); }
                    }
                }

                // ② 兜底：info[0][13] 是单个表情对象（大表情 / 房间表情）
                //    emoticon_unique 形如 "upower_[表情名]"，文本里是 "[表情名]"
                if (head.GetArrayLength() > 13 &&
                    head[13].ValueKind == JsonValueKind.Object)
                {
                    var slot = head[13];
                    string placeholder = null;

                    if (slot.TryGetProperty("emoticon_unique", out var uq) &&
                        uq.ValueKind == JsonValueKind.String)
                    {
                        string uniq = uq.GetString() ?? "";
                        int lb = uniq.IndexOf('[');
                        if (lb >= 0) placeholder = uniq.Substring(lb);
                    }

                    if (string.IsNullOrEmpty(placeholder) &&
                        text.StartsWith("[") && text.EndsWith("]"))
                        placeholder = text;

                    if (!string.IsNullOrEmpty(placeholder))
                    {
                        // 已经通过 emots 加过了就不重复
                        if (!msg.Emoticons.Exists(e => e.Placeholder == placeholder))
                            AddEmoticon(msg, placeholder, slot);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Ignore("Parser", "解析弹幕表情", ex);
            }
        }

        /// <summary>从表情对象里取 url/size，加进消息</summary>
        private static void AddEmoticon(DanmakuMessage msg, string placeholder, JsonElement obj)
        {
            if (string.IsNullOrWhiteSpace(placeholder)) return;
            if (obj.ValueKind != JsonValueKind.Object) return;

            if (!obj.TryGetProperty("url", out var up) || up.ValueKind != JsonValueKind.String)
                return;

            string url = up.GetString();
            if (string.IsNullOrWhiteSpace(url)) return;

            // B 站给的是 http://，但页面是 https 的，混合内容会被拦
            if (url.StartsWith("//")) url = "https:" + url;
            else if (url.StartsWith("http://")) url = "https://" + url.Substring(7);

            int w = 20, h = 20;
            if (obj.TryGetProperty("width", out var wv) &&
                wv.ValueKind == JsonValueKind.Number && wv.TryGetInt32(out int ow) && ow > 0)
                w = ow;
            if (obj.TryGetProperty("height", out var hv) &&
                hv.ValueKind == JsonValueKind.Number && hv.TryGetInt32(out int oh) && oh > 0)
                h = oh;

            msg.Emoticons.Add(new DanmakuEmoticon
            {
                Placeholder = placeholder,
                Url = url,
                // ⚠ 固定尺寸，不用 B 站给的 width/height。
                //   那个字段各直播间差异很大（有的给 20，有的给 160/1000），
                //   按它算会把表情渲染成撑满屏幕的巨图。
                //   这里统一按行高走：26px，跟 13px 字号协调。
                Width = 26,
                Height = 26
            });

            Log.Info("Parser", $"[表情尺寸] 原始={w}x{h} → 固定 26x26");

            Log.Info("Parser", $"[表情] 识别到 {placeholder} → {url}");
        }

        // ── SEND_GIFT ────────────────────────────
        private static GiftMessage ParseGift(JsonElement root)
        {
            if (!root.TryGetProperty("data", out var d)) return null;
            return new GiftMessage
            {
                UserId = GetLong(d, "uid"),
                UserName = GetString(d, "uname"),
                GiftName = GetString(d, "giftName"),
                Count = (int)GetLong(d, "num"),
                Price = (int)GetLong(d, "price"),
                IsPaid = d.TryGetProperty("paid", out var p) && p.ValueKind == JsonValueKind.True,
                Time = DateTime.Now
            };
        }

        // ── GUARD_BUY ────────────────────────────
        private static GuardMessage ParseGuard(JsonElement root)
        {
            if (!root.TryGetProperty("data", out var d)) return null;
            return new GuardMessage
            {
                UserId = GetLong(d, "uid"),
                UserName = GetString(d, "username"),
                GuardName = GetString(d, "gift_name"),
                GuardLevel = (int)GetLong(d, "guard_level"),
                Count = (int)GetLong(d, "num"),
                Time = DateTime.Now
            };
        }

        private static GuardMessage ParseGuardToast(JsonElement root)
        {
            if (!root.TryGetProperty("data", out var d)) return null;
            return new GuardMessage
            {
                UserId = GetLong(d, "uid"),
                UserName = GetString(d, "username"),
                GuardName = GetString(d, "role_name"),
                GuardLevel = (int)GetLong(d, "guard_level"),
                Count = (int)GetLong(d, "num"),
                Time = DateTime.Now
            };
        }

        // ── SUPER_CHAT_MESSAGE ───────────────────
        private static SuperChatMessage ParseSuperChat(JsonElement root)
        {
            if (!root.TryGetProperty("data", out var d)) return null;
            var msg = new SuperChatMessage
            {
                Text = GetString(d, "message"),
                Price = (int)GetLong(d, "price"),
                Time = DateTime.Now
            };
            if (d.TryGetProperty("user_info", out var ui))
            {
                msg.UserId = GetLong(ui, "uid");
                msg.UserName = GetString(ui, "uname");
            }
            return msg;
        }

        // ── ENTRY_EFFECT（进房特效，数据最全）────
        private static EnterMessage ParseEntryEffect(JsonElement root)
        {
            if (!root.TryGetProperty("data", out var d)) return null;
            var msg = new EnterMessage { Time = DateTime.Now, FromEntryEffect = true };

            msg.UserId = GetLong(d, "uid");
            msg.Face = GetString(d, "face");

            if (d.TryGetProperty("uinfo", out var ui))
            {
                if (ui.TryGetProperty("base", out var b))
                    msg.UserName = GetString(b, "name");

                if (ui.TryGetProperty("medal", out var md))
                {
                    msg.FanMedalName = GetString(md, "name");
                    if (md.TryGetProperty("level", out var lv) && lv.ValueKind == JsonValueKind.Number)
                        msg.FanMedalLevel = lv.GetInt32();
                }
                if (ui.TryGetProperty("guard", out var gd) && gd.ValueKind == JsonValueKind.Object)
                    msg.GuardLevel = (int)GetLong(gd, "level");
            }

            // 兜底：从 copy_writing 里抠名字，格式 "<%名字%> 来了"
            if (string.IsNullOrEmpty(msg.UserName))
                msg.UserName = ExtractFromCopyWriting(GetString(d, "copy_writing"), "<%", "%>");

            return msg;
        }

        // ── INTERACT_WORD_V2（pb 自动解析）───────
        private static EnterMessage ParseInteractV2(JsonElement root)
        {
            if (!root.TryGetProperty("data", out var d)) return null;
            if (!d.TryGetProperty("pb", out var pbEl)) return null;

            string b64 = pbEl.GetString();
            if (string.IsNullOrEmpty(b64)) return null;

            byte[] raw;
            try { raw = Convert.FromBase64String(b64); }
            catch { return null; }

            var tree = ProtoReader.Parse(raw);
            if (tree == null || tree.Count == 0) return null;

            var msg = new EnterMessage { Time = DateTime.Now, FromEntryEffect = false };

            // field 1 = uid, field 2 = uname, field 5 = msg_type
            var uidF = ProtoReader.GetVarint(tree, 1);
            if (uidF.HasValue) msg.UserId = (long)uidF.Value;

            msg.UserName = FindUserName(tree) ?? "";

            var typeF = ProtoReader.GetVarint(tree, 5);
            int msgType = typeF.HasValue ? (int)typeF.Value : -1;

            // 进房包很稀少（几分钟才一个），全部记下来便于排查
            // 万一重复进房不播报，能立刻看出是「B站没推」还是「被过滤」
            Log.Debug("Parser", $"INTERACT_WORD_V2 uid={msg.UserId} msgType={msgType} name={msg.UserName}");

            // msg_type != 1 表示不是进房（关注/分享等），暂不处理
            if (typeF.HasValue && typeF.Value != 1)
            {
                Log.Debug("Parser", $"  跳过：msgType={msgType} 不是进房(1)");
                return null;
            }

            return msg;
        }

        // ── ONLINE_RANK_V2 / V3（在线榜，实时观众名单）───────
        //
        // 这就是网页右侧「房间观众 → 在线榜」的数据来源。
        // 它比 HTTP 的 getOnlineGoldRank 全得多：那个只返回投喂过的人，
        // 这个会把当前在房间里的观众都带上（贡献值可能是 0）。
        //
        // 每收到一次就等于一份完整快照，直接整表替换即可。
        /// <summary>已经打过结构日志的 cmd，避免刷屏</summary>
        private static readonly System.Collections.Generic.HashSet<string> _rankShapeLogged = new();
        private static string Trunc(JsonElement e, int max)
        {
            try
            {
                string s = e.GetRawText();
                return s.Length <= max ? s : s.Substring(0, max) + "…";
            }
            catch { return ""; }
        }

        private static System.Collections.Generic.List<OnlineViewerInfo> ParseOnlineRank(
            JsonElement root, string cmd)
        {
            // ONLINE_RANK_V3 的数据在 data.pb 里（base64 + protobuf），不是 JSON 数组。
            // 结构（实测）：
            //   f1  = "online_rank"
            //   f3  = 重复的观众条目
            //          f1 = uid (varint)
            //          f2 = 头像
            //          f3 = 贡献值（字符串）
            //          f4 = 昵称
            //          f5 = 排名
            if (root.TryGetProperty("data", out var d) &&
                d.TryGetProperty("pb", out var pbEl) &&
                pbEl.ValueKind == JsonValueKind.String)
            {
                return ParseOnlineRankPb(pbEl.GetString(), cmd);
            }

            // 老版本可能还是 JSON 数组，兜一下
            var arr = FindViewerArray(root, 0);
            if (!arr.HasValue)
            {
                if (_rankShapeLogged.Add(cmd))
                    Log.Info("Parser", $"{cmd} 没找到观众数组，原始: {Trunc(root, 800)}");
                return null;
            }

            var list = new System.Collections.Generic.List<OnlineViewerInfo>();

            foreach (var it in arr.Value.EnumerateArray())
            {
                if (it.ValueKind != JsonValueKind.Object) continue;

                var u = new OnlineViewerInfo
                {
                    Uid = GetLong(it, "uid"),
                    Name = GetString(it, "uname")
                };

                if (string.IsNullOrEmpty(u.Name)) u.Name = GetString(it, "name");
                if (u.Uid <= 0 || string.IsNullOrEmpty(u.Name)) continue;

                u.Face = GetString(it, "face");
                u.Score = GetLong(it, "score");
                u.Rank = (int)GetLong(it, "rank");

                if (string.IsNullOrEmpty(u.MedalName))
                {
                    u.MedalName = GetString(it, "medal_name");
                    u.MedalLevel = (int)GetLong(it, "medal_level");
                }

                list.Add(u);
            }

            Log.Debug("Parser", $"{cmd} 在线榜 {list.Count} 人（JSON）");
            return list;
        }

        /// <summary>解析 data.pb 里的在线榜（V3 实际格式）</summary>
        private static System.Collections.Generic.List<OnlineViewerInfo> ParseOnlineRankPb(
            string base64, string cmd)
        {
            byte[] raw;
            try { raw = Convert.FromBase64String(base64); }
            catch { return null; }

            var tree = ProtoReader.Parse(raw);
            if (tree == null || tree.Count == 0) return null;

            // 顶层 f3 = 重复的观众条目
            var items = ProtoReader.GetAll(tree, 3);
            if (items.Count == 0)
            {
                if (_rankShapeLogged.Add(cmd))
                {
                    var shape = new System.Text.StringBuilder();
                    foreach (var f in tree) shape.Append($"f{f.Number}/w{f.WireType} ");
                    Log.Info("Parser", $"{cmd} pb 里没有 f3 条目，顶层字段: {shape}");
                }
                return null;
            }

            var list = new System.Collections.Generic.List<OnlineViewerInfo>();

            foreach (var item in items)
            {
                var ch = item.Children;
                if (ch == null || ch.Count == 0) continue;

                var u = new OnlineViewerInfo();

                var uidF = ProtoReader.GetVarint(ch, 1);
                if (!uidF.HasValue) continue;
                u.Uid = (long)uidF.Value;

                u.Name = ProtoReader.GetString(ch, 4) ?? "";
                if (string.IsNullOrEmpty(u.Name)) continue;

                u.Face = ProtoReader.GetString(ch, 2) ?? "";

                // 贡献值是字符串（"0"、"2" 这种）
                string scoreStr = ProtoReader.GetString(ch, 3);
                if (long.TryParse(scoreStr, out long sc)) u.Score = sc;

                var rankF = ProtoReader.GetVarint(ch, 5);
                if (rankF.HasValue) u.Rank = (int)rankF.Value;

                list.Add(u);
            }

            Log.Debug("Parser", $"{cmd} 在线榜 {list.Count} 人（pb）: {JoinNames(list)}");
            return list;
        }

        /// <summary>取前几个名字拼成日志</summary>
        private static string JoinNames(System.Collections.Generic.List<OnlineViewerInfo> list)
        {
            var sb = new System.Text.StringBuilder();
            int n = Math.Min(6, list.Count);
            for (int i = 0; i < n; i++)
            {
                if (i > 0) sb.Append('、');
                sb.Append(list[i].Name);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 在 JSON 树里找「观众数组」：元素是对象、带 uid、带 uname 或 name。
        /// B站 这个字段藏得深，不同版本层级不一样，硬找比猜字段名靠谱。
        /// </summary>
        private static JsonElement? FindViewerArray(JsonElement e, int depth)
        {
            if (depth > 4) return null;

            if (e.ValueKind == JsonValueKind.Array)
            {
                foreach (var first in e.EnumerateArray())
                {
                    if (first.ValueKind != JsonValueKind.Object) break;

                    bool hasUid = first.TryGetProperty("uid", out _);
                    bool hasName = first.TryGetProperty("uname", out _) ||
                                   first.TryGetProperty("name", out _) ||
                                   first.TryGetProperty("uinfo", out _);

                    if (hasUid && hasName) return e;
                    break;
                }

                // 数组里可能套数组，继续往下找
                foreach (var child in e.EnumerateArray())
                {
                    var r = FindViewerArray(child, depth + 1);
                    if (r.HasValue) return r;
                }
                return null;
            }

            if (e.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in e.EnumerateObject())
                {
                    var r = FindViewerArray(p.Value, depth + 1);
                    if (r.HasValue) return r;
                }
            }

            return null;
        }

        private static EnterMessage ParseInteractLegacy(JsonElement root)
        {
            if (!root.TryGetProperty("data", out var d)) return null;
            long msgType = GetLong(d, "msg_type");
            if (msgType != 1) return null;   // 只关心进房

            return new EnterMessage
            {
                UserId = GetLong(d, "uid"),
                UserName = GetString(d, "uname"),
                Time = DateTime.Now
            };
        }

        // ── 工具 ─────────────────────────────────

        private static string FindUserName(System.Collections.Generic.List<ProtoReader.Field> fields, int depth = 0)
        {
            if (fields == null || depth > 4) return null;

            foreach (var f in fields)
            {
                if (f.WireType != 2 || f.Bytes == null) continue;
                string s = ProtoReader.DecodeString(f.Bytes);
                if (s != null && LooksLikeName(s)) return s;
            }
            foreach (var f in fields)
            {
                if (f.Children == null) continue;
                var r = FindUserName(f.Children, depth + 1);
                if (r != null) return r;
            }
            return null;
        }

        private static bool LooksLikeName(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            if (s.Length > 32) return false;
            if (s.StartsWith("http")) return false;
            if (s.StartsWith("#")) return false;
            if (s.StartsWith("{")) return false;
            foreach (char c in s)
                if (c == '\n' || c == '\r') return false;
            return true;
        }

        private static string ExtractFromCopyWriting(string s, string open, string close)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int a = s.IndexOf(open, StringComparison.Ordinal);
            if (a < 0) return "";
            a += open.Length;
            int b = s.IndexOf(close, a, StringComparison.Ordinal);
            return b < 0 ? "" : s.Substring(a, b - a);
        }

        private static string GetString(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        private static long GetLong(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
    }
}
