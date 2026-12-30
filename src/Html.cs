using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DIMDesk
{
	/// <summary>요소, 글자, 또는 script 안의 자료</summary>
	class Node
	{
		static readonly HashSet<string> Blocks = Html.Set("html head body noscript style script meta link title section nav aside hgroup header footer p h1 h2 h3 h4 h5 h6 ul ol pre div blockquote hr address figure figcaption form fieldset ins del dl dt dd li table caption thead tfoot tbody colgroup col tr th td video audio canvas details menu template article main center dir");

		/// <summary>글자이면 null</summary>
		public string Name;
		public string Value;
		/// <summary>화면에 보이지 않는 글자(script, style)</summary>
		public bool Data;
		public Node Parent;
		public readonly List<Node> Children = new List<Node>();
		/// <summary>값이 없는 속성은 null 이다</summary>
		public readonly List<KeyValuePair<string, string>> Attributes = new List<KeyValuePair<string, string>>();

		public Node(string name) { Name = name; }

		public static Node Text(string value) { return new Node(null) { Value = value }; }

		public bool IsBlock { get { return Name != null && Blocks.Contains(Name); } }

		public bool Has(string name) { return Attributes.Any(a => a.Key == name); }

		public string this[string name]
		{
			get { return Attributes.Where(a => a.Key == name).Select(a => a.Value).FirstOrDefault() ?? ""; }
			set
			{
				int at = Attributes.FindIndex(a => a.Key == name);
				var next = new KeyValuePair<string, string>(name, value);
				if (at < 0) Attributes.Add(next);
				else Attributes[at] = next;
			}
		}

		public Node Set(string name, string value) { this[name] = value; return this; }

		public Node Unset(string name) { Attributes.RemoveAll(a => a.Key == name); return this; }

		public Node Add(Node child) { return Insert(Children.Count, child); }

		public Node Add(string name) { return Add(new Node(name)); }

		public Node AddText(string text) { Add(Text(text)); return this; }

		public Node Insert(int at, Node child)
		{
			child.Remove();
			child.Parent = this;
			Children.Insert(at, child);
			return child;
		}

		public void Remove()
		{
			if (Parent != null) Parent.Children.Remove(this);
			Parent = null;
		}

		/// <summary>문서에 나오는 순서의 하위 요소</summary>
		public IEnumerable<Node> All()
		{
			var stack = new Stack<Node>(Enumerable.Reverse(Children));
			while (stack.Count > 0)
			{
				var node = stack.Pop();
				if (node.Name == null) continue;
				yield return node;
				for (int i = node.Children.Count - 1; i >= 0; i--) stack.Push(node.Children[i]);
			}
		}

		public List<Node> Find(params string[] names) { return All().Where(n => names.Contains(n.Name)).ToList(); }

		public bool HasClass(string name) { return this["class"].Split(' ', '\t', '\n').Contains(name, StringComparer.OrdinalIgnoreCase); }

		public Node Clone()
		{
			var copy = new Node(Name) { Value = Value, Data = Data };
			copy.Attributes.AddRange(Attributes);
			foreach (var child in Children) copy.Add(child.Clone());
			return copy;
		}

		/// <summary>공백을 정리한 글자. 블록 사이는 한 칸 띈다</summary>
		public string InnerText()
		{
			var text = new StringBuilder();
			Collect(text, false);
			return text.ToString().Trim();
		}

		static void Gap(StringBuilder text)
		{
			if (text.Length > 0 && text[text.Length - 1] != ' ') text.Append(' ');
		}

		void Collect(StringBuilder text, bool pre)
		{
			foreach (var child in Children)
			{
				if (child.Name == null)
				{
					if (child.Data) continue;
					if (pre) { text.Append(child.Value); continue; }
					foreach (char c in child.Value)
					{
						if (c == ' ' || c >= '\t' && c <= '\r' && c != '\v' || c == '\u00a0')
						{
							if (text.Length == 0 || text[text.Length - 1] != ' ') text.Append(' ');
						}
						else if (c != '\u200b' && c != '\u00ad') text.Append(c);
					}
					continue;
				}
				if (child.IsBlock || child.Name == "br") Gap(text);
				child.Collect(text, pre || child.Name == "pre");
				if (child.IsBlock) Gap(text);
			}
		}

		public string InnerHtml()
		{
			var text = new StringBuilder();
			foreach (var child in Children) child.Write(text);
			return text.ToString();
		}

		public string OuterHtml()
		{
			var text = new StringBuilder();
			Write(text);
			return text.ToString();
		}

		void Write(StringBuilder text)
		{
			if (Name == null)
			{
				if (Data) text.Append(Value);
				else Html.Escape(text, Value, false);
				return;
			}
			text.Append('<').Append(Name);
			foreach (var a in Attributes)
			{
				text.Append(' ').Append(a.Key);
				if (a.Value == null) continue;
				text.Append("=\"");
				Html.Escape(text, a.Value, true);
				text.Append('"');
			}
			text.Append('>');
			if (Html.Void.Contains(Name)) return;
			foreach (var child in Children) child.Write(text);
			text.Append("</").Append(Name).Append('>');
		}
	}

	/// <summary>HTML5 의 나무 만들기 규칙 가운데 본문에 필요한 것: 저절로 닫히는 태그, 표 안의 글, 겹친 서식</summary>
	class Html
	{
		public static HashSet<string> Set(string names) { return new HashSet<string>(names.Split(' ')); }

		public static readonly HashSet<string> Void = Set("area base br col embed hr img input link meta param source track wbr");
		static readonly HashSet<string> Raw = Set("script style xmp iframe noembed noframes");
		static readonly HashSet<string> Formatting = Set("a b big code em font i nobr s small strike strong tt u");
		static readonly HashSet<string> Special = Set("address area article aside base blockquote body br button caption center col colgroup dd details dir div dl dt embed fieldset figcaption figure footer form frame frameset h1 h2 h3 h4 h5 h6 head header hgroup hr html iframe img input li link listing main menu meta nav noembed noframes noscript object ol p param plaintext pre script section select source style summary table tbody td template textarea tfoot th thead title tr track ul wbr");
		static readonly HashSet<string> ClosesP = Set("address article aside blockquote center details dialog dir div dl fieldset figcaption figure footer form header hgroup hr h1 h2 h3 h4 h5 h6 li dd dt main menu nav ol p pre listing section summary table ul");
		static readonly HashSet<string> TableParts = Set("caption col colgroup tbody td tfoot th thead tr");
		static readonly HashSet<string> Scope = Set("html table td th caption object template");
		static readonly HashSet<string> Head = Set("meta title link style script base");
		/// <summary>이보다 깊은 요소는 같은 깊이에 늘어놓는다. 재귀가 스택을 넘지 않게 한다</summary>
		const int MaxDepth = 512;
		static readonly Regex Heading = new Regex("^h[1-6]$");

		readonly Node document = new Node("html"), head = new Node("head"), body = new Node("body");
		readonly List<Node> open = new List<Node>();
		/// <summary>닫히지 않은 서식. null 은 셀의 경계</summary>
		readonly List<Node> active = new List<Node>();
		bool inBody;

		Html(bool fragment)
		{
			document.Add(head);
			document.Add(body);
			open.Add(document);
			open.Add(body);
			inBody = fragment;
		}

		/// <summary>본문 조각을 담은 body</summary>
		public static Node Fragment(string html)
		{
			var parser = new Html(true);
			parser.Run(html ?? "");
			return parser.body;
		}

		/// <summary>html 요소. 첫 자식이 head, 다음이 body 다</summary>
		public static Node Document(string html)
		{
			var parser = new Html(false);
			parser.Run(html ?? "");
			return parser.document;
		}

		public static Node Shell(string title)
		{
			var doc = Document("");
			doc.Children[0].Add("meta").Set("charset", "utf-8");
			doc.Children[0].Add("title").AddText(title);
			return doc;
		}

		public static string Title(Node document)
		{
			var title = document.Children[0].Find("title").FirstOrDefault();
			return title == null ? "" : title.InnerText();
		}

		public static void Escape(StringBuilder text, string value, bool attribute)
		{
			foreach (char c in value)
			{
				switch (c)
				{
					case '&': text.Append("&amp;"); break;
					case '<': text.Append("&lt;"); break;
					case '>': text.Append("&gt;"); break;
					case '\u00a0': text.Append("&nbsp;"); break;
					case '"': text.Append(attribute ? "&quot;" : "\""); break;
					default: text.Append(c); break;
				}
			}
		}

		public static string Escape(string value)
		{
			var text = new StringBuilder();
			Escape(text, value, true);
			return text.ToString();
		}

		// ---- 태그 읽기 ----

		static bool Letter(char c) { return c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z'; }

		static bool Blank(char c) { return c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == '\f'; }

		void Run(string s)
		{
			s = s.Replace("\0", "");
			int at = 0, from = 0;
			while (at < s.Length)
			{
				if (s[at] != '<' || at + 1 >= s.Length) { at++; continue; }
				char next = s[at + 1];
				if (Letter(next) || next == '/' && at + 2 < s.Length && Letter(s[at + 2]))
				{
					Text(Decode(s.Substring(from, at - from)));
					int end = Tag(s, at);
					if (end < 0) return;
					at = from = end;
				}
				else if (next == '!' || next == '?' || next == '/' && at + 2 < s.Length)
				{
					Text(Decode(s.Substring(from, at - from)));
					int end;
					if (string.CompareOrdinal(s, at, "<!--", 0, 4) == 0)
					{
						bool empty = string.CompareOrdinal(s, at + 4, ">", 0, 1) == 0 || string.CompareOrdinal(s, at + 4, "->", 0, 2) == 0;
						end = empty ? s.IndexOf('>', at) : s.IndexOf("-->", at + 4, StringComparison.Ordinal);
						at = end < 0 ? s.Length : end + (empty ? 1 : 3);
					}
					else
					{
						end = s.IndexOf('>', at);
						at = end < 0 ? s.Length : end + 1;
					}
					from = at;
				}
				else at++;
			}
			if (from < s.Length) Text(Decode(s.Substring(from)));
		}

		/// <summary>태그 다음 자리. 태그가 끝나지 않으면 -1</summary>
		int Tag(string s, int at)
		{
			bool closing = s[at + 1] == '/';
			int from = at += closing ? 2 : 1;
			while (at < s.Length && !Blank(s[at]) && s[at] != '/' && s[at] != '>') at++;
			var tag = new Node(s.Substring(from, at - from).ToLowerInvariant());
			for (;;)
			{
				while (at < s.Length && (Blank(s[at]) || s[at] == '/')) at++;
				if (at >= s.Length) return -1;
				if (s[at] == '>') { at++; break; }
				from = at++;
				while (at < s.Length && !Blank(s[at]) && s[at] != '/' && s[at] != '>' && s[at] != '=') at++;
				string name = s.Substring(from, at - from).ToLowerInvariant(), value = null;
				int mark = at;
				while (mark < s.Length && Blank(s[mark])) mark++;
				if (mark < s.Length && s[mark] == '=')
				{
					at = mark + 1;
					while (at < s.Length && Blank(s[at])) at++;
					if (at >= s.Length) return -1;
					if (s[at] == '"' || s[at] == '\'')
					{
						int end = s.IndexOf(s[at], at + 1);
						if (end < 0) return -1;
						value = s.Substring(at + 1, end - at - 1);
						at = end + 1;
					}
					else
					{
						from = at;
						while (at < s.Length && !Blank(s[at]) && s[at] != '>') at++;
						value = s.Substring(from, at - from);
					}
					value = Decode(value);
				}
				if (!tag.Has(name)) tag[name] = value;
			}
			if (closing) { End(tag.Name); return at; }
			if (Raw.Contains(tag.Name) || tag.Name == "title" || tag.Name == "textarea")
			{
				var close = new Regex("</" + tag.Name + "(?=[\\s/>])", RegexOptions.IgnoreCase).Match(s, at);
				string inside = close.Success ? s.Substring(at, close.Index - at) : s.Substring(at);
				bool data = Raw.Contains(tag.Name);
				if (inside.Length > 0) tag.Add(new Node(null) { Value = data ? inside : Decode(inside), Data = data });
				Start(tag);
				if (open[open.Count - 1] == tag) open.RemoveAt(open.Count - 1);
				if (!close.Success) return s.Length;
				int end = s.IndexOf('>', close.Index);
				return end < 0 ? s.Length : end + 1;
			}
			Start(tag);
			// pre 바로 뒤의 줄바꿈은 내용이 아니다
			if (tag.Name == "pre" && at < s.Length && s[at] == '\n') at++;
			return at;
		}

		static readonly Regex Reference = new Regex("&(#[xX]?[0-9a-fA-F]+;?|[A-Za-z][A-Za-z0-9]*;|(?:amp|lt|gt|quot|nbsp|copy|reg)(?![A-Za-z0-9=]))");

		public static string Decode(string text)
		{
			if (text.IndexOf('&') < 0) return text;
			return Reference.Replace(text, m =>
			{
				string name = m.Groups[1].Value.TrimEnd(';');
				if (name[0] != '#')
				{
					string all = "&" + name + ";", found = name == "apos" ? "'" : WebUtility.HtmlDecode(all);
					return found == all ? m.Value : found;
				}
				bool hex = name.Length > 1 && (name[1] == 'x' || name[1] == 'X');
				int code;
				try { code = hex ? Convert.ToInt32(name.Substring(2), 16) : int.Parse(name.Substring(1)); }
				catch (OverflowException) { return "\uFFFD"; }
				catch (FormatException) { return m.Value; }
				catch (ArgumentException) { return m.Value; }
				if (code >= 0x80 && code <= 0x9F) return Encoding.GetEncoding(1252).GetString(new[] { (byte)code });
				return code <= 0 || code > 0x10FFFF || code >= 0xD800 && code <= 0xDFFF ? "\uFFFD" : char.ConvertFromUtf32(code);
			});
		}

		// ---- 나무 만들기 ----

		Node Current { get { return open[open.Count - 1]; } }

		bool InTable { get { return Current.Name == "table" || Current.Name == "tbody" || Current.Name == "thead" || Current.Name == "tfoot" || Current.Name == "tr"; } }

		/// <summary>표 안이고 셀 안은 아닌지</summary>
		bool InTableMode
		{
			get
			{
				var near = open.LastOrDefault(n => n.Name == "table" || n.Name == "td" || n.Name == "th" || n.Name == "caption");
				return near != null && near.Name == "table";
			}
		}

		void Text(string text)
		{
			if (text.Length == 0) return;
			bool blank = text.All(Blank);
			if (!inBody)
			{
				if (blank) return;
				inBody = true;
			}
			if (blank && (InTable || Current.Name == "colgroup")) { Append(Current, Current.Children.Count, text); return; }
			if (Current.Name == "colgroup") open.RemoveAt(open.Count - 1);
			Reopen();
			// 표 안에 바로 쓴 글은 DIMPage(jsoup)처럼 그 자리에 둔다
			Append(Current, Current.Children.Count, text);
		}

		static void Append(Node parent, int at, string text)
		{
			if (at > 0 && parent.Children[at - 1].Name == null && !parent.Children[at - 1].Data) parent.Children[at - 1].Value += text;
			else parent.Insert(at, Node.Text(text));
		}

		/// <summary>표 안에 바로 둘 수 없는 것은 표 앞에 놓는다</summary>
		int Place(out Node parent)
		{
			if (InTable)
			{
				var table = open.Last(n => n.Name == "table");
				if (table.Parent != null)
				{
					parent = table.Parent;
					return parent.Children.IndexOf(table);
				}
			}
			parent = Current;
			return parent.Children.Count;
		}

		void Push(Node tag)
		{
			Node parent;
			int at = Place(out parent);
			parent.Insert(at, tag);
			if (!Void.Contains(tag.Name) && open.Count < MaxDepth) open.Add(tag);
		}

		/// <summary>표의 부품은 지금 자리에 그대로 놓는다</summary>
		void PushPart(Node tag)
		{
			Current.Add(tag);
			if (!Void.Contains(tag.Name) && open.Count < MaxDepth) open.Add(tag);
		}

		/// <summary>경계를 넘지 않고 열린 요소가 있는지</summary>
		bool InScope(string name, params string[] more)
		{
			for (int i = open.Count - 1; i >= 0; i--)
			{
				if (open[i].Name == name) return true;
				if (Scope.Contains(open[i].Name) || more.Contains(open[i].Name)) return false;
			}
			return false;
		}

		void PopTo(string name)
		{
			while (open.Count > 2)
			{
				string top = Current.Name;
				open.RemoveAt(open.Count - 1);
				if (top == name) return;
			}
		}

		/// <summary>표에서 이 이름들 가운데 하나가 맨 위에 올 때까지 닫는다</summary>
		void ClearTo(params string[] names)
		{
			while (open.Count > 2 && !names.Contains(Current.Name))
			{
				if (Current.Name == "td" || Current.Name == "th" || Current.Name == "caption") ClearMark();
				open.RemoveAt(open.Count - 1);
			}
		}

		void ClearMark()
		{
			int mark = active.LastIndexOf(null);
			if (mark >= 0) active.RemoveRange(mark, active.Count - mark);
			else active.Clear();
		}

		/// <summary>앞 문단에서 닫히지 않은 서식을 이어서 연다</summary>
		void Reopen()
		{
			int from = active.Count;
			while (from > 0 && active[from - 1] != null && !open.Contains(active[from - 1])) from--;
			for (int i = from; i < active.Count; i++)
			{
				var copy = Empty(active[i]);
				Push(copy);
				active[i] = copy;
			}
		}

		static Node Empty(Node node)
		{
			var copy = new Node(node.Name);
			copy.Attributes.AddRange(node.Attributes);
			return copy;
		}

		bool TableOpen { get { return open.Any(n => n.Name == "table"); } }

		void Start(Node tag)
		{
			string name = tag.Name;
			if (name == "html" || name == "head") return;
			if (name == "body") { inBody = true; return; }
			if (!inBody)
			{
				if (Head.Contains(name)) { head.Add(tag); return; }
				inBody = true;
			}
			if (TableParts.Contains(name)) { StartPart(tag); return; }
			if (Current.Name == "colgroup") open.RemoveAt(open.Count - 1);
			if (Head.Contains(name))
			{
				if (InTable && Raw.Contains(name)) PushPart(tag);
				else Push(tag);
				return;
			}
			if (name == "table" && InTableMode)
			{
				// 셀 밖에서 다시 연 표는 앞 표를 닫는다
				End("table");
			}
			if (name == "li") CloseItem("li");
			else if (name == "dd" || name == "dt") CloseItem("dd", "dt");
			bool closed = ClosesP.Contains(name) && InScope("p", "button");
			if (closed) PopTo("p");
			if (Heading.IsMatch(name) && Heading.IsMatch(Current.Name)) open.RemoveAt(open.Count - 1);
			if (closed && InTableMode) { PushPart(tag); return; }
			if (ClosesP.Contains(name)) { Push(tag); return; }
			if (name == "a")
			{
				int mark = active.LastIndexOf(null), last = active.FindLastIndex(n => n != null && n.Name == "a");
				if (last > mark)
				{
					var old = active[last];
					Adopt("a");
					active.Remove(old);
					open.Remove(old);
				}
			}
			Reopen();
			Push(tag);
			if (Formatting.Contains(name)) Remember(tag);
		}

		/// <summary>같은 서식은 세 겹까지만 이어서 연다</summary>
		void Remember(Node tag)
		{
			int mark = active.LastIndexOf(null);
			var same = active.Skip(mark + 1).Where(n => n.Name == tag.Name && n.Attributes.SequenceEqual(tag.Attributes)).ToList();
			if (same.Count >= 3) active.Remove(same[0]);
			if (active.Count - mark > 100) active.RemoveAt(mark + 1);
			active.Add(tag);
		}

		void CloseItem(params string[] names)
		{
			for (int i = open.Count - 1; i > 1; i--)
			{
				string name = open[i].Name;
				if (names.Contains(name)) { PopTo(name); return; }
				if (Special.Contains(name) && name != "address" && name != "div" && name != "p") return;
			}
		}

		void StartPart(Node tag)
		{
			string name = tag.Name;
			if (!TableOpen) return;
			// 셀 안에 바로 온 표의 부품은 그 셀을 닫는다
			switch (name)
			{
				case "td":
				case "th":
					ClearTo("tr", "tbody", "thead", "tfoot", "table");
					if (Current.Name == "table") PushPart(new Node("tbody"));
					if (Current.Name != "tr") PushPart(new Node("tr"));
					PushPart(tag);
					active.Add(null);
					break;
				case "tr":
					ClearTo("tbody", "thead", "tfoot", "table");
					if (Current.Name == "table") PushPart(new Node("tbody"));
					PushPart(tag);
					break;
				case "col":
					if (Current.Name != "colgroup")
					{
						ClearTo("table");
						PushPart(new Node("colgroup"));
					}
					PushPart(tag);
					break;
				default:
					ClearTo("table");
					PushPart(tag);
					if (name == "caption") active.Add(null);
					break;
			}
		}

		void End(string name)
		{
			if (name == "html" || name == "head" || name == "body") return;
			if (Formatting.Contains(name)) { Adopt(name); return; }
			if (name == "br") { Start(new Node("br")); return; }
			if (Void.Contains(name)) return;
			if (TableParts.Contains(name) || name == "table")
			{
				int at = open.FindLastIndex(n => n.Name == name), table = open.FindLastIndex(n => n.Name == "table");
				if (at < 0 || at < table) return;
				ClearTo(name);
				if (name == "td" || name == "th" || name == "caption") ClearMark();
				open.RemoveAt(open.Count - 1);
				return;
			}
			if (name == "p" && !InScope("p", "button"))
			{
				if (inBody) Push(new Node("p"));
				PopTo("p");
				return;
			}
			if (Heading.IsMatch(name))
			{
				for (int i = open.Count - 1; i > 1 && !Scope.Contains(open[i].Name); i--)
				{
					if (!Heading.IsMatch(open[i].Name)) continue;
					open.RemoveRange(i, open.Count - i);
					return;
				}
				return;
			}
			if (name == "li" ? !InScope("li", "ul", "ol") : Special.Contains(name) && !InScope(name)) return;
			for (int i = open.Count - 1; i > 1; i--)
			{
				if (open[i].Name == name) { open.RemoveRange(i, open.Count - i); return; }
				if (!Special.Contains(name) && Special.Contains(open[i].Name)) return;
			}
		}

		/// <summary>서식이 블록과 엇갈려 닫힐 때 블록 안쪽에 서식을 다시 만든다(HTML5 adoption agency)</summary>
		void Adopt(string name)
		{
			if (Current.Name == name && !active.Contains(Current)) { open.RemoveAt(open.Count - 1); return; }
			for (int round = 0; round < 8; round++)
			{
				int mark = active.LastIndexOf(null), slot = active.FindLastIndex(n => n != null && n.Name == name);
				if (slot <= mark)
				{
					if (round == 0) CloseAny(name);
					return;
				}
				var format = active[slot];
				int at = open.IndexOf(format);
				if (at < 0) { active.RemoveAt(slot); return; }
				if (open.Skip(at + 1).Any(n => Scope.Contains(n.Name))) return;
				int far = open.FindIndex(at, n => Special.Contains(n.Name));
				if (far < 0)
				{
					open.RemoveRange(at, open.Count - at);
					active.RemoveAt(slot);
					return;
				}
				var block = open[far];
				var ancestor = open[at - 1];
				Node last = block;
				int bookmark = slot;
				for (int i = far - 1; i > at; i--)
				{
					var node = open[i];
					int own = active.IndexOf(node);
					if (own < 0 || far - i > 3)
					{
						if (own >= 0) { active.RemoveAt(own); if (own < bookmark) bookmark--; }
						open.RemoveAt(i);
						continue;
					}
					var copy = Empty(node);
					active[own] = copy;
					open[i] = copy;
					if (last == block) bookmark = own + 1;
					copy.Add(last);
					last = copy;
				}
				if (ancestor.Name == "table" || ancestor.Name == "tbody" || ancestor.Name == "thead" || ancestor.Name == "tfoot" || ancestor.Name == "tr")
				{
					var table = open.Last(n => n.Name == "table");
					last.Remove();
					if (table.Parent != null) table.Parent.Insert(table.Parent.Children.IndexOf(table), last);
					else ancestor.Add(last);
				}
				else ancestor.Add(last);
				var fresh = Empty(format);
				foreach (var child in block.Children.ToList()) fresh.Add(child);
				block.Add(fresh);
				int old = active.IndexOf(format);
				active.RemoveAt(old);
				if (old < bookmark) bookmark--;
				active.Insert(Math.Min(bookmark, active.Count), fresh);
				open.Remove(format);
				open.Insert(open.IndexOf(block) + 1, fresh);
			}
		}

		void CloseAny(string name)
		{
			for (int i = open.Count - 1; i > 1; i--)
			{
				if (open[i].Name == name) { open.RemoveRange(i, open.Count - i); return; }
				if (Special.Contains(open[i].Name)) return;
			}
		}
	}

	/// <summary>본문 HTML 에서 화면이 쓰는 태그와 속성만 남긴다</summary>
	static class Sanitizer
	{
		static readonly HashSet<string> Tags = Html.Set("p br div span b strong em i u ul ol li h1 h2 h3 h4 table colgroup col thead tbody tr th td a img pre code");
		static readonly Dictionary<string, HashSet<string>> Attributes = new Dictionary<string, HashSet<string>>
		{
			{ "a", Html.Set("href") },
			{ "img", Html.Set("src alt") },
			{ "div", Html.Set("data-macro data-page") },
			{ "ul", Html.Set("class") },
			{ "li", Html.Set("data-done") },
			{ "table", Html.Set("class width data-head data-side data-number") },
			{ "col", Html.Set("width") },
			{ "th", Html.Set("rowspan colspan data-align data-tone") },
			{ "td", Html.Set("rowspan colspan data-align data-tone") }
		};
		static readonly Regex Scheme = new Regex("^([a-z][a-z0-9+.-]*):", RegexOptions.IgnoreCase), Control = new Regex("[\\x00-\\x20\\x7f-\\xa0]");
		static readonly Regex FileUrl = new Regex("^/api/files/[0-9a-f-]{36}\\z"), Number = new Regex("^[0-9]{1,18}\\z");

		/// <summary>글자도 표나 목록도 없으면 빈 글자를 돌려준다</summary>
		public static string Clean(string html)
		{
			if (string.IsNullOrWhiteSpace(html)) return "";
			var safe = new Node("body");
			Copy(Html.Fragment(html), safe);
			string clean = safe.InnerHtml();
			safe = Html.Fragment(clean);
			// 그림은 이 서비스의 첨부만 허용한다. 외부 주소는 읽는 사람의 접속 정보를 흘린다
			var outside = safe.Find("img").Where(i => !FileUrl.IsMatch(i["src"])).ToList();
			foreach (var image in outside) image.Remove();
			var macros = safe.Find("div").Where(d => d.Has("data-macro")).ToList();
			// 매크로는 종류만 저장한다. 안의 내용은 볼 때 읽는 사람의 권한으로 채운다
			foreach (var macro in macros)
			{
				string kind = macro["data-macro"];
				if (kind == "toc" || kind == "children" || kind == "include" && Number.IsMatch(macro["data-page"]))
				{
					foreach (var child in macro.Children.ToList()) child.Remove();
				}
				else macro.Unset("data-macro").Unset("data-page");
			}
			bool empty = safe.InnerText().Length == 0 && !safe.All().Any(n => n.Name == "table" || n.Name == "ul" || n.Name == "ol" || n.Name == "img" || n.Has("data-macro"));
			return empty ? "" : outside.Count + macros.Count > 0 ? safe.InnerHtml() : clean;
		}

		static void Copy(Node from, Node to)
		{
			foreach (var child in from.Children)
			{
				if (child.Name == null)
				{
					if (!child.Data) to.AddText(child.Value);
					continue;
				}
				if (!Tags.Contains(child.Name)) { Copy(child, to); continue; }
				var copy = to.Add(child.Name);
				HashSet<string> allowed;
				if (Attributes.TryGetValue(child.Name, out allowed))
				{
					foreach (var a in child.Attributes.Where(a => allowed.Contains(a.Key) && (a.Key != "href" || SafeLink(a.Value)))) copy[a.Key] = a.Value ?? "";
				}
				Copy(child, copy);
			}
		}

		/// <summary>http, https, mailto 와 사이트 안의 상대 주소</summary>
		static bool SafeLink(string link)
		{
			var scheme = Scheme.Match(Control.Replace(link ?? "", ""));
			return !scheme.Success || new[] { "http", "https", "mailto" }.Contains(scheme.Groups[1].Value.ToLowerInvariant());
		}
	}
}
