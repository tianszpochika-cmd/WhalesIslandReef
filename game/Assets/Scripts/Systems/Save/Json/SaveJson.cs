// ============================================================
// SaveJson —— 极简 JSON 编解码（存档专用）
//
// 为什么自写：Unity 的 JsonUtility 不支持 Dictionary，模型回复解析器
//   不属于存档依赖。
//   存档字段均为简单组合（对象/数组/标量），一个递归下降解析器足够，
//   且保持 Systems 层"零第三方托管依赖"。
//
// 中间表示约定：
//   Parse → object（Dictionary<string,object> | List<object> | string |
//                    long | double | bool | null）
//   Stringify(object) → 对应 JSON 文本（整数写为 long/int，浮点写为 double/float）
// ============================================================

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Whalebone.Systems.Save
{
    internal static class SaveJson
    {
        // ---------------- 解码 ----------------

        // 最后一项为校验字段时，只保留实际签发的正文。旧写入器使用各自运行库的双精度 R 格式。
        private sealed class CheckedFields : Dictionary<string, object>
        {
            internal readonly string Body;
            internal CheckedFields(Dictionary<string, object> fields, string body)
                : base(fields, StringComparer.Ordinal) => Body = body;
        }

        internal static string CheckedBody(Dictionary<string, object> fields)
            => (fields as CheckedFields)?.Body;

        public static object Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            var p = new Parser(json);
            object v = p.ParseValue();
            p.SkipWs();
            if (!p.AtEnd) throw new FormatException("JSON 尾部存在多余内容: " + p.Peek());
            return v;
        }

        public static Dictionary<string, object> ParseDict(string json)
        {
            object v = Parse(json);
            return v as Dictionary<string, object> ?? throw new FormatException("需要 JSON 对象");
        }

        public static List<object> ParseArray(string json)
        {
            object v = Parse(json);
            return v as List<object> ?? throw new FormatException("需要 JSON 数组");
        }

        private sealed class Parser
        {
            private readonly string _s;
            private int _i;

            public Parser(string s) { _s = s; }
            public bool AtEnd => _i >= _s.Length;
            public char Peek() => _s[_i];

            public void SkipWs()
            {
                while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\n' || _s[_i] == '\r')) _i++;
            }

            public object ParseValue(int depth = 0)
            {
                // 正常档案最深仅数层。预览同样必须阻止异常嵌套耗尽调用栈。
                if (depth > 32) throw new FormatException("存档字段嵌套过深");
                SkipWs();
                if (AtEnd) throw new FormatException("JSON 意外结束");
                char c = _s[_i];
                switch (c)
                {
                    case '{': return ParseObject(depth);
                    case '[': return ParseArray(depth);
                    case '"': return ParseString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default: return ParseNumber();
                }
            }

            private void Expect(string word)
            {
                if (_i + word.Length > _s.Length || _s.Substring(_i, word.Length) != word)
                    throw new FormatException("非法 JSON 字面量");
                _i += word.Length;
            }

            private Dictionary<string, object> ParseObject(int depth)
            {
                int start = _i, separator = -1;
                var obj = new Dictionary<string, object>(StringComparer.Ordinal);
                _i++; // '{'
                SkipWs();
                if (!AtEnd && _s[_i] == '}') { _i++; return obj; }
                while (true)
                {
                    SkipWs();
                    if (AtEnd || _s[_i] != '"') throw new FormatException("对象键必须是字符串");
                    string key = ParseString();
                    SkipWs();
                    if (AtEnd || _s[_i] != ':') throw new FormatException("对象缺冒号");
                    _i++;
                    if (obj.ContainsKey(key)) throw new FormatException("存档字段重复");
                    obj.Add(key, ParseValue(depth + 1));
                    SkipWs();
                    if (AtEnd) throw new FormatException("对象未闭合");
                    if (_s[_i] == ',') { separator = _i++; continue; }
                    if (_s[_i] == '}')
                    {
                        _i++;
                        if (key == "check" && separator > start && obj.ContainsKey("marks"))
                            return new CheckedFields(obj, _s.Substring(start, separator - start) + "}");
                        return obj;
                    }
                    throw new FormatException("对象分隔符非法");
                }
            }

            private List<object> ParseArray(int depth)
            {
                var list = new List<object>();
                _i++; // '['
                SkipWs();
                if (!AtEnd && _s[_i] == ']') { _i++; return list; }
                while (true)
                {
                    list.Add(ParseValue(depth + 1));
                    SkipWs();
                    if (AtEnd) throw new FormatException("数组未闭合");
                    if (_s[_i] == ',') { _i++; continue; }
                    if (_s[_i] == ']') { _i++; return list; }
                    throw new FormatException("数组分隔符非法");
                }
            }

            private string ParseString()
            {
                _i++; // '"'
                var sb = new StringBuilder();
                while (true)
                {
                    if (AtEnd) throw new FormatException("字符串未闭合");
                    char c = _s[_i++];
                    if (c < ' ') throw new FormatException("字符串包含未转义的控制字符");
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (AtEnd) throw new FormatException("转义未完成");
                    char e = _s[_i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_i + 4 > _s.Length) throw new FormatException("\\u 转义非法");
                            string hex = _s.Substring(_i, 4);
                            _i += 4;
                            sb.Append((char)int.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
                            break;
                        default: throw new FormatException("非法转义 \\" + e);
                    }
                }
            }

            private bool AtDigit => !AtEnd && Peek() >= '0' && Peek() <= '9';

            private void ReadDigits()
            {
                if (!AtDigit) throw new FormatException("存档数字缺少数位");
                while (AtDigit) _i++;
            }

            private object ParseNumber()
            {
                int start = _i;
                if (Peek() == '-') _i++;
                if (!AtEnd && Peek() == '0') _i++;
                else ReadDigits();
                bool floating = false;
                if (!AtEnd && Peek() == '.')
                {
                    _i++;
                    ReadDigits();
                    floating = true;
                }
                if (!AtEnd && (Peek() == 'e' || Peek() == 'E'))
                {
                    _i++;
                    if (!AtEnd && (Peek() == '-' || Peek() == '+')) _i++;
                    ReadDigits();
                    floating = true;
                }
                string number = _s.Substring(start, _i - start);
                if (!floating) return long.Parse(number, NumberStyles.Integer, CultureInfo.InvariantCulture);
                double d = double.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d)) throw new FormatException("非有限数值");
                return d;
            }
        }

        // ---------------- 编码 ----------------

        public static string Stringify(object value) => Stringify(value, false);

        // Unity 的历史航次凭证基于 Mono 的 R 格式。.NET 9 的 R 使用最短十进制表示。
        // 数值本身不作近似，兼容分支要求十进制能还原同一 double。
        internal static string Stringify(object value, bool monoNumbers)
        {
            var sb = new StringBuilder(256);
            WriteValue(sb, value, monoNumbers);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object v, bool monoNumbers)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string s) { WriteString(sb, s); return; }
            if (v is bool b) { sb.Append(b ? "true" : "false"); return; }
            if (v is long l) { sb.Append(l.ToString(CultureInfo.InvariantCulture)); return; }
            if (v is int i) { sb.Append(i.ToString(CultureInfo.InvariantCulture)); return; }
            if (v is float f) { WriteNumber(sb, (double)f, monoNumbers); return; }
            if (v is double d) { WriteNumber(sb, d, monoNumbers); return; }
            if (v is IDictionary dict)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry entry in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, Convert.ToString(entry.Key, CultureInfo.InvariantCulture));
                    sb.Append(':');
                    WriteValue(sb, entry.Value, monoNumbers);
                }
                sb.Append('}');
                return;
            }
            if (v is IList list)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in list)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteValue(sb, item, monoNumbers);
                }
                sb.Append(']');
                return;
            }
            if (v is Enum e) { WriteString(sb, e.ToString()); return; }
            // 未知类型兜底：按字符串处理（存档字段不应出现）
            WriteString(sb, v.ToString());
        }

        private static void WriteNumber(StringBuilder sb, double d, bool monoNumbers)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) throw new FormatException("非有限数值");
            if (monoNumbers)
            {
                if (d == 0) { sb.Append('0'); return; }
                var number = d.ToString("G15", CultureInfo.InvariantCulture);
                sb.Append(double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var restored) &&
                          restored == d ? number : d.ToString("G17", CultureInfo.InvariantCulture));
            }
            else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ---------------- 便捷读取 ----------------

        public static string GetStr(Dictionary<string, object> d, string key, string def = null)
        {
            return d != null && d.TryGetValue(key, out object v) && v is string s ? s : def;
        }

        public static string RequiredString(Dictionary<string, object> row, string key)
            => row[key] as string ?? throw new FormatException("存档字段应为文本 " + key);

        public static void RequireFields(Dictionary<string, object> data, params string[] keys)
        {
            if (data.Count != keys.Length) throw new FormatException("存档字段数量不匹配");
            foreach (var key in keys)
                if (!data.ContainsKey(key)) throw new FormatException("存档缺少字段 " + key);
        }

        public static int GetInt(Dictionary<string, object> row, string key) => ReadInt(row[key]);

        public static int ReadInt(object value) => value is long n
            ? checked((int)n) : throw new FormatException("存档字段应为整数");

        public static float GetFloat(Dictionary<string, object> row, string key,
            double min = -float.MaxValue, double max = float.MaxValue)
        {
            object value = row[key];
            double n = value is double d ? d : value is long l ? l : throw new FormatException("存档字段应为数值 " + key);
            if (double.IsNaN(n) || n < min || n > max) throw new FormatException("存档数值越界 " + key);
            return (float)n;
        }

        public static List<string> RequiredStrings(object value)
        {
            if (!(value is List<object> items)) throw new FormatException("需要字符串数组");
            var result = new List<string>();
            foreach (var item in items)
                result.Add(item as string ?? throw new FormatException("需要字符串"));
            return result;
        }
    }
}
