using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PenVirtual
{
    /// <summary>JSON mínimo (objeto/lista/texto/número/booleano/null) para falar com o site.</summary>
    public static class JsonMini
    {
        public static string Serializar(Dictionary<string, object> d)
        {
            var sb = new StringBuilder("{");
            bool p = true;
            foreach (var kv in d)
            {
                if (!p) sb.Append(',');
                p = false;
                sb.Append(Txt(kv.Key)).Append(':');
                var v = kv.Value;
                if (v == null) sb.Append("null");
                else if (v is bool) sb.Append((bool)v ? "true" : "false");
                else if (v is int || v is long || v is double) sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                else sb.Append(Txt(v.ToString()));
            }
            return sb.Append('}').ToString();
        }

        static string Txt(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        public static object Ler(string s) { int i = 0; var v = Valor(s, ref i); return v; }

        static void Pula(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Valor(string s, ref int i)
        {
            Pula(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON vazio");
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>();
                i++; Pula(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Pula(s, ref i);
                    string k = (string)Valor(s, ref i);
                    Pula(s, ref i); if (s[i] != ':') throw new FormatException(":"); i++;
                    d[k] = Valor(s, ref i);
                    Pula(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return d; }
                    throw new FormatException("objeto");
                }
            }
            if (c == '[')
            {
                var l = new List<object>();
                i++; Pula(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Valor(s, ref i));
                    Pula(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return l; }
                    throw new FormatException("lista");
                }
            }
            if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (s[i] != '"')
                {
                    if (s[i] == '\\')
                    {
                        i++;
                        char e = s[i];
                        if (e == 'u') { sb.Append((char)int.Parse(s.Substring(i + 1, 4), NumberStyles.HexNumber)); i += 4; }
                        else sb.Append(e == 'n' ? '\n' : e == 't' ? '\t' : e == 'r' ? '\r' : e == 'b' ? '\b' : e == 'f' ? '\f' : e);
                    }
                    else sb.Append(s[i]);
                    i++;
                }
                i++;
                return sb.ToString();
            }
            if (s.Substring(i).StartsWith("true")) { i += 4; return true; }
            if (s.Substring(i).StartsWith("false")) { i += 5; return false; }
            if (s.Substring(i).StartsWith("null")) { i += 4; return null; }
            int ini = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == ini) throw new FormatException("valor");
            return double.Parse(s.Substring(ini, i - ini), CultureInfo.InvariantCulture);
        }
    }
}
