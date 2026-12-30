using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Numerics;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DanmakuTts.Tts
{
    /// <summary>
    /// 微软 Edge 免费神经语音引擎（无需 API Key，支持晓晓/云希/晓伊等高自然度语音）。
    /// 使用最新 Sec-MS-GEC v2 鉴权协议与 WebSocket 音频流直出 MP3。
    /// </summary>
    public sealed class EdgeTtsEngine : ITtsEngine
    {
        public string Id => "edge-tts";
        public string Name => "微软 Edge 神经语音（推荐）";
        public bool IsAvailable => true;
        public string UnavailableReason => "";

        private const string TrustedClientToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
        private const string ChromiumFullVersion = "143.0.3650.75";
        private const string ChromiumMajorVersion = "143";
        private const string SecMsGecVersion = "2-" + ChromiumFullVersion;
        private const string OutputFormat = "audio-24khz-48kbitrate-mono-mp3";
        private const string UserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/" + ChromiumMajorVersion + ".0.0.0 Safari/537.36 " +
            "Edg/" + ChromiumMajorVersion + ".0.0.0";

        private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(8);

        public TtsVoice[] GetVoices() => new[]
        {
            new TtsVoice { Id = "zh-CN-XiaoxiaoNeural",          Display = "晓晓（温暖自然女声 · 推荐）", Note = "微软神经语音" },
            new TtsVoice { Id = "zh-CN-YunxiNeural",             Display = "云希（阳光青年男声）",        Note = "微软神经语音" },
            new TtsVoice { Id = "zh-CN-XiaoyiNeural",            Display = "晓伊（活泼甜美女声）",        Note = "微软神经语音" },
            new TtsVoice { Id = "zh-CN-YunjianNeural",           Display = "云健（沉稳解说男声）",        Note = "微软神经语音" },
            new TtsVoice { Id = "zh-CN-YunyangNeural",           Display = "云扬（新闻播音男声）",        Note = "微软神经语音" },
            new TtsVoice { Id = "zh-CN-liaoning-XiaobeiNeural",  Display = "晓北（东北方言女声）",        Note = "微软神经语音" },
            new TtsVoice { Id = "zh-CN-shaanxi-XiaoniNeural",    Display = "晓妮（陕西方言女声）",        Note = "微软神经语音" },
            new TtsVoice { Id = "zh-HK-HiuGaaiNeural",           Display = "晓佳（粤语女声）",            Note = "微软神经语音" },
            new TtsVoice { Id = "zh-TW-HsiaoChenNeural",         Display = "晓臻（台湾女声）",            Note = "微软神经语音" },
            new TtsVoice { Id = "ja-JP-NanamiNeural",            Display = "Nanami（日语女声）",          Note = "微软神经语音" },
        };

        public async Task<string> SynthesizeAsync(string text, TtsOptions options,
            string outputDir, CancellationToken ct)
        {
            Directory.CreateDirectory(outputDir);
            string file = Path.Combine(outputDir, "edge_" + Guid.NewGuid().ToString("N") + ".mp3");

            string voice = options?.Voice;
            if (string.IsNullOrWhiteSpace(voice) || !voice.Contains("Neural", StringComparison.OrdinalIgnoreCase))
                voice = "zh-CN-XiaoxiaoNeural";

            int speed = Math.Clamp(options?.Speed ?? 0, -50, 50);
            int pitch = Math.Clamp(options?.Pitch ?? 0, -50, 50);
            string rateStr = speed >= 0 ? $"+{speed}%" : $"{speed}%";
            string pitchStr = pitch >= 0 ? $"+{pitch}Hz" : $"{pitch}Hz";

            // 先直连，失败时自动尝试系统代理（兼顾直连与代理网络环境）
            bool[] proxyPlan = { false, true };
            Exception last = null;

            foreach (bool useProxy in proxyPlan)
            {
                ct.ThrowIfCancellationRequested();
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                attemptCts.CancelAfter(AttemptTimeout);
                try
                {
                    byte[] audio = await SynthesizeOnceAsync(text, voice, rateStr, pitchStr, useProxy, attemptCts.Token);
                    if (audio.Length < 400)
                        throw new InvalidOperationException($"Edge 语音返回音频过短（{audio.Length} 字节）");

                    await File.WriteAllBytesAsync(file, audio, ct);
                    return file;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    last = new TimeoutException($"Edge 语音合成超时（{AttemptTimeout.TotalSeconds:0}s）");
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }

            throw new InvalidOperationException($"Edge 语音合成失败：{last?.Message ?? "未知错误"}", last);
        }

        private static async Task<byte[]> SynthesizeOnceAsync(
            string text, string voice, string rateStr, string pitchStr,
            bool useProxy, CancellationToken ct)
        {
            using var ws = new ClientWebSocket();
            if (!useProxy)
                ws.Options.Proxy = null;

            ws.Options.SetRequestHeader("Pragma", "no-cache");
            ws.Options.SetRequestHeader("Cache-Control", "no-cache");
            ws.Options.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
            ws.Options.SetRequestHeader("User-Agent", UserAgent);
            ws.Options.SetRequestHeader("Accept-Encoding", "gzip, deflate, br, zstd");
            ws.Options.SetRequestHeader("Accept-Language", "en-US,en;q=0.9");
            ws.Options.SetRequestHeader("Cookie", $"muid={Guid.NewGuid():N};".ToUpperInvariant());

            string connId = Guid.NewGuid().ToString("N");
            string gec = EdgeDrm.GenerateSecMsGecV2();
            string url = $"wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1" +
                         $"?TrustedClientToken={TrustedClientToken}" +
                         $"&Sec-MS-GEC={gec}" +
                         $"&Sec-MS-GEC-Version={SecMsGecVersion}" +
                         $"&ConnectionId={connId}";

            await ws.ConnectAsync(new Uri(url), ct);

            string timestamp = DateTime.UtcNow.ToString("ddd MMM dd yyyy HH:mm:ss 'GMT+0000 (Coordinated Universal Time)'",
                System.Globalization.CultureInfo.InvariantCulture);

            string configMsg =
                $"X-Timestamp:{timestamp}\r\n" +
                "Content-Type:application/json; charset=utf-8\r\n" +
                "Path:speech.config\r\n\r\n" +
                "{\"context\":{\"synthesis\":{\"audio\":{" +
                "\"metadataoptions\":{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"}," +
                $"\"outputFormat\":\"{OutputFormat}\"" +
                "}}}}\r\n";

            await SendTextAsync(ws, configMsg, ct);

            string reqId = Guid.NewGuid().ToString("N");
            string escapedText = SecurityElement.Escape(text ?? "") ?? "";
            string ssmlMsg =
                $"X-RequestId:{reqId}\r\n" +
                "Content-Type:application/ssml+xml\r\n" +
                $"X-Timestamp:{timestamp}Z\r\n" +
                "Path:ssml\r\n\r\n" +
                "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='zh-CN'>" +
                $"<voice name='{voice}'>" +
                $"<prosody pitch='{pitchStr}' rate='{rateStr}' volume='+0%'>{escapedText}</prosody>" +
                "</voice></speak>";

            await SendTextAsync(ws, ssmlMsg, ct);

            using var audioOut = new MemoryStream(16384);
            var recvBuf = new byte[16384];

            while (ws.State == WebSocketState.Open)
            {
                using var msgStream = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(recvBuf), ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                        break;
                    msgStream.Write(recvBuf, 0, result.Count);
                } while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Close)
                    break;

                if (result.MessageType == WebSocketMessageType.Text)
                {
                    string txt = Encoding.UTF8.GetString(msgStream.GetBuffer(), 0, (int)msgStream.Length);
                    if (txt.Contains("Path:turn.end", StringComparison.Ordinal))
                        break;
                }
                else if (result.MessageType == WebSocketMessageType.Binary)
                {
                    byte[] frame = msgStream.GetBuffer();
                    int len = (int)msgStream.Length;
                    if (len > 2)
                    {
                        int headerLen = (frame[0] << 8) | frame[1];
                        int dataOffset = 2 + headerLen;
                        if (dataOffset < len)
                            audioOut.Write(frame, dataOffset, len - dataOffset);
                    }
                }
            }

            try
            {
                if (ws.State == WebSocketState.Open)
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
            }
            catch { }

            return audioOut.ToArray();
        }

        private static Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            return ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
        }

        /// <summary>
        /// 微软 Edge ReadAloud Sec-MS-GEC v2 令牌生成器（移植自 edge-tts v7.3+）。
        /// </summary>
        private static class EdgeDrm
        {
            private const long WinEpoch = 11644473600L;

            private static readonly uint[] Sha256Initial =
            {
                0x6A09E667u, 0xBB67AE85u, 0x3C6EF372u, 0xA54FF53Au,
                0x510E527Fu, 0x9B05688Cu, 0x1F83D9ABu, 0x5BE0CD19u,
            };

            private static readonly uint[] Sha256State =
            {
                0xFD9FBEA2u, 0x91243CE7u, 0xBE499094u, 0xCD2E1E0Au,
                0x6C006F49u, 0x04BD35ABu, 0xFEB0A7E4u, 0x03EFFBD2u,
            };

            private static readonly uint[] Sha256Schedule =
            {
                0xEB24BF9Eu, 0x1558691Fu, 0xA0C09EE2u, 0x0CFA32BAu,
                0xA622EE8Cu, 0xD1DD9491u, 0xC0DD25A0u, 0xF9E70AB6u,
                0xF0C31573u, 0x7058CE4Eu, 0x7188E606u, 0x00E5AB33u,
                0xD258B060u, 0x72766564u,
            };

            private static readonly uint[] Sha256RoundConstants =
            {
                0x428A2F98u, 0x71374491u, 0xB5C0FBCFu, 0xE9B5DBA5u, 0x3956C25Bu, 0x59F111F1u, 0x923F82A4u, 0xAB1C5ED5u,
                0xD807AA98u, 0x12835B01u, 0x243185BEu, 0x550C7DC3u, 0x72BE5D74u, 0x80DEB1FEu, 0x9BDC06A7u, 0xC19BF174u,
                0xE49B69C1u, 0xEFBE4786u, 0x0FC19DC6u, 0x240CA1CCu, 0x2DE92C6Fu, 0x4A7484AAu, 0x5CB0A9DCu, 0x76F988DAu,
                0x983E5152u, 0xA831C66Du, 0xB00327C8u, 0xBF597FC7u, 0xC6E00BF3u, 0xD5A79147u, 0x06CA6351u, 0x14292967u,
                0x27B70A85u, 0x2E1B2138u, 0x4D2C6DFCu, 0x53380D13u, 0x650A7354u, 0x766A0ABBu, 0x81C2C92Eu, 0x92722C85u,
                0xA2BFE8A1u, 0xA81A664Bu, 0xC24B8B70u, 0xC76C51A3u, 0xD192E819u, 0xD6990624u, 0xF40E3585u, 0x106AA070u,
                0x19A4C116u, 0x1E376C08u, 0x2748774Cu, 0x34B0BCB5u, 0x391C0CB3u, 0x4ED8AA4Au, 0x5B9CCA4Fu, 0x682E6FF3u,
                0x748F82EEu, 0x78A5636Fu, 0x84C87814u, 0x8CC70208u, 0x90BEFFFAu, 0xA4506CEBu, 0xBEF9A3F7u, 0xC67178F2u,
            };

            private const uint Sha256Adjustment = 0xC9DC06A7u;
            private const uint Sha256Sigma0Adjustment = 0x059C0B80u;
            private const uint Sha256Sigma1Adjustment = 0x000B92C0u;

            private static readonly (uint Coeff, uint Offset)[] Cs64Coefficients =
            {
                (0xE82E91B1u, 0xB32700D0u),
                (0x44DE24C6u, 0x88DFF51Du),
                (0x3BEB65BCu, 0x29514038u),
                (0xC89C5933u, 0xB328CBDFu),
                (0x8D1EC211u, 0xD405B4D5u),
                (0x314EF5D5u, 0x26E55F3Cu),
                (0xE92491B1u, 0x607801C6u),
                (0xF0A5B9D5u, 0x82B2C1FBu),
                (0x06064CF3u, 0xFA51A3DAu),
                (0xDA79FA60u, 0x207CC464u),
                (0xBED20560u, 0x3C3C74F3u),
                (0x89F9C9F8u, 0xD2D14B61u),
                (0x35FA38C6u, 0xBB04A2C1u),
                (0xCB49E3C6u, 0xC5626167u),
            };

            private const uint Cs64Factor = 0x82893933u;
            private const uint Cs64Adjustment0 = 0xF2F90B1Au;
            private const uint Cs64Adjustment1 = 0x0B1A0000u;

            private static readonly uint[] Sha256BlockConstants = BuildBlockConstants();

            private static uint[] BuildBlockConstants()
            {
                var c = (uint[])Sha256RoundConstants.Clone();
                c[14] = Sha256Adjustment;
                return c;
            }

            public static string GenerateSecMsGecV2()
            {
                long ticks = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + WinEpoch;
                ticks -= ticks % 300;
                ticks *= 10_000_000L;
                byte[] data = Encoding.ASCII.GetBytes($"{ticks}{TrustedClientToken}");
                byte[] digest = ComputeSha256Digest(data);
                var (w0, w1) = ComputeCs64Digest(data, digest);

                Span<byte> csBytes = stackalloc byte[8];
                BinaryPrimitives.WriteUInt32LittleEndian(csBytes.Slice(0, 4), w0);
                BinaryPrimitives.WriteUInt32LittleEndian(csBytes.Slice(4, 4), w1);

                return $"{Convert.ToHexString(csBytes)}-{Convert.ToHexString(digest)}";
            }

            private static uint Rol16(uint v) => (v << 16) | (v >> 16);

            private static uint Sigma0(uint v) =>
                BitOperations.RotateRight(v, 7) ^ BitOperations.RotateRight(v, 18) ^ (v >> 3);

            private static uint Sigma1(uint v) =>
                BitOperations.RotateRight(v, 17) ^ BitOperations.RotateRight(v, 19) ^ (v >> 10);

            private static void ExpandSchedule(uint[] w, int start)
            {
                unchecked
                {
                    for (int i = start; i < 64; i++)
                        w[i] = Sigma1(w[i - 2]) + w[i - 7] + Sigma0(w[i - 15]) + w[i - 16];
                }
            }

            private static uint[] RunRounds(uint[] state, uint[] w, int firstRound)
            {
                unchecked
                {
                    uint a = state[0], b = state[1], c = state[2], d = state[3];
                    uint e = state[4], f = state[5], g = state[6], h = state[7];
                    uint[] k = firstRound == 14 ? Sha256BlockConstants : Sha256RoundConstants;

                    for (int i = firstRound; i < 64; i++)
                    {
                        uint s1 = BitOperations.RotateRight(e, 6) ^ BitOperations.RotateRight(e, 11) ^ BitOperations.RotateRight(e, 25);
                        uint ch = g ^ (e & (f ^ g));
                        uint t1 = h + s1 + ch + k[i] + w[i];
                        uint s0 = BitOperations.RotateRight(a, 2) ^ BitOperations.RotateRight(a, 13) ^ BitOperations.RotateRight(a, 22);
                        uint maj = (a & b) | (c & (a | b));
                        uint t2 = s0 + maj;

                        h = g; g = f; f = e; e = d + t1;
                        d = c; c = b; b = a; a = t1 + t2;
                    }
                    return new[] { a, b, c, d, e, f, g, h };
                }
            }

            private static uint[] Sha256Init(byte[] data)
            {
                unchecked
                {
                    var w = new uint[64];
                    w[14] = ((uint)data[0] << 16) | ((uint)data[1] << 8) | data[2];
                    w[15] = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(3, 4));

                    for (int i = 16; i < 30; i++)
                    {
                        uint val = Sha256Schedule[i - 16];
                        if (i - 2 >= 14)
                            val += i == 16 ? (Sigma1(w[i - 2]) ^ Sha256Sigma1Adjustment) : Sigma1(w[i - 2]);
                        if (i - 7 >= 14)
                            val += w[i - 7];
                        if (i - 15 >= 14)
                            val += i == 29 ? (Sigma0(w[i - 15]) ^ Sha256Sigma0Adjustment) : Sigma0(w[i - 15]);
                        w[i] = val;
                    }

                    w[30] = Sigma1(w[28]) + w[23] + Sigma0(w[15]) + w[14] + Sha256Adjustment - Sha256RoundConstants[14];
                    ExpandSchedule(w, 31);
                    uint[] working = RunRounds(Sha256State, w, 14);

                    var res = new uint[8];
                    for (int i = 0; i < 8; i++)
                        res[i] = Sha256Initial[i] + working[i];
                    return res;
                }
            }

            private static byte[] ComputeSha256Digest(byte[] data)
            {
                unchecked
                {
                    int totalLen = 57 + data.Length;
                    int zeroPad = (((55 - totalLen) % 64) + 64) % 64;
                    int tailLen = (data.Length - 7) + 1 + zeroPad + 8;
                    byte[] padded = new byte[tailLen];
                    Buffer.BlockCopy(data, 7, padded, 0, data.Length - 7);
                    padded[data.Length - 7] = 0x80;
                    BinaryPrimitives.WriteUInt64BigEndian(padded.AsSpan(tailLen - 8, 8), (ulong)totalLen * 8UL);

                    uint[] state = Sha256Init(data);
                    var w = new uint[64];
                    for (int offset = 0; offset < padded.Length; offset += 64)
                    {
                        for (int i = 0; i < 16; i++)
                            w[i] = BinaryPrimitives.ReadUInt32BigEndian(padded.AsSpan(offset + i * 4, 4));
                        ExpandSchedule(w, 16);
                        uint[] working = RunRounds(state, w, 0);
                        for (int i = 0; i < 8; i++)
                            state[i] += working[i];
                    }

                    byte[] outBytes = new byte[32];
                    for (int i = 0; i < 8; i++)
                        BinaryPrimitives.WriteUInt32BigEndian(outBytes.AsSpan(i * 4, 4), state[i]);
                    return outBytes;
                }
            }

            private static List<uint> WordsLe4Even(byte[] raw)
            {
                int pad = (4 - (raw.Length % 4)) % 4;
                byte[] buf = new byte[raw.Length + pad];
                Buffer.BlockCopy(raw, 0, buf, 0, raw.Length);
                var list = new List<uint>(buf.Length / 4 + 1);
                for (int i = 0; i < buf.Length; i += 4)
                    list.Add(BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(i, 4)));
                if (list.Count % 2 != 0)
                    list.Add(0u);
                return list;
            }

            private static (uint, uint) ComputeCs64Digest(byte[] data, byte[] digest)
            {
                unchecked
                {
                    uint keyA = BinaryPrimitives.ReadUInt32LittleEndian(digest.AsSpan(0, 4)) | 1u;
                    uint keyB = BinaryPrimitives.ReadUInt32LittleEndian(digest.AsSpan(4, 4)) | 1u;
                    uint factor0 = keyA * Cs64Factor;
                    uint factor1 = keyB * Cs64Factor;

                    var terms = new List<uint>(Cs64Coefficients.Length + 32);
                    var offsets = new List<uint>(Cs64Coefficients.Length + 32);

                    for (int i = 0; i < Cs64Coefficients.Length; i++)
                    {
                        terms.Add(Cs64Coefficients[i].Coeff * (i % 2 == 0 ? factor0 : factor1));
                        offsets.Add(Cs64Coefficients[i].Offset);
                    }

                    byte[] prefixed = new byte[data.Length + 1];
                    Buffer.BlockCopy(data, 0, prefixed, 1, data.Length);
                    var words = WordsLe4Even(prefixed);

                    for (int i = 0; i < words.Count; i++)
                    {
                        uint word = words[i];
                        uint term = word * (i % 2 == 0 ? keyA : keyB);
                        uint offset = Rol16(word) * (i % 2 == 0 ? 0xEF0569FBu : 0xC31713DBu);
                        if (i == 0)
                        {
                            term += Cs64Adjustment0 * factor0;
                            offset += Cs64Adjustment1;
                        }
                        terms.Add(term);
                        offsets.Add(offset);
                    }

                    uint swapAcc = 0, swapLast = 0, state = 0, acc = 0;
                    for (int i = 0; i < terms.Count; i += 2)
                    {
                        uint x = terms[i];
                        uint y = terms[i + 1];

                        uint t = Rol16(offsets[i] + x);
                        uint q = t * 0x76F50F34u;
                        swapAcc += Rol16(q) * 0xC3EFEA97u + q;

                        t = Rol16(offsets[i + 1] + y);
                        q = t * 0x1881CE3Cu;
                        swapLast = Rol16(q) * 0x35BD1EC9u + q;
                        swapAcc += swapLast;

                        state = state * keyA + x;
                        state = Rol16(state) * 0xCF98B111u;
                        state = Rol16(state) * 0x87085B9Fu;
                        state = Rol16(state) * 0x12CEB96Du;
                        state = Rol16(state) * 0x257E1D83u;
                        acc += state;

                        t = state * keyB + y;
                        t = Rol16(t) * 0xA27416F5u;
                        t = Rol16(t) * 0xD38396FFu;
                        state = Rol16(Rol16(t) * 0x7C932B89u) * 0xBFA49F69u;
                        acc += state;
                    }

                    return (swapLast ^ state, swapAcc ^ acc);
                }
            }
        }
    }
}
