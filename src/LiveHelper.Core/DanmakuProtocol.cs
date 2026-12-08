using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace LiveHelper.Core
{
    /// <summary>
    /// B 站弹幕协议：二进制包编解码。
    ///
    /// 包结构（大端序）：
    ///   0-3   total_len   包总长
    ///   4-5   header_len  固定 16
    ///   6-7   protover    0=JSON 1=人气值(int) 2=zlib 3=brotli
    ///   8-11  op
    ///   12-15 seq
    ///
    /// op: 2=心跳 3=心跳回复 5=通知 7=认证 8=认证回复
    /// </summary>
    public static class DanmakuProtocol
    {
        public const int HeaderLength = 16;

        public const int OpHeartbeat = 2;
        public const int OpHeartbeatReply = 3;
        public const int OpNotification = 5;
        public const int OpAuth = 7;
        public const int OpAuthReply = 8;

        public const int ProtoJson = 0;
        public const int ProtoPopularity = 1;
        public const int ProtoZlib = 2;
        public const int ProtoBrotli = 3;

        /// <summary>构造一个包（用于发送心跳/认证）</summary>
        public static byte[] Build(int op, string bodyJson)
        {
            byte[] body = Encoding.UTF8.GetBytes(bodyJson ?? "");
            var packet = new byte[HeaderLength + body.Length];

            WriteInt32BE(packet, 0, packet.Length);
            WriteInt16BE(packet, 4, HeaderLength);
            WriteInt16BE(packet, 6, ProtoJson);
            WriteInt32BE(packet, 8, op);
            WriteInt32BE(packet, 12, 1);

            if (body.Length > 0)
                Buffer.BlockCopy(body, 0, packet, HeaderLength, body.Length);

            return packet;
        }

        /// <summary>
        /// 解析一个收到的包，把其中的 JSON 消息逐条回调。
        /// 会自动处理 zlib / brotli 解压和嵌套包。
        /// </summary>
        public static void Parse(byte[] data, Action<string> onJson)
        {
            int offset = 0;
            int count = 0;

            while (offset + HeaderLength <= data.Length)
            {
                int packetLen = ReadInt32BE(data, offset);
                int headerLen = ReadInt16BE(data, offset + 4);
                int protoVer = ReadInt16BE(data, offset + 6);
                int op = ReadInt32BE(data, offset + 8);

                // 包长不合理就停（防止死循环或越界）
                if (packetLen < HeaderLength || offset + packetLen > data.Length)
                {
                    Log.Warn("Danmaku", $"包长异常 offset={offset} packetLen={packetLen} " +
                                        $"dataLen={data.Length} headerLen={headerLen} protoVer={protoVer} op={op}");
                    break;
                }

                int bodyLen = packetLen - headerLen;
                if (bodyLen > 0)
                    HandleBody(protoVer, op, data, offset + headerLen, bodyLen, onJson);

                offset += packetLen;
                count++;
            }

            if (offset != data.Length && count > 0)
            {
                Log.Warn("Danmaku", $"解包未对齐: 已处理 {count} 包, offset={offset}/{data.Length}");
            }
        }

        private static void HandleBody(int protoVer, int op, byte[] data, int bodyOffset, int bodyLen, Action<string> onJson)
        {
            // op=3 是心跳回复，包体是 int32 人气值，不需要处理
            if (op == OpHeartbeatReply) return;

            // op=8 是认证回复，正常应该是 {"code":0}
            if (op == OpAuthReply)
            {
                try
                {
                    string body = Encoding.UTF8.GetString(data, bodyOffset, bodyLen);
                    if (body.Contains("\"code\":0") || body.Contains("\"code\": 0"))
                        Log.Info("Danmaku", "认证成功");
                    else
                        Log.Warn("Danmaku", "认证可能失败: " + (body.Length > 120 ? body.Substring(0, 120) : body));
                }
                catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }
                return;
            }

            try
            {
                switch (protoVer)
                {
                    case ProtoZlib:
                        {
                            using var input = new MemoryStream(data, bodyOffset, bodyLen);
                            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                            using var outMs = new MemoryStream();
                            zlib.CopyTo(outMs);
                            Parse(outMs.ToArray(), onJson);
                            break;
                        }

                    case ProtoBrotli:
                        {
                            using var input = new MemoryStream(data, bodyOffset, bodyLen);
                            using var br = new BrotliStream(input, CompressionMode.Decompress);
                            using var outMs = new MemoryStream();
                            br.CopyTo(outMs);
                            Parse(outMs.ToArray(), onJson);
                            break;
                        }

                    case ProtoPopularity:
                        // 人气值协议，忽略
                        break;

                    default:
                        {
                            string json = Encoding.UTF8.GetString(data, bodyOffset, bodyLen);
                            if (!string.IsNullOrWhiteSpace(json))
                                onJson(json);
                            break;
                        }
                }
            }
            catch (Exception ex)
            {
                // ⚠ 以前这里的异常被静默吞掉，导致「解压失败 → 弹幕全丢」但完全没日志。
                // 现在必须记下来，否则排查时完全看不到线索。
                Log.Error("Danmaku", $"解析包失败 protoVer={protoVer} op={op} len={bodyLen}", ex);
            }
        }

        // ── 大端序读写 ─────────────────────────────
        public static int ReadInt32BE(byte[] b, int o)
            => (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];

        public static int ReadInt16BE(byte[] b, int o)
            => (b[o] << 8) | b[o + 1];

        public static void WriteInt32BE(byte[] b, int o, int v)
        {
            b[o] = (byte)(v >> 24);
            b[o + 1] = (byte)(v >> 16);
            b[o + 2] = (byte)(v >> 8);
            b[o + 3] = (byte)v;
        }

        public static void WriteInt16BE(byte[] b, int o, int v)
        {
            b[o] = (byte)(v >> 8);
            b[o + 1] = (byte)v;
        }
    }
}
