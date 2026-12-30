using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DIMDesk
{
	/// <summary>마크다운(CommonMark 와 GFM 표)을 HTML 로 바꾼다. DIMPage 가 쓰는 commonmark-java 와 같은 결과를 낸다</summary>
	static class Markdown
	{
		public static string ToHtml(string text)
		{
			return new MarkdownBlocks().Run(text);
		}
	}

	enum MarkdownPart { Document, Quote, List, Item, Paragraph, Heading, Code, Fence, Html, Rule, Table }

	class MarkdownBlock
	{
		public MarkdownPart Type;
		public MarkdownBlock Parent;
		public readonly List<MarkdownBlock> Children = new List<MarkdownBlock>();
		public readonly List<string> Lines = new List<string>();
		/// <summary>제목 단계 또는 목록의 첫 번호</summary>
		public int Level;
		/// <summary>목록 기호 또는 코드 울타리의 글자</summary>
		public char Mark;
		public bool Ordered, Tight = true, HadBlank, Finished;
		public int LinesAfterBlank;
		/// <summary>항목 내용의 들여쓰기 또는 울타리의 들여쓰기</summary>
		public int Indent, FenceLength;
		/// <summary>HTML 블록이 끝나는 모양. null 이면 빈 줄에서 끝난다</summary>
		public Regex End;
		public List<string> Align;

		public bool IsContainer { get { return Type <= MarkdownPart.Item; } }

		public bool Lazy { get { return Type == MarkdownPart.Paragraph || Type == MarkdownPart.Table && !Finished; } }
	}

	/// <summary>줄을 읽어 블록 나무를 만들고 HTML 로 쓴다. 순서는 commonmark-java 의 DocumentParser 를 따른다</summary>
	class MarkdownBlocks
	{
		/// <summary>인용과 목록을 이보다 깊게 겹치지 않는다. 재귀가 스택을 넘지 않게 한다</summary>
		const int MaxDepth = 100;
		const string Tag = "[a-zA-Z][a-zA-Z0-9-]*", Attribute = "(?:[ \\t\\n\\r\\f\\v]+[a-zA-Z_:][a-zA-Z0-9:._-]*(?:[ \\t\\n\\r\\f\\v]*=[ \\t\\n\\r\\f\\v]*(?:[^\"'=<>`\\x00-\\x20]+|'[^']*'|\"[^\"]*\"))?)";
		public const string OpenTag = "<" + Tag + Attribute + "*[ \\t\\n\\r\\f\\v]*/?>", CloseTag = "</" + Tag + "[ \\t\\n\\r\\f\\v]*>";

		static readonly Regex[] HtmlStart =
		{
			new Regex("^<(?:script|pre|style|textarea)(?:\\s|>|$)", RegexOptions.IgnoreCase), new Regex("^<!--"), new Regex("^<\\?"), new Regex("^<![A-Z]"), new Regex("^<!\\[CDATA\\["),
			new Regex("^</?(?:address|article|aside|base|basefont|blockquote|body|caption|center|col|colgroup|dd|details|dialog|dir|div|dl|dt|fieldset|figcaption|figure|footer|form|frame|frameset|h1|h2|h3|h4|h5|h6|"
				+ "head|header|hr|html|iframe|legend|li|link|main|menu|menuitem|nav|noframes|ol|optgroup|option|p|param|search|section|summary|table|tbody|td|tfoot|th|thead|title|tr|track|ul)(?:\\s|/?>|$)", RegexOptions.IgnoreCase),
			new Regex("^(?:" + OpenTag + "|" + CloseTag + ")\\s*$")
		};
		static readonly Regex[] HtmlEnd = { new Regex("</(?:script|pre|style|textarea)>", RegexOptions.IgnoreCase), new Regex("-->"), new Regex("\\?>"), new Regex(">"), new Regex("\\]\\]>"), null, null };
		static readonly Regex Rule = new Regex("^(?:(?:\\*[ \\t]*){3,}|(?:_[ \\t]*){3,}|(?:-[ \\t]*){3,})$");
		static readonly Regex Hashes = new Regex("^#{1,6}(?=[ \\t]|$)"), HashEnd = new Regex("(?:^|[ \\t]+)#+[ \\t]*$"), Underline = new Regex("^(=+|-+)[ \\t]*$");
		static readonly Regex Bullet = new Regex("^(?:([-+*])|([0-9]{1,9})([.)]))(?=[ \\t]|$)");
		static readonly Regex Separator = new Regex("^[ \\t]*\\|?[ \\t]*:?-+:?[ \\t]*(?:\\|[ \\t]*:?-+:?[ \\t]*)*\\|?[ \\t]*$");

		readonly List<MarkdownBlock> open = new List<MarkdownBlock>();
		readonly Dictionary<string, KeyValuePair<string, string>> links = new Dictionary<string, KeyValuePair<string, string>>();
		string line;
		int index, column, next, nextColumn, indent;
		bool inTab, blank;

		MarkdownBlock Active { get { return open[open.Count - 1]; } }

		public string Run(string text)
		{
			var document = new MarkdownBlock { Type = MarkdownPart.Document };
			open.Add(document);
			string[] lines = Regex.Split(text, "\r\n|\n|\r");
			int count = lines.Length > 0 && lines[lines.Length - 1] == "" ? lines.Length - 1 : lines.Length;
			for (int i = 0; i < count; i++) Read(lines[i].Replace('\0', '\uFFFD'));
			Close(open.Count);
			var html = new StringBuilder();
			foreach (var child in document.Children) Write(html, child);
			return html.ToString();
		}

		// ---- 줄 안의 위치. 탭은 네 칸 간격이다 ----

		void Look()
		{
			int at = index, cols = column;
			while (at < line.Length && (line[at] == ' ' || line[at] == '\t')) cols += line[at++] == ' ' ? 1 : 4 - cols % 4;
			blank = at == line.Length;
			next = at;
			nextColumn = cols;
			indent = cols - column;
		}

		void Advance()
		{
			column += line[index++] == '\t' ? 4 - column % 4 : 1;
		}

		void ToIndex(int target)
		{
			if (target >= next) { index = next; column = nextColumn; }
			while (index < target && index < line.Length) Advance();
			inTab = false;
		}

		void ToColumn(int target)
		{
			if (target >= nextColumn) { index = next; column = nextColumn; }
			while (column < target && index < line.Length) Advance();
			inTab = column > target;
			if (inTab) { index--; column = target; }
		}

		string Rest()
		{
			return inTab ? new string(' ', 4 - column % 4) + line.Substring(index + 1) : line.Substring(index);
		}

		// ---- 블록 ----

		void Read(string text)
		{
			line = text;
			index = column = 0;
			inTab = false;
			int matched = 1;
			for (; matched < open.Count; matched++)
			{
				Look();
				var each = open[matched];
				if (!Continue(each)) break;
				if (each.Type == MarkdownPart.Fence && each.Finished) { Close(open.Count - matched); return; }
			}
			var block = open[matched - 1];
			int unmatched = open.Count - matched;
			bool started = false, look = block.Type == MarkdownPart.Paragraph || block.IsContainer;
			// 이어지는 줄이 없으면 앞에서 본 위치가 낡았다
			Look();
			while (look)
			{
				Look();
				if (blank || indent < 4 && char.IsLetter(line, next)) { ToIndex(next); break; }
				var made = Start(block, unmatched);
				if (made == null) { ToIndex(next); break; }
				started = true;
				unmatched = 0;
				block = made;
				look = made.IsContainer;
			}
			if (!started && !blank && Active.Lazy) { AddLine(Active); return; }
			if (unmatched > 0) Close(unmatched);
			if (!block.IsContainer) AddLine(block);
			else if (!blank) AddLine(Add(new MarkdownBlock { Type = MarkdownPart.Paragraph }));
		}

		bool Continue(MarkdownBlock block)
		{
			switch (block.Type)
			{
				case MarkdownPart.Quote:
					if (indent >= 4 || blank || line[next] != '>') return false;
					SkipQuote();
					return true;
				case MarkdownPart.List:
					if (blank) { block.HadBlank = true; block.LinesAfterBlank = 0; }
					else if (block.HadBlank) block.LinesAfterBlank++;
					return true;
				case MarkdownPart.Item:
					if (blank)
					{
						if (block.Children.Count == 0) return false;
						block.HadBlank = Active.Type == MarkdownPart.Paragraph || Active.Type == MarkdownPart.Item;
						ToIndex(next);
						return true;
					}
					if (indent < block.Indent) return false;
					ToColumn(column + block.Indent);
					return true;
				case MarkdownPart.Paragraph:
					return !blank;
				case MarkdownPart.Code:
					if (indent >= 4) ToColumn(column + 4);
					else if (blank) ToIndex(next);
					else return false;
					return true;
				case MarkdownPart.Fence:
					if (indent < 4 && !blank)
					{
						int length = Run(line, next, block.Mark);
						if (length >= block.FenceLength && line.Substring(next + length).Trim(' ', '\t') == "") { block.Finished = true; return true; }
					}
					int at = index;
					for (int i = block.Indent; i > 0 && at < line.Length && line[at] == ' '; i--) at++;
					ToIndex(at);
					return true;
				case MarkdownPart.Html:
					if (block.Finished || blank && block.End == null) return false;
					ToIndex(index);
					return true;
				case MarkdownPart.Table:
					int pipe = line.IndexOf('|', next);
					if (pipe < 0) return false;
					if (pipe == next && line.Substring(pipe + 1).Trim(' ', '\t') == "") { block.Finished = true; return false; }
					ToIndex(index);
					return true;
				default:
					return false;
			}
		}

		static int Run(string text, int at, char c)
		{
			int from = at;
			while (at < text.Length && text[at] == c) at++;
			return at - from;
		}

		void SkipQuote()
		{
			int target = column + indent + 1;
			if (next + 1 < line.Length && (line[next + 1] == ' ' || line[next + 1] == '\t')) target++;
			ToColumn(target);
		}

		/// <summary>이 자리에서 시작하는 블록. 없으면 null</summary>
		MarkdownBlock Start(MarkdownBlock matched, int unmatched)
		{
			bool deep = open.Count >= MaxDepth;
			char c = line[next];
			string rest = line.Substring(next);
			var paragraph = matched.Type == MarkdownPart.Paragraph ? Unread(matched) : new List<string>();
			if ((c == '|' || c == '-' || c == ':') && paragraph.Count == 1 && paragraph[0].Contains("|") && rest.Contains("|") && Separator.IsMatch(rest))
			{
				var align = rest.Trim(' ', '\t').Trim('|').Split('|').Select(Alignment).ToList();
				string head = paragraph[0];
				if (align.Count >= Cells(head).Count)
				{
					Close(unmatched);
					matched.Lines.RemoveAt(matched.Lines.Count - 1);
					var table = Add(new MarkdownBlock { Type = MarkdownPart.Table, Align = align });
					table.Lines.Add(head);
					return table;
				}
			}
			if (indent >= 4)
			{
				if (Active.Type == MarkdownPart.Paragraph) return null;
				Close(unmatched);
				ToColumn(column + 4);
				return Add(new MarkdownBlock { Type = MarkdownPart.Code });
			}
			if (c == '>' && !deep)
			{
				Close(unmatched);
				SkipQuote();
				return Add(new MarkdownBlock { Type = MarkdownPart.Quote });
			}
			var hashes = Hashes.Match(rest);
			if (hashes.Success)
			{
				Close(unmatched);
				var heading = Add(new MarkdownBlock { Type = MarkdownPart.Heading, Level = hashes.Length });
				heading.Lines.Add(HashEnd.Replace(rest.Substring(hashes.Length), "").Trim(' ', '\t'));
				ToIndex(line.Length);
				return heading;
			}
			if (paragraph.Count > 0 && Underline.IsMatch(rest))
			{
				Close(unmatched);
				matched.Lines.RemoveRange(matched.Lines.Count - paragraph.Count, paragraph.Count);
				var heading = Add(new MarkdownBlock { Type = MarkdownPart.Heading, Level = c == '=' ? 1 : 2 });
				heading.Lines.AddRange(paragraph);
				ToIndex(line.Length);
				return heading;
			}
			if (c == '`' || c == '~')
			{
				int length = Run(line, next, c);
				char other = next + length < line.Length ? line[next + length] : ' ';
				if (length >= 3 && (c == '~' ? other != '`' : other != '~' && line.IndexOf('`', next + length) < 0))
				{
					Close(unmatched);
					var fence = new MarkdownBlock { Type = MarkdownPart.Fence, Mark = c, FenceLength = length, Indent = indent };
					ToIndex(next + length);
					return Add(fence);
				}
			}
			if (c == '<')
			{
				for (int i = 0; i < HtmlStart.Length; i++)
				{
					if (i == 6 && (matched.Type == MarkdownPart.Paragraph || Active.Lazy) || !HtmlStart[i].IsMatch(rest)) continue;
					Close(unmatched);
					return Add(new MarkdownBlock { Type = MarkdownPart.Html, End = HtmlEnd[i] });
				}
			}
			if (Rule.IsMatch(rest))
			{
				Close(unmatched);
				ToIndex(line.Length);
				return Add(new MarkdownBlock { Type = MarkdownPart.Rule });
			}
			return deep ? null : StartItem(matched, unmatched, rest, paragraph.Count > 0);
		}

		MarkdownBlock StartItem(MarkdownBlock matched, int unmatched, string rest, bool inParagraph)
		{
			var bullet = Bullet.Match(rest);
			if (!bullet.Success) return null;
			bool ordered = bullet.Groups[2].Success;
			char mark = (ordered ? bullet.Groups[3] : bullet.Groups[1]).Value[0];
			int number = ordered ? int.Parse(bullet.Groups[2].Value) : 0;
			int after = nextColumn + bullet.Length, content = after, at = next + bullet.Length;
			for (; at < line.Length && (line[at] == ' ' || line[at] == '\t'); at++) content += line[at] == '\t' ? 4 - content % 4 : 1;
			bool empty = at == line.Length;
			if (inParagraph && (ordered && number != 1 || empty)) return null;
			if (empty || content - after > 4) content = after + 1;
			Close(unmatched);
			var item = new MarkdownBlock { Type = MarkdownPart.Item, Indent = content - column };
			ToColumn(content);
			if (matched.Type != MarkdownPart.List || matched.Ordered != ordered || matched.Mark != mark) Add(new MarkdownBlock { Type = MarkdownPart.List, Ordered = ordered, Mark = mark, Level = number });
			return Add(item);
		}

		MarkdownBlock Add(MarkdownBlock child)
		{
			while (!CanContain(Active, child)) Close(1);
			child.Parent = Active;
			Active.Children.Add(child);
			open.Add(child);
			return child;
		}

		/// <summary>빈 줄 뒤에 항목이나 내용이 이어지면 느슨한 목록이 된다</summary>
		static bool CanContain(MarkdownBlock block, MarkdownBlock child)
		{
			if (block.Type == MarkdownPart.List)
			{
				if (child.Type != MarkdownPart.Item) return false;
				if (block.HadBlank && block.LinesAfterBlank == 1)
				{
					block.Tight = false;
					block.HadBlank = false;
				}
				return true;
			}
			if (block.Type == MarkdownPart.Item && block.HadBlank) block.Parent.Tight = false;
			return block.IsContainer;
		}

		void AddLine(MarkdownBlock block)
		{
			if (block.Type == MarkdownPart.Heading || block.Type == MarkdownPart.Rule) return;
			string text = Rest();
			block.Lines.Add(text);
			if (block.Type == MarkdownPart.Html && block.End != null && block.End.IsMatch(text)) block.Finished = true;
		}

		void Close(int count)
		{
			for (; count > 0; count--)
			{
				var block = Active;
				open.RemoveAt(open.Count - 1);
				if (block.Type != MarkdownPart.Paragraph) continue;
				var rest = Unread(block, links);
				block.Lines.Clear();
				block.Lines.AddRange(rest);
				if (rest.Count == 0) block.Parent.Children.Remove(block);
			}
		}

		/// <summary>문단 앞에 있는 링크 정의를 뺀 줄. links 를 주면 거기에 정의를 담는다</summary>
		static List<string> Unread(MarkdownBlock paragraph, Dictionary<string, KeyValuePair<string, string>> links = null)
		{
			if (paragraph.Lines.Count == 0 || !paragraph.Lines[0].StartsWith("[", StringComparison.Ordinal)) return paragraph.Lines.ToList();
			string text = string.Join("\n", paragraph.Lines);
			int at = 0;
			while (at < text.Length)
			{
				int end = Definition(text, at, links);
				if (end < 0) break;
				at = end;
			}
			return at >= text.Length ? new List<string>() : text.Substring(at).Split('\n').ToList();
		}

		/// <summary>[이름]: 주소 "제목". 다음 줄의 자리를 돌려주고, 정의가 아니면 -1</summary>
		static int Definition(string s, int at, Dictionary<string, KeyValuePair<string, string>> links)
		{
			while (at < s.Length && s[at] == ' ') at++;
			if (at >= s.Length || s[at] != '[') return -1;
			int close = LinkText.Label(s, at);
			if (close < 0 || close >= s.Length || s[close] != ':') return -1;
			string name = LinkText.Normalize(s.Substring(at + 1, close - at - 2));
			if (name == "") return -1;
			at = LinkText.Space(s, close + 1);
			string url, title = null;
			int end = LinkText.Destination(s, at, out url);
			if (end < 0) return -1;
			int lineEnd = EndOfLine(s, end), titleAt = LinkText.Space(s, end), result = lineEnd;
			if (titleAt > end)
			{
				string found;
				int titleEnd = LinkText.Title(s, titleAt, out found);
				int after = titleEnd < 0 ? -1 : EndOfLine(s, titleEnd);
				if (after >= 0) { title = found; result = after; }
			}
			if (result < 0) return -1;
			if (links != null && !links.ContainsKey(name)) links[name] = new KeyValuePair<string, string>(url, title);
			return result;
		}

		/// <summary>남은 것이 공백뿐이면 다음 줄의 자리, 아니면 -1</summary>
		static int EndOfLine(string s, int at)
		{
			while (at < s.Length && (s[at] == ' ' || s[at] == '\t')) at++;
			return at >= s.Length ? at : s[at] == '\n' ? at + 1 : -1;
		}

		// ---- 표 ----

		static string Alignment(string cell)
		{
			cell = cell.Trim(' ', '\t');
			bool left = cell[0] == ':', right = cell[cell.Length - 1] == ':';
			return left && right ? "center" : left ? "left" : right ? "right" : null;
		}

		/// <summary>\| 는 셀을 나누지 않는다. 나머지 역슬래시는 글을 읽을 때 처리한다</summary>
		static List<string> Cells(string row)
		{
			row = row.TrimStart(' ', '\t');
			if (row.StartsWith("|", StringComparison.Ordinal)) row = row.Substring(1).TrimEnd(' ', '\t');
			var cells = new List<string>();
			var cell = new StringBuilder();
			for (int i = 0; i < row.Length; i++)
			{
				if (row[i] == '\\' && i + 1 < row.Length && row[i + 1] == '|') cell.Append(row[++i]);
				else if (row[i] == '|')
				{
					cells.Add(cell.ToString());
					cell.Clear();
				}
				else cell.Append(row[i]);
			}
			if (cell.Length > 0) cells.Add(cell.ToString());
			return cells;
		}

		// ---- HTML 로 쓰기 ----

		static void Break(StringBuilder html)
		{
			if (html.Length > 0 && html[html.Length - 1] != '\n') html.Append('\n');
		}

		string Inline(string text) { return new MarkdownInline(text, links).Run(); }

		void Write(StringBuilder html, MarkdownBlock block)
		{
			// 촘촘한 목록의 글은 문단으로 싸지 않는다
			if (block.Type == MarkdownPart.Paragraph && block.Parent.Type == MarkdownPart.Item && block.Parent.Parent.Tight)
			{
				html.Append(Inline(string.Join("\n", block.Lines)));
				return;
			}
			if (block.Type != MarkdownPart.Item) Break(html);
			switch (block.Type)
			{
				case MarkdownPart.Quote:
					Wrap(html, block, "blockquote", "");
					break;
				case MarkdownPart.List:
					Wrap(html, block, block.Ordered ? "ol" : "ul", block.Ordered && block.Level != 1 ? " start=\"" + block.Level + "\"" : "");
					break;
				case MarkdownPart.Item:
					html.Append("<li>");
					foreach (var child in block.Children) Write(html, child);
					html.Append("</li>");
					break;
				case MarkdownPart.Paragraph:
					html.Append("<p>").Append(Inline(string.Join("\n", block.Lines))).Append("</p>");
					break;
				case MarkdownPart.Heading:
					html.Append("<h" + block.Level + ">").Append(Inline(string.Join("\n", block.Lines))).Append("</h" + block.Level + ">");
					break;
				case MarkdownPart.Code:
					while (block.Lines.Count > 0 && block.Lines[block.Lines.Count - 1].Trim(' ', '\t') == "") block.Lines.RemoveAt(block.Lines.Count - 1);
					Code(html, "", block.Lines);
					break;
				case MarkdownPart.Fence:
					string info = LinkText.Unescape(block.Lines.Count > 0 ? block.Lines[0].Trim() : "");
					Code(html, info == "" ? "" : " class=\"language-" + LinkText.Escape(info.Split(' ')[0]) + "\"", block.Lines.Skip(1));
					break;
				case MarkdownPart.Html:
					html.Append(string.Join("\n", block.Lines));
					break;
				case MarkdownPart.Rule:
					html.Append("<hr />");
					break;
				case MarkdownPart.Table:
					Table(html, block);
					break;
			}
			Break(html);
		}

		void Wrap(StringBuilder html, MarkdownBlock block, string tag, string attributes)
		{
			html.Append('<').Append(tag).Append(attributes).Append(">\n");
			foreach (var child in block.Children) Write(html, child);
			Break(html);
			html.Append("</").Append(tag).Append('>');
		}

		static void Code(StringBuilder html, string attributes, IEnumerable<string> lines)
		{
			html.Append("<pre><code").Append(attributes).Append('>');
			foreach (string text in lines) html.Append(LinkText.Escape(text)).Append('\n');
			html.Append("</code></pre>");
		}

		void Table(StringBuilder html, MarkdownBlock block)
		{
			int columns = Cells(block.Lines[0]).Count;
			html.Append("<table>\n<thead>\n");
			Row(html, block, 0, "th", columns);
			html.Append("</thead>\n");
			// 둘째 줄은 구분선이다
			if (block.Lines.Count > 2)
			{
				html.Append("<tbody>\n");
				for (int i = 2; i < block.Lines.Count; i++) Row(html, block, i, "td", columns);
				html.Append("</tbody>\n");
			}
			html.Append("</table>");
		}

		void Row(StringBuilder html, MarkdownBlock block, int line, string tag, int columns)
		{
			var cells = Cells(block.Lines[line]);
			html.Append("<tr>");
			if (columns > 0) html.Append('\n');
			for (int i = 0; i < columns; i++)
			{
				html.Append('<').Append(tag).Append(block.Align[i] == null ? "" : " align=\"" + block.Align[i] + "\"").Append('>');
				html.Append(Inline(i < cells.Count ? cells[i].Trim(' ', '\t') : "")).Append("</").Append(tag).Append(">\n");
			}
			html.Append("</tr>\n");
		}
	}

	/// <summary>링크의 이름, 주소, 제목과 글자 풀기</summary>
	static class LinkText
	{
		const string Marks = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";
		static readonly Regex Escaped = new Regex("\\\\([!\"#$%&'()*+,\\-./:;<=>?@\\[\\\\\\]^_`{|}~])|" + Entity);
		public const string Entity = "&(?:#[xX][0-9a-fA-F]{1,6}|#[0-9]{1,7}|[a-zA-Z][a-zA-Z0-9]*);";

		public static bool Mark(char c) { return Marks.IndexOf(c) >= 0; }

		public static string Escape(string text)
		{
			return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
		}

		public static string Unescape(string text)
		{
			return Escaped.Replace(text, m => m.Groups[1].Success ? m.Groups[1].Value : Decode(m.Value));
		}

		public static string Decode(string entity)
		{
			if (entity[1] != '#') return Html.Decode(entity);
			bool hex = entity[2] == 'x' || entity[2] == 'X';
			int code = int.Parse(entity.Substring(hex ? 3 : 2).TrimEnd(';'), hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture);
			return code == 0 || code > 0x10FFFF || code >= 0xD800 && code <= 0xDFFF ? "\uFFFD" : char.ConvertFromUtf32(code);
		}

		/// <summary>공백과 줄바꿈 하나까지 건너뛴다</summary>
		public static int Space(string s, int at)
		{
			while (at < s.Length && (s[at] == ' ' || s[at] == '\t' || s[at] == '\n')) at++;
			return at;
		}

		/// <summary>[ 에서 시작해 ] 다음 자리. 아니면 -1</summary>
		public static int Label(string s, int at)
		{
			int from = at + 1;
			for (at = from; at < s.Length && at - from <= 999; at++)
			{
				if (s[at] == '\\' && at + 1 < s.Length && Mark(s[at + 1])) at++;
				else if (s[at] == ']') return at + 1;
				else if (s[at] == '[') return -1;
			}
			return -1;
		}

		public static string Normalize(string name)
		{
			return Regex.Replace(name.Trim(' ', '\t', '\n'), "[ \\t\\r\\n]+", " ").ToLowerInvariant().ToUpperInvariant();
		}

		/// <summary>주소 다음 자리. 주소가 아니면 -1</summary>
		public static int Destination(string s, int at, out string url)
		{
			url = null;
			if (at >= s.Length) return -1;
			int from = at;
			if (s[at] == '<')
			{
				for (at++; at < s.Length && s[at] != '\n' && s[at] != '<'; at++)
				{
					if (s[at] == '>')
					{
						url = Unescape(s.Substring(from + 1, at - from - 1));
						return at + 1;
					}
					if (s[at] == '\\' && at + 1 < s.Length && Mark(s[at + 1])) at++;
				}
				return -1;
			}
			int depth = 0;
			for (; at < s.Length && s[at] > ' ' && s[at] != '\x7f'; at++)
			{
				if (s[at] == '\\' && at + 1 < s.Length && Mark(s[at + 1])) at++;
				else if (s[at] == '(' && ++depth > 32) return -1;
				else if (s[at] == ')' && --depth < 0) break;
			}
			if (at == from) return -1;
			url = Unescape(s.Substring(from, at - from));
			return at;
		}

		public static int Title(string s, int at, out string title)
		{
			title = null;
			if (at >= s.Length || s[at] != '"' && s[at] != '\'' && s[at] != '(') return -1;
			char open = s[at], close = open == '(' ? ')' : open;
			int from = at + 1;
			for (at = from; at < s.Length; at++)
			{
				if (s[at] == '\\' && at + 1 < s.Length && Mark(s[at + 1])) at++;
				else if (s[at] == close)
				{
					title = Unescape(s.Substring(from, at - from));
					return at + 1;
				}
				else if (open == '(' && s[at] == '(') return -1;
			}
			return -1;
		}
	}

	/// <summary>한 블록의 글: 강조, 링크, 그림, 코드, HTML 태그. 겹쳐도 재귀하지 않게 조각을 한 줄로 늘어놓고 태그를 끼운다</summary>
	class MarkdownInline
	{
		class Piece
		{
			public string Html = "";
			/// <summary>그림 설명에 들어갈 글자</summary>
			public string Plain = "";
		}

		class Delimiter
		{
			public LinkedListNode<Piece> Node;
			public char Mark;
			public int Length, Original;
			public bool CanOpen, CanClose;
			public Delimiter Before, After;
		}

		class Bracket
		{
			public LinkedListNode<Piece> Node;
			public int Start;
			public bool Image, Allowed = true, BracketAfter;
			public Delimiter Delimiter;
		}

		static readonly Regex Tag = new Regex("\\G(?:" + MarkdownBlocks.OpenTag + "|" + MarkdownBlocks.CloseTag + "|<!-->|<!--->|<!--[\\s\\S]*?-->|<\\?[\\s\\S]*?\\?>|<![a-zA-Z][^>]*>|<!\\[CDATA\\[[\\s\\S]*?\\]\\]>)");
		static readonly Regex Address = new Regex("\\G<([a-zA-Z][a-zA-Z0-9.+-]{1,31}:[^<>\\x00-\\x20]*)>");
		static readonly Regex Mail = new Regex("\\G<([a-zA-Z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*)>");
		static readonly Regex EntityAt = new Regex("\\G" + LinkText.Entity);
		static readonly char[] Special = { '\\', '`', '&', '<', '*', '_', '[', ']', '!', '\n' };

		readonly string s;
		readonly Dictionary<string, KeyValuePair<string, string>> links;
		readonly LinkedList<Piece> pieces = new LinkedList<Piece>();
		readonly List<Bracket> brackets = new List<Bracket>();
		/// <summary>이 길이의 역따옴표를 마지막으로 찾은 자리. 짝이 없는 것을 되풀이해 찾지 않는다</summary>
		readonly Dictionary<int, int> lastTicks = new Dictionary<int, int>();
		Delimiter last;
		/// <summary>줄 끝의 공백 수. commonmark-java 처럼 다음 글이 나올 때까지 남아 있다</summary>
		int at, spaces;

		public MarkdownInline(string text, Dictionary<string, KeyValuePair<string, string>> links)
		{
			s = text.Trim(' ', '\t');
			this.links = links;
			for (int i = 0; i < s.Length; i++)
			{
				if (s[i] != '`') continue;
				int from = i;
				while (i < s.Length && s[i] == '`') i++;
				lastTicks[i - from] = from;
			}
		}

		LinkedListNode<Piece> Text(string text) { return pieces.AddLast(new Piece { Html = LinkText.Escape(text), Plain = text }); }

		/// <summary>뜻 없이 홀로 쓰인 기호</summary>
		void Mark(string text)
		{
			spaces = 0;
			Text(text);
		}

		void Raw(string html) { pieces.AddLast(new Piece { Html = html }); }

		public string Run()
		{
			while (at < s.Length)
			{
				switch (s[at])
				{
					case '\n': Newline(spaces); break;
					case '\\': Backslash(); break;
					case '`': Ticks(); break;
					case '&':
						var entity = EntityAt.Match(s, at);
						if (entity.Success) Text(LinkText.Decode(entity.Value));
						else Mark("&");
						at += entity.Success ? entity.Length : 1;
						break;
					case '<': Angle(); break;
					case '*':
					case '_': Stars(); break;
					case '!':
						if (at + 1 < s.Length && s[at + 1] == '[') Open(true);
						else { Mark("!"); at++; }
						break;
					case '[': Open(false); break;
					case ']': CloseBracket(); break;
					default: Plain(); break;
				}
			}
			Emphasis(null);
			return string.Concat(pieces.Select(p => p.Html));
		}

		void Plain()
		{
			int end = s.IndexOfAny(Special, at);
			if (end < 0) end = s.Length;
			string text = s.Substring(at, end - at);
			at = end;
			if (end == s.Length || s[end] != '\n') { Text(end == s.Length ? text.TrimEnd(' ', '\t') : text); return; }
			string cut = text.TrimEnd(' ');
			Text(cut);
			spaces = text.Length - cut.Length;
			Newline(spaces);
		}

		void Newline(int before)
		{
			pieces.AddLast(new Piece { Html = before >= 2 ? "<br />\n" : "\n", Plain = "\n" });
			at++;
		}

		void Backslash()
		{
			at++;
			if (at < s.Length && s[at] == '\n') Newline(2);
			else if (at < s.Length && LinkText.Mark(s[at])) Text(s[at++].ToString());
			else Text("\\");
		}

		void Ticks()
		{
			int from = at;
			while (at < s.Length && s[at] == '`') at++;
			int length = at - from, found;
			if (lastTicks.TryGetValue(length, out found) && found > from)
			{
				for (int i = at; i < s.Length; i++)
				{
					if (s[i] != '`') continue;
					int start = i;
					while (i < s.Length && s[i] == '`') i++;
					if (i - start != length) continue;
					string code = s.Substring(at, start - at).Replace('\n', ' ');
					if (code.Length >= 3 && code[0] == ' ' && code[code.Length - 1] == ' ' && code.Trim(' ') != "") code = code.Substring(1, code.Length - 2);
					Raw("<code>" + LinkText.Escape(code) + "</code>");
					at = i;
					return;
				}
			}
			Text(s.Substring(from, length));
		}

		void Angle()
		{
			var address = Address.Match(s, at);
			var mail = address.Success ? address : Mail.Match(s, at);
			if (mail.Success)
			{
				string url = mail.Groups[1].Value;
				Raw("<a href=\"" + (address.Success ? "" : "mailto:") + LinkText.Escape(url) + "\">");
				Text(url);
				Raw("</a>");
				at += mail.Length;
				return;
			}
			var tag = Tag.Match(s, at);
			if (tag.Success) Raw(tag.Value);
			else Mark("<");
			at += tag.Success ? tag.Length : 1;
		}

		// ---- 강조 ----

		static bool IsBlank(string c) { return c == "\n" || char.IsWhiteSpace(c, 0) || c == "\u200b"; }

		static bool IsMark(string c)
		{
			switch (CharUnicodeInfo.GetUnicodeCategory(c, 0))
			{
				case UnicodeCategory.ConnectorPunctuation:
				case UnicodeCategory.DashPunctuation:
				case UnicodeCategory.OpenPunctuation:
				case UnicodeCategory.ClosePunctuation:
				case UnicodeCategory.InitialQuotePunctuation:
				case UnicodeCategory.FinalQuotePunctuation:
				case UnicodeCategory.OtherPunctuation:
				case UnicodeCategory.MathSymbol:
				case UnicodeCategory.CurrencySymbol:
				case UnicodeCategory.ModifierSymbol:
				case UnicodeCategory.OtherSymbol: return true;
				default: return false;
			}
		}

		void Stars()
		{
			char mark = s[at];
			int from = at;
			while (at < s.Length && s[at] == mark) at++;
			string before = from == 0 ? "\n" : from > 1 && char.IsSurrogatePair(s, from - 2) ? s.Substring(from - 2, 2) : s.Substring(from - 1, 1);
			string after = at == s.Length ? "\n" : char.IsSurrogatePair(s, at) ? s.Substring(at, 2) : s.Substring(at, 1);
			bool left = !IsBlank(after) && (!IsMark(after) || IsBlank(before) || IsMark(before));
			bool right = !IsBlank(before) && (!IsMark(before) || IsBlank(after) || IsMark(after));
			var item = new Delimiter
			{
				Node = Text(s.Substring(from, at - from)),
				Mark = mark,
				Length = at - from,
				Original = at - from,
				CanOpen = mark == '*' ? left : left && (!right || IsMark(before)),
				CanClose = mark == '*' ? right : right && (!left || IsMark(after)),
				Before = last
			};
			if (last != null) last.After = item;
			last = item;
		}

		void Remove(Delimiter item)
		{
			if (item.Before != null) item.Before.After = item.After;
			if (item.After != null) item.After.Before = item.Before;
			else last = item.Before;
		}

		/// <summary>bottom 뒤의 * 와 _ 를 짝짓는다</summary>
		void Emphasis(Delimiter bottom)
		{
			var bottoms = new Dictionary<string, Delimiter>();
			var closer = last;
			while (closer != null && closer.Before != bottom) closer = closer.Before;
			while (closer != null)
			{
				if (!closer.CanClose) { closer = closer.After; continue; }
				// 여는 쪽을 못 찾은 자리를 기억해 다시 보지 않는다
				string key = closer.Mark + (closer.CanOpen ? "+" : "-") + closer.Original % 3;
				Delimiter floor, opener = closer.Before;
				if (!bottoms.TryGetValue(key, out floor)) floor = bottom;
				while (opener != null && opener != bottom && opener != floor)
				{
					bool wrong = (opener.CanClose || closer.CanOpen) && closer.Original % 3 != 0 && (opener.Original + closer.Original) % 3 == 0;
					if (opener.CanOpen && opener.Mark == closer.Mark && !wrong) break;
					opener = opener.Before;
				}
				var next = closer.After;
				if (opener == null || opener == bottom || opener == floor)
				{
					bottoms[key] = closer.Before;
					if (!closer.CanOpen) Remove(closer);
					closer = next;
					continue;
				}
				int use = opener.Length >= 2 && closer.Length >= 2 ? 2 : 1;
				pieces.AddAfter(opener.Node, new Piece { Html = use == 2 ? "<strong>" : "<em>" });
				pieces.AddBefore(closer.Node, new Piece { Html = use == 2 ? "</strong>" : "</em>" });
				while (closer.Before != opener) Remove(closer.Before);
				Shorten(opener, use);
				Shorten(closer, use);
				if (closer.Length == 0) closer = next;
			}
			while (last != bottom) Remove(last);
		}

		void Shorten(Delimiter item, int use)
		{
			item.Length -= use;
			item.Node.Value.Html = item.Node.Value.Plain = new string(item.Mark, item.Length);
			if (item.Length == 0) Remove(item);
		}

		// ---- 링크와 그림 ----

		void Open(bool image)
		{
			if (brackets.Count > 0) brackets[brackets.Count - 1].BracketAfter = true;
			at += image ? 2 : 1;
			brackets.Add(new Bracket { Node = Text(image ? "![" : "["), Start = at, Image = image, Delimiter = last });
		}

		void CloseBracket()
		{
			int close = at++;
			if (brackets.Count == 0) { Text("]"); return; }
			var opener = brackets[brackets.Count - 1];
			brackets.RemoveAt(brackets.Count - 1);
			string url = null, title = null;
			if (!opener.Allowed || !Target(opener, close, ref url, ref title)) { Text("]"); return; }
			Emphasis(opener.Delimiter);
			string attributes = title == null ? "" : " title=\"" + LinkText.Escape(title) + "\"";
			if (opener.Image)
			{
				var alt = new StringBuilder();
				while (opener.Node.Next != null)
				{
					alt.Append(opener.Node.Next.Value.Plain);
					pieces.Remove(opener.Node.Next);
				}
				opener.Node.Value = new Piece { Html = "<img src=\"" + LinkText.Escape(url) + "\" alt=\"" + LinkText.Escape(alt.ToString()) + "\"" + attributes + " />" };
				return;
			}
			opener.Node.Value = new Piece { Html = "<a href=\"" + LinkText.Escape(url) + "\"" + attributes + ">" };
			Raw("</a>");
			// 링크 안에 링크를 두지 않는다
			foreach (var bracket in brackets.Where(b => !b.Image)) bracket.Allowed = false;
		}

		/// <summary>] 뒤의 (주소 "제목") 또는 [이름]. at 을 그 뒤로 옮긴다</summary>
		bool Target(Bracket opener, int close, ref string url, ref string title)
		{
			if (at < s.Length && s[at] == '(')
			{
				int end = LinkText.Space(s, at + 1);
				string address = "", name = null;
				int found = LinkText.Destination(s, end, out address);
				if (found >= 0)
				{
					end = LinkText.Space(s, found);
					if (end > found)
					{
						int titled = LinkText.Title(s, end, out name);
						if (titled >= 0) end = LinkText.Space(s, titled);
					}
				}
				if (end < s.Length && s[end] == ')' && (found >= 0 || s[LinkText.Space(s, at + 1)] == ')'))
				{
					url = address ?? "";
					title = name;
					at = end + 1;
					return true;
				}
			}
			int after = at < s.Length && s[at] == '[' ? LinkText.Label(s, at) : -1;
			string label = after > at + 2 ? s.Substring(at + 1, after - at - 2) : null;
			// 이름을 따로 적지 않았으면 대괄호 안의 글이 이름이다
			if (label == null)
			{
				if (opener.BracketAfter) return false;
				label = s.Substring(opener.Start, close - opener.Start);
				if (label.Length > 999) return false;
			}
			KeyValuePair<string, string> link;
			if (!links.TryGetValue(LinkText.Normalize(label), out link)) return false;
			url = link.Key;
			title = link.Value;
			if (after >= 0) at = after;
			return true;
		}
	}
}
