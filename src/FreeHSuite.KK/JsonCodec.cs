using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace KK_FreeHStudioSuite
{
    /// <summary>
    /// Small reflection-based JSON codec for the suite's preset/state DTOs. Unity 5.6's JsonUtility
    /// round-tripped nested reference types as defaults in this plugin (losing lights, colors etc.),
    /// so presets are written/read by this codec instead.
    /// </summary>
    internal static class JsonCodec
    {
        public static T Clone<T>(T value) where T : class
        {
            return FromJson<T>(ToJson(value, false));
        }

        public static string ToJson(object value, bool pretty)
        {
            StringBuilder sb = new StringBuilder();
            Write(value, sb, pretty, 0);
            if (pretty) sb.Append('\n');
            return sb.ToString();
        }

        private static void NewLine(StringBuilder sb, bool pretty, int level)
        {
            if (!pretty) return;
            sb.Append('\n');
            sb.Append(' ', level * 2);
        }

        private static void WriteString(string s, StringBuilder sb)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private static void Write(object value, StringBuilder sb, bool pretty, int level)
        {
            if (value == null) { sb.Append("null"); return; }
            string s = value as string;
            if (s != null) { WriteString(s, sb); return; }
            if (value is bool) { sb.Append((bool)value ? "true" : "false"); return; }
            if (value is int || value is long || value is short || value is byte)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture)); return;
            }
            if (value is float) { sb.Append(((float)value).ToString("R", CultureInfo.InvariantCulture)); return; }
            if (value is double) { sb.Append(((double)value).ToString("R", CultureInfo.InvariantCulture)); return; }
            if (value is decimal) { sb.Append(((decimal)value).ToString(CultureInfo.InvariantCulture)); return; }
            if (value is Enum) { WriteString(value.ToString(), sb); return; }
            IList list = value as IList;
            if (list != null)
            {
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    NewLine(sb, pretty, level + 1);
                    Write(list[i], sb, pretty, level + 1);
                }
                if (list.Count > 0) NewLine(sb, pretty, level);
                sb.Append(']');
                return;
            }
            FieldInfo[] fields = value.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance);
            sb.Append('{');
            for (int i = 0; i < fields.Length; i++)
            {
                if (i > 0) sb.Append(',');
                NewLine(sb, pretty, level + 1);
                WriteString(fields[i].Name, sb);
                sb.Append(pretty ? ": " : ":");
                Write(fields[i].GetValue(value), sb, pretty, level + 1);
            }
            if (fields.Length > 0) NewLine(sb, pretty, level);
            sb.Append('}');
        }

        public static T FromJson<T>(string json)
        {
            int i = 0;
            object raw = ParseValue(json, ref i);
            return (T)Read(typeof(T), raw);
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static string ParseString(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("JSON string expected at " + i);
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char esc = s[i++];
                switch (esc)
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
                        if (i + 4 > s.Length) throw new FormatException("Bad JSON unicode escape");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new FormatException("Unknown JSON escape: " + esc);
                }
            }
            throw new FormatException("Unterminated JSON string");
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
            char c = s[i];
            if (c == '"') return ParseString(s, ref i);
            if (c == '{')
            {
                Dictionary<string, object> dict = new Dictionary<string, object>();
                i++;
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return dict; }
                while (true)
                {
                    SkipWs(s, ref i);
                    string key = ParseString(s, ref i);
                    SkipWs(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("':' expected in JSON object");
                    i++;
                    dict[key] = ParseValue(s, ref i);
                    SkipWs(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return dict; }
                    throw new FormatException("',' or '}' expected in JSON object");
                }
            }
            if (c == '[')
            {
                List<object> list = new List<object>();
                i++;
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return list; }
                while (true)
                {
                    list.Add(ParseValue(s, ref i));
                    SkipWs(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return list; }
                    throw new FormatException("',' or ']' expected in JSON array");
                }
            }
            if (c == 't' && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (c == 'f' && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (c == 'n' && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "0123456789+-.eE".IndexOf(s[i]) >= 0) i++;
            if (i == start) throw new FormatException("Unexpected JSON token at " + start);
            double d;
            if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw new FormatException("Bad JSON number at " + start);
            return d;
        }

        private static object Read(Type type, object raw)
        {
            if (raw == null) return null;
            if (type == typeof(string)) return raw as string;
            if (type == typeof(bool)) return raw is bool && (bool)raw;
            if (type == typeof(int)) return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
            if (type == typeof(long)) return Convert.ToInt64(raw, CultureInfo.InvariantCulture);
            if (type == typeof(float)) return Convert.ToSingle(raw, CultureInfo.InvariantCulture);
            if (type == typeof(double)) return Convert.ToDouble(raw, CultureInfo.InvariantCulture);
            if (type.IsEnum) return Enum.Parse(type, (string)raw);
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                Type elem = type.GetGenericArguments()[0];
                IList list = (IList)Activator.CreateInstance(type);
                IList src = raw as IList;
                if (src != null)
                    foreach (object item in src) list.Add(Read(elem, item));
                return list;
            }
            Dictionary<string, object> dict = raw as Dictionary<string, object>;
            if (dict != null && type.IsClass)
            {
                object result = Activator.CreateInstance(type);
                foreach (FieldInfo f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    object val;
                    if (dict.TryGetValue(f.Name, out val)) f.SetValue(result, Read(f.FieldType, val));
                }
                return result;
            }
            throw new FormatException("Unsupported JSON target type: " + type.FullName);
        }
    }
}
