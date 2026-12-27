using System;
using System.Collections.Generic;
using System.Text;

namespace Whalebone.Agent
{
    /// <summary>标准回复中的情绪。只影响表达，不构成数值指令。</summary>
    public enum Emotion
    {
        Neutral, Suspicious, Happy, Angry, Sad, Afraid
    }

    /// <summary>AgentReply 的只读提议。只有完整通过契约检查的实例才可交给船员系统。</summary>
    public sealed class AgentReply
    {
        public string Speech { get; private set; }
        public Emotion Emotion { get; private set; }
        public int AffinityChange { get; private set; }
        public string Action { get; private set; }
        public bool IsValid { get; private set; }
        private string[] _args = Array.Empty<string>();
        public string[] ActionArgs => (string[])_args.Clone();

        private AgentReply() { }

        internal static AgentReply Template(string text) => new AgentReply
        {
            Speech = text, Action = "none", IsValid = !string.IsNullOrEmpty(text)
        };

        /// <summary>完整消费一个 JSON 对象。失败返回空的无效实例，不暴露半成品或修补模型提议。</summary>
        public static AgentReply FromJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return new AgentReply();
            try { return new Reader(json).Read(); }
            catch (FormatException) { return new AgentReply(); }
        }

        // Unity 与 .NET 使用同一套无第三方依赖的解析逻辑，只识别当前契约的有限结构。
        private sealed class Reader
        {
            private readonly string _text;
            private int _index;
            private char Current => _index < _text.Length ? _text[_index] : '\0';
            private bool Digit => Current >= '0' && Current <= '9';

            internal Reader(string text) { _text = text; }

            internal AgentReply Read()
            {
                var result = new AgentReply();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                Expect('{');
                do
                {
                    string key = ReadString();
                    if (!seen.Add(key)) throw new FormatException();
                    Expect(':');
                    SkipWhitespace();
                    switch (key)
                    {
                        case "speech": result.Speech = ReadString(); break;
                        case "emotion":
                            result.Emotion = ReadString() switch
                            {
                                "neutral" => Emotion.Neutral,
                                "suspicious" => Emotion.Suspicious,
                                "happy" => Emotion.Happy,
                                "angry" => Emotion.Angry,
                                "sad" => Emotion.Sad,
                                "afraid" => Emotion.Afraid,
                                _ => throw new FormatException()
                            };
                            break;
                        case "affinity_change": result.AffinityChange = ReadAffinity(); break;
                        case "action": result.Action = ReadString(); break;
                        case "action_args": result._args = ReadArgs(); break;
                        default: throw new FormatException();
                    }
                } while (Take(','));
                Expect('}');
                SkipWhitespace();
                if (_index != _text.Length || string.IsNullOrEmpty(result.Speech) || result.Action == null
                    || !seen.Contains("emotion") || !seen.Contains("affinity_change"))
                    throw new FormatException();
                result.IsValid = true;
                return result;
            }

            private string[] ReadArgs()
            {
                Expect('[');
                if (Take(']')) return Array.Empty<string>();
                var args = new List<string>();
                do { args.Add(ReadString()); } while (Take(','));
                Expect(']');
                return args.ToArray();
            }

            // Draft-07 的 integer 按数值判定。直接移动十进制小数点，避免浮点舍入和下溢。
            private int ReadAffinity()
            {
                bool negative = Current == '-';
                if (negative) _index++;
                if (!Digit) throw new FormatException();
                int first = _index;
                if (Current == '0') _index++;
                else while (Digit) _index++;
                int whole = _index - first;
                if (Current == '.')
                {
                    _index++;
                    if (!Digit) throw new FormatException();
                    while (Digit) _index++;
                }
                int end = _index;
                long exponent = 0;
                if (Current == 'e' || Current == 'E')
                {
                    _index++;
                    bool minus = Current == '-';
                    if (minus || Current == '+') _index++;
                    if (!Digit) throw new FormatException();
                    while (Digit)
                    {
                        // 指数大于整条输入长度后继续放大不可能改变判定，避免整数溢出。
                        if (exponent <= _text.Length) exponent = exponent * 10 + Current - '0';
                        _index++;
                    }
                    if (minus) exponent = -exponent;
                }
                long place = whole + exponent;
                int value = 0;
                for (int i = first; i < end; i++)
                {
                    if (_text[i] == '.') continue;
                    place--;
                    int digit = _text[i] - '0';
                    if (digit == 0) continue;
                    if (place < 0 || place > 1) throw new FormatException();
                    value += place == 1 ? digit * 10 : digit;
                }
                if (value > 10) throw new FormatException();
                return negative ? -value : value;
            }

            private string ReadString()
            {
                Expect('"');
                var text = new StringBuilder();
                while (Current != '"')
                {
                    char c = Current;
                    if (c < ' ') throw new FormatException();
                    _index++;
                    if (c == '\\')
                    {
                        if (_index >= _text.Length) throw new FormatException();
                        c = _text[_index++] switch
                        {
                            '"' => '"', '\\' => '\\', '/' => '/',
                            'b' => '\b', 'f' => '\f', 'n' => '\n', 'r' => '\r', 't' => '\t',
                            'u' => ReadHex(),
                            _ => throw new FormatException()
                        };
                    }
                    bool needsLow = text.Length > 0 && char.IsHighSurrogate(text[text.Length - 1]);
                    if (needsLow != char.IsLowSurrogate(c)) throw new FormatException();
                    text.Append(c);
                }
                if (text.Length > 0 && char.IsHighSurrogate(text[text.Length - 1])) throw new FormatException();
                _index++;
                return text.ToString();
            }

            private char ReadHex()
            {
                int number = 0;
                for (int i = 0; i < 4; i++)
                {
                    char c = Current;
                    int digit = Digit ? c - '0' :
                        c >= 'a' && c <= 'f' ? c - 'a' + 10 :
                        c >= 'A' && c <= 'F' ? c - 'A' + 10 : throw new FormatException();
                    number = number * 16 + digit;
                    _index++;
                }
                return (char)number;
            }

            private void SkipWhitespace()
            {
                while (Current == ' ' || Current == '\n' || Current == '\t' || Current == '\r') _index++;
            }

            private bool Take(char expected)
            {
                SkipWhitespace();
                if (Current != expected) return false;
                _index++;
                return true;
            }

            private void Expect(char expected)
            {
                if (!Take(expected)) throw new FormatException();
            }
        }
    }
}
