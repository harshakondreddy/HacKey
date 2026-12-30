using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HacKey.Core
{
    /// <summary>Just enough JSON for the settings file and the releases feed; no library to ship.</summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            int at = 0;
            var value = Value(text, ref at, 0);
            Space(text, ref at);
            if (at != text.Length) throw new FormatException("trailing characters");
            return value;
        }

        private static void Space(string s, ref int at) { while (at < s.Length && (char.IsWhiteSpace(s[at]) || s[at] == '\uFEFF')) at++; }

        private static char Peek(string s, ref int at)
        {
            Space(s, ref at);
            if (at >= s.Length) throw new FormatException("unexpected end");
            return s[at];
        }

        private static void Expect(string s, ref int at, char c)
        {
            if (Peek(s, ref at) != c) throw new FormatException("expected " + c);
            at++;
        }

        private static object Value(string s, ref int at, int depth)
        {
            if (depth > 40) throw new FormatException("too deep");
            char c = Peek(s, ref at);
            if (c == '{')
            {
                at++;
                var map = new Dictionary<string, object>();
                if (Peek(s, ref at) == '}') { at++; return map; }
                while (true)
                {
                    if (Peek(s, ref at) != '"') throw new FormatException("expected a name");
                    var key = String(s, ref at);
                    Expect(s, ref at, ':');
                    map[key] = Value(s, ref at, depth + 1);
                    if (Peek(s, ref at) == ',') { at++; continue; }
                    Expect(s, ref at, '}');
                    return map;
                }
            }
            if (c == '[')
            {
                at++;
                var list = new List<object>();
                if (Peek(s, ref at) == ']') { at++; return list; }
                while (true)
                {
                    list.Add(Value(s, ref at, depth + 1));
                    if (Peek(s, ref at) == ',') { at++; continue; }
                    Expect(s, ref at, ']');
                    return list;
                }
            }
            if (c == '"') return String(s, ref at);
            foreach (var word in new[] { "true", "false", "null" })
                if (string.CompareOrdinal(s, at, word, 0, word.Length) == 0)
                {
                    at += word.Length;
                    return word == "null" ? null : (object)(word == "true");
                }
            int start = at;
            while (at < s.Length && "+-0123456789.eE".IndexOf(s[at]) >= 0) at++;
            double number;
            if (!double.TryParse(s.Substring(start, at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                throw new FormatException("unexpected character");
            return number;
        }

        private static string String(string s, ref int at)
        {
            var text = new StringBuilder();
            at++;
            while (true)
            {
                if (at >= s.Length) throw new FormatException("unterminated string");
                char c = s[at++];
                if (c == '"') return text.ToString();
                if (c != '\\') { text.Append(c); continue; }
                if (at >= s.Length) throw new FormatException("bad escape");
                char e = s[at++];
                switch (e)
                {
                    case 'n': text.Append('\n'); break;
                    case 't': text.Append('\t'); break;
                    case 'r': text.Append('\r'); break;
                    case 'b': text.Append('\b'); break;
                    case 'f': text.Append('\f'); break;
                    case 'u':
                        if (at + 4 > s.Length) throw new FormatException("bad escape");
                        int code;
                        if (!int.TryParse(s.Substring(at, 4), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out code))
                            throw new FormatException("bad escape");
                        text.Append((char)code);
                        at += 4;
                        break;
                    default: text.Append(e); break;
                }
            }
        }

        public static string Write(object value)
        {
            var text = new StringBuilder();
            Write(value, text, "");
            return text.ToString();
        }

        private static void Write(object value, StringBuilder text, string indent)
        {
            var inner = indent + "  ";
            if (value == null) text.Append("null");
            else if (value is bool) text.Append((bool)value ? "true" : "false");
            else if (value is string) Quote((string)value, text);
            else if (value is IDictionary<string, object>)
            {
                var map = (IDictionary<string, object>)value;
                if (map.Count == 0) { text.Append("{}"); return; }
                text.Append("{\n");
                var keys = map.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
                for (int i = 0; i < keys.Count; i++)
                {
                    text.Append(inner);
                    Quote(keys[i], text);
                    text.Append(": ");
                    Write(map[keys[i]], text, inner);
                    text.Append(i < keys.Count - 1 ? ",\n" : "\n");
                }
                text.Append(indent).Append('}');
            }
            else if (value is System.Collections.IEnumerable)
            {
                var list = ((System.Collections.IEnumerable)value).Cast<object>().ToList();
                text.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) text.Append(", ");
                    Write(list[i], text, inner);
                }
                text.Append(']');
            }
            else text.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        private static void Quote(string s, StringBuilder text)
        {
            text.Append('"');
            foreach (var c in s)
            {
                if (c == '"' || c == '\\') text.Append('\\').Append(c);
                else if (c < ' ') text.Append("\\u").Append(((int)c).ToString("x4"));
                else text.Append(c);
            }
            text.Append('"');
        }
    }
}
