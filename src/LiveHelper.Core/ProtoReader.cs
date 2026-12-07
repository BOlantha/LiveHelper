using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LiveHelper.Core
{
    /// <summary>
    /// 通用 protobuf wire-format 解析器。
    ///
    /// 为什么不用 .proto 生成的类：
    ///   B 站的 pb 字段没有公开的 .proto 定义，而且随时可能变。
    ///   但 wire format 本身是自描述的（field number + wire type），
    ///   所以可以通用地解出「字段号 → 值」的树，再按需取。
    ///
    /// 只实现解析，不生成类型。调用方用 TryGetString / TryGetVarint 取值。
    /// </summary>
    public static class ProtoReader
    {
        public class Field
        {
            public int Number;
            public int WireType;
            public ulong Varint;          // wire type 0
            public byte[] Bytes;          // wire type 2（可能是 string、bytes 或嵌套 message）
            public List<Field> Children;  // 解析成功的嵌套 message
        }

        public static List<Field> Parse(byte[] data)
        {
            var result = new List<Field>();
            int pos = 0;
            while (pos < data.Length)
            {
                if (!TryReadField(data, ref pos, out var f)) break;
                if (f != null) result.Add(f);
            }
            return result;
        }

        private static bool TryReadField(byte[] data, ref int pos, out Field field)
        {
            field = null;
            if (pos >= data.Length) return false;

            if (!TryReadVarint(data, ref pos, out ulong key)) return false;

            int number = (int)(key >> 3);
            int wireType = (int)(key & 0x7);

            if (number <= 0 || wireType == 3 || wireType == 4 || wireType > 5) return false;

            var f = new Field { Number = number, WireType = wireType };

            switch (wireType)
            {
                case 0: // varint
                    if (!TryReadVarint(data, ref pos, out ulong v)) return false;
                    f.Varint = v;
                    break;

                case 1: // 64-bit
                    if (pos + 8 > data.Length) return false;
                    pos += 8;
                    break;

                case 2: // length-delimited
                    if (!TryReadVarint(data, ref pos, out ulong len)) return false;
                    if (len > (ulong)(data.Length - pos)) return false;
                    var bytes = new byte[(int)len];
                    Buffer.BlockCopy(data, pos, bytes, 0, (int)len);
                    pos += (int)len;
                    f.Bytes = bytes;

                    // 尝试当嵌套 message 解析（成功且字段数合理才算）
                    var nested = TryParseNested(bytes);
                    if (nested != null && nested.Count > 0) f.Children = nested;
                    break;

                case 5: // 32-bit
                    if (pos + 4 > data.Length) return false;
                    pos += 4;
                    break;
            }

            field = f;
            return true;
        }

        private static List<Field> TryParseNested(byte[] bytes)
        {
            if (bytes.Length == 0) return null;
            // 头字节必须是合法的 tag（field number 从 1 开始，wire type 合法）
            byte b0 = bytes[0];
            if (b0 == 0) return null;

            int pos = 0;
            var list = new List<Field>();
            while (pos < bytes.Length)
            {
                if (!TryReadField(bytes, ref pos, out var f)) return null;
                if (f == null) return null;
                list.Add(f);
            }
            return list.Count > 0 && pos == bytes.Length ? list : null;
        }

        private static bool TryReadVarint(byte[] data, ref int pos, out ulong value)
        {
            value = 0;
            int shift = 0;
            while (pos < data.Length)
            {
                byte b = data[pos++];
                value |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return true;
                shift += 7;
                if (shift >= 64) return false;
            }
            return false;
        }

        // ── 便捷取值 ──────────────────────────────

        /// <summary>按字段号找第一个</summary>
        public static Field Get(List<Field> fields, int number)
        {
            if (fields == null) return null;
            foreach (var f in fields)
                if (f.Number == number) return f;
            return null;
        }

        /// <summary>按字段号找全部（repeated 字段用）</summary>
        public static List<Field> GetAll(List<Field> fields, int number)
        {
            var list = new List<Field>();
            if (fields == null) return list;
            foreach (var f in fields)
                if (f.Number == number) list.Add(f);
            return list;
        }

        public static ulong? GetVarint(List<Field> fields, int number)
        {
            var f = Get(fields, number);
            return f != null && f.WireType == 0 ? f.Varint : null;
        }

        /// <summary>取字符串。若不是合法 UTF-8 或有控制字符则返回 null</summary>
        public static string GetString(List<Field> fields, int number)
        {
            var f = Get(fields, number);
            if (f == null || f.WireType != 2 || f.Bytes == null) return null;
            return DecodeString(f.Bytes);
        }

        public static string DecodeString(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                string s = Encoding.UTF8.GetString(bytes);
                // 过滤控制字符，判断是不是真的字符串
                foreach (char c in s)
                    if (char.IsControl(c) && c != '\n' && c != '\r' && c != '\t') return null;
                return s;
            }
            catch { return null; }
        }

        /// <summary>递归查找第一个非空的指定字段号（用于结构不确定时）</summary>
        public static List<Field> FindRecursive(List<Field> fields, int number, int maxDepth = 4)
        {
            if (fields == null || maxDepth <= 0) return null;
            var hit = Get(fields, number);
            if (hit?.Children != null) return hit.Children;
            foreach (var f in fields)
            {
                if (f.Children == null) continue;
                var r = FindRecursive(f.Children, number, maxDepth - 1);
                if (r != null) return r;
            }
            return null;
        }
    }
}
