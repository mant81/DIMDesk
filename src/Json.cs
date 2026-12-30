using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;

namespace DIMDesk
{
	/// <summary>응답에 넣지 않는 속성</summary>
	[AttributeUsage(AttributeTargets.Property)]
	class HiddenAttribute : Attribute { }

	/// <summary>
	/// 객체는 Dictionary(넣은 순서 유지), 배열은 List, 값은 string, long, double, bool, null 로 읽는다.
	/// 보드를 원래 순서와 값 그대로 다시 써야 해서 직접 만든다
	/// </summary>
	static class Json
	{
		const int MaxDepth = 200;

		public static object Parse(string text)
		{
			int at = 0;
			object value = Value(text, ref at, 0);
			Space(text, ref at);
			if (at != text.Length) throw new FormatException("JSON 뒤에 글자가 남았습니다");
			return value;
		}

		static void Space(string s, ref int at)
		{
			while (at < s.Length && (s[at] == ' ' || s[at] == '\t' || s[at] == '\r' || s[at] == '\n')) at++;
		}

		static char Peek(string s, ref int at)
		{
			Space(s, ref at);
			if (at >= s.Length) throw new FormatException("JSON 이 중간에 끝났습니다");
			return s[at];
		}

		static object Value(string s, ref int at, int depth)
		{
			if (depth > MaxDepth) throw new FormatException("JSON 이 너무 깊습니다");
			char c = Peek(s, ref at);
			if (c == '{')
			{
				var map = new Dictionary<string, object>();
				at++;
				if (Peek(s, ref at) == '}') { at++; return map; }
				for (;;)
				{
					if (Peek(s, ref at) != '"') throw new FormatException("JSON 이름이 없습니다");
					string name = Text(s, ref at);
					Expect(s, ref at, ':');
					map[name] = Value(s, ref at, depth + 1);
					if (Peek(s, ref at) == ',') { at++; continue; }
					Expect(s, ref at, '}');
					return map;
				}
			}
			if (c == '[')
			{
				var list = new List<object>();
				at++;
				if (Peek(s, ref at) == ']') { at++; return list; }
				for (;;)
				{
					list.Add(Value(s, ref at, depth + 1));
					if (Peek(s, ref at) == ',') { at++; continue; }
					Expect(s, ref at, ']');
					return list;
				}
			}
			if (c == '"') return Text(s, ref at);
			if (Word(s, ref at, "true")) return true;
			if (Word(s, ref at, "false")) return false;
			if (Word(s, ref at, "null")) return null;
			return Number(s, ref at);
		}

		static void Expect(string s, ref int at, char c)
		{
			if (Peek(s, ref at) != c) throw new FormatException("JSON 에 " + c + " 가 없습니다");
			at++;
		}

		static bool Word(string s, ref int at, string word)
		{
			if (string.CompareOrdinal(s, at, word, 0, word.Length) != 0) return false;
			at += word.Length;
			return true;
		}

		static object Number(string s, ref int at)
		{
			int from = at;
			while (at < s.Length && (s[at] >= '0' && s[at] <= '9' || "+-.eE".IndexOf(s[at]) >= 0)) at++;
			string text = s.Substring(from, at - from);
			long whole;
			if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out whole)) return whole;
			double real;
			if (text.Length == 0 || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out real) || double.IsInfinity(real)) throw new FormatException("JSON 숫자가 올바르지 않습니다");
			return real;
		}

		static string Text(string s, ref int at)
		{
			var text = new StringBuilder();
			for (at++; ; at++)
			{
				if (at >= s.Length) throw new FormatException("JSON 글자가 끝나지 않았습니다");
				char c = s[at];
				if (c == '"') { at++; return text.ToString(); }
				if (c < ' ') throw new FormatException("JSON 글자에 제어 문자가 있습니다");
				if (c != '\\') { text.Append(c); continue; }
				if (++at >= s.Length) throw new FormatException("JSON 글자가 끝나지 않았습니다");
				switch (s[at])
				{
					case 'n': text.Append('\n'); break;
					case 't': text.Append('\t'); break;
					case 'r': text.Append('\r'); break;
					case 'b': text.Append('\b'); break;
					case 'f': text.Append('\f'); break;
					case '"': case '\\': case '/': text.Append(s[at]); break;
					case 'u':
						ushort code;
						if (at + 4 >= s.Length || !ushort.TryParse(s.Substring(at + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code)) throw new FormatException("JSON 문자 번호가 올바르지 않습니다");
						text.Append((char)code);
						at += 4;
						break;
					default: throw new FormatException("JSON 에 모르는 표시가 있습니다");
				}
			}
		}

		public static string Write(object value)
		{
			var text = new StringBuilder();
			Write(text, value);
			return text.ToString();
		}

		static void Write(StringBuilder text, object value)
		{
			if (value == null) text.Append("null");
			else if (value is string) Quote(text, (string)value);
			else if (value is bool) text.Append((bool)value ? "true" : "false");
			else if (value is long || value is int) text.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
			else if (value is double) text.Append(Real((double)value));
			else if (value is DateTime) Quote(text, Clock.Text((DateTime)value));
			else if (value is Enum) Quote(text, value.ToString());
			else if (value is IDictionary)
			{
				char mark = '{';
				foreach (DictionaryEntry pair in (IDictionary)value)
				{
					text.Append(mark);
					Quote(text, Convert.ToString(pair.Key, CultureInfo.InvariantCulture));
					text.Append(':');
					Write(text, pair.Value);
					mark = ',';
				}
				text.Append(mark == '{' ? "{}" : "}");
			}
			else if (value is IEnumerable)
			{
				char mark = '[';
				foreach (object item in (IEnumerable)value)
				{
					text.Append(mark);
					Write(text, item);
					mark = ',';
				}
				text.Append(mark == '[' ? "[]" : "]");
			}
			else
			{
				char mark = '{';
				foreach (var property in Properties(value.GetType()))
				{
					text.Append(mark);
					Quote(text, char.ToLowerInvariant(property.Name[0]) + property.Name.Substring(1));
					text.Append(':');
					Write(text, property.GetValue(value, null));
					mark = ',';
				}
				text.Append(mark == '{' ? "{}" : "}");
			}
		}

		static readonly Dictionary<Type, PropertyInfo[]> Known = new Dictionary<Type, PropertyInfo[]>();

		static PropertyInfo[] Properties(Type type)
		{
			lock (Known)
			{
				PropertyInfo[] found;
				if (!Known.TryGetValue(type, out found))
				{
					Known[type] = found = type.GetProperties().Where(p => p.GetCustomAttributes(typeof(HiddenAttribute), false).Length == 0).ToArray();
				}
				return found;
			}
		}

		static string Real(double value)
		{
			string text = value.ToString("R", CultureInfo.InvariantCulture);
			return text.IndexOfAny(new[] { '.', 'E' }) < 0 ? text + ".0" : text;
		}

		static void Quote(StringBuilder text, string value)
		{
			text.Append('"');
			foreach (char c in value)
			{
				switch (c)
				{
					case '"': text.Append("\\\""); break;
					case '\\': text.Append("\\\\"); break;
					case '\n': text.Append("\\n"); break;
					case '\r': text.Append("\\r"); break;
					case '\t': text.Append("\\t"); break;
					default:
						if (c < ' ' || c == '\u2028' || c == '\u2029' || char.IsSurrogate(c) && !Paired(value, c)) text.Append("\\u").Append(((int)c).ToString("x4"));
						else text.Append(c);
						break;
				}
			}
			text.Append('"');
		}

		/// <summary>짝이 없는 글자가 하나라도 있으면 그 값의 이모지는 모두 번호로 적는다</summary>
		static bool Paired(string value, char c)
		{
			for (int i = 0; i < value.Length; i++)
			{
				if (!char.IsSurrogate(value[i])) continue;
				if (i + 1 < value.Length && char.IsSurrogatePair(value[i], value[i + 1])) i++;
				else return false;
			}
			return true;
		}

		/// <summary>없으면 null</summary>
		public static object Get(object node, string name)
		{
			var map = node as Dictionary<string, object>;
			object value;
			return map != null && map.TryGetValue(name, out value) ? value : null;
		}

		public static List<object> Items(object node)
		{
			return node as List<object> ?? new List<object>();
		}

		/// <summary>글자로 바꾼 값. 없거나 객체이면 빈 글자</summary>
		public static string Str(object node)
		{
			if (node is string) return (string)node;
			if (node is bool) return (bool)node ? "true" : "false";
			if (node is double) return Real((double)node);
			return node is long ? ((long)node).ToString(CultureInfo.InvariantCulture) : "";
		}

		public static string Str(object node, string name)
		{
			return Str(Get(node, name));
		}

		public static int Int(object node, string name)
		{
			object value = Get(node, name);
			if (value is long) return (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, (long)value));
			return value is double ? (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, (double)value)) : 0;
		}
	}
}
