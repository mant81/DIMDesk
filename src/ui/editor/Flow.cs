using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DIMDesk
{
	/// <summary>
	/// 문단, 목록, 표, 셀, 링크, 그림을 저장할 때 쓸 태그. 요소의 Tag 에 둔다.
	/// 문단을 나누면 양쪽이 같은 것을 가리키므로 바꿀 때는 고치지 않고 새로 만든다
	/// </summary>
	class Mark
	{
		/// <summary>자식 없는 요소. 태그 없이 글만 있던 문단이면 이름이 빈 글자다</summary>
		public readonly Node Shape;
		/// <summary>가장 바깥 문단의 앞뒤에 있던 공백</summary>
		public string Before = "", After = "";
		/// <summary>본문 바로 아래에 태그 없이 있던 글</summary>
		public bool Top;
		/// <summary>표로 끝나는 본문 뒤에 커서를 둘 자리. 글을 쓰기 전에는 저장하지 않는다</summary>
		public bool Ghost;
		/// <summary>표의 colgroup</summary>
		public string Columns = "";
		/// <summary>행이 들어 있던 thead 나 tbody</summary>
		public Node Group;
		/// <summary>읽었을 때의 원문과, 그것을 이 프로그램이 쓰는 모양. 쓰는 모양이 그대로면 원문을 저장한다</summary>
		public string Source, Written;

		public Mark(Node shape) { Shape = shape; }

		public Mark(string name) { Shape = new Node(name); }

		public string Name { get { return Shape.Name; } }

		public static Mark Of(FrameworkContentElement element) { return element.Tag as Mark; }

		/// <summary>속성 하나를 바꾼 새 표시. value 가 null 이면 지운다</summary>
		public Mark With(string name, string value)
		{
			var shape = Flow.Bare(Shape);
			if (value == null) shape.Unset(name);
			else shape[name] = value;
			return new Mark(shape) { Before = Before, After = After, Columns = Columns, Group = Group };
		}
	}

	/// <summary>본문 바로 아래의 한 덩이. 태그 없는 글과 서식은 이어진 것끼리 한 덩이다</summary>
	class Unit
	{
		public string Before = "", After = "";
		public readonly List<Node> Nodes = new List<Node>();
		public string Inner { get { return string.Concat(Nodes.Select(n => n.Name == null ? Escaped(n.Value) : n.OuterHtml())); } }
		public string Html { get { return Before + Inner + After; } }

		static string Escaped(string value)
		{
			var text = new StringBuilder();
			DIMDesk.Html.Escape(text, value, false);
			return text.ToString();
		}
	}

	static class Flow
	{
		static readonly HashSet<string> Inlines = DIMDesk.Html.Set("b strong em i u span a img code br");
		public static readonly FontWeight Strong = FontWeight.FromOpenTypeWeight(701);

		public static Node Bare(Node node)
		{
			var copy = new Node(node.Name);
			copy.Attributes.AddRange(node.Attributes);
			return copy;
		}

		/// <summary>안에 문단이나 표가 없는 글과 서식인지</summary>
		public static bool IsInline(Node node) { return node.Name == null || Inlines.Contains(node.Name) && node.Children.All(IsInline); }

		static bool IsSpace(Node node) { return node.Name == null && node.Value.All(c => c == ' ' || c >= '\t' && c <= '\r'); }

		public static List<Unit> Units(string html)
		{
			var body = DIMDesk.Html.Fragment(html);
			foreach (var table in body.Find("table"))
			{
				foreach (var node in Loose(table).ToList())
				{
					node.Remove();
					table.Parent.Insert(table.Parent.Children.IndexOf(table), node);
				}
			}
			return Units(body);
		}

		/// <summary>표 안이지만 셀 밖에 있는 글(가져온 표의 caption 등). 브라우저처럼 표 앞에 보이게 옮긴다</summary>
		static IEnumerable<Node> Loose(Node part)
		{
			foreach (var child in part.Children)
			{
				if (child.Name == "thead" || child.Name == "tbody" || child.Name == "tfoot" || child.Name == "tr") foreach (var node in Loose(child)) yield return node;
				else if (child.Name != "td" && child.Name != "th" && child.Name != "colgroup" && child.Name != "col" && !IsSpace(child)) yield return child;
			}
		}

		public static List<Unit> Units(Node parent)
		{
			var units = new List<Unit>();
			string space = "";
			Unit open = null;
			foreach (var child in parent.Children)
			{
				if (open == null && IsSpace(child)) { space += child.Value; continue; }
				bool inline = IsInline(child);
				if (open == null || !inline)
				{
					var unit = new Unit { Before = space };
					units.Add(unit);
					space = "";
					open = inline ? unit : null;
					unit.Nodes.Add(child);
				}
				else open.Nodes.Add(child);
			}
			if (units.Count > 0) units[units.Count - 1].After = space;
			return units;
		}

		/// <summary>보이는 내용이 없는지. Sanitizer.Clean 이 빈 글자로 저장하는 것과 같다</summary>
		public static bool IsBlank(string html)
		{
			return !Regex.IsMatch(html, "<(table|ul|ol|img)[ >]|data-macro") && DIMDesk.Html.Decode(Regex.Replace(html, "<[^>]*>", "")).Trim().Length == 0;
		}

		/// <summary>제목 행인지. 표에 적혀 있지 않으면 첫 행이 모두 th 일 때다</summary>
		public static bool IsHead(Mark table, Mark cell, int y, int x)
		{
			string head = table.Shape["data-head"], side = table.Shape["data-side"];
			if (head == "1" && y == 0 || side == "1" && x == 0) return true;
			return cell.Name == "th" && !(head == "0" && y == 0) && !(side == "0" && x == 0);
		}

		public static Brush Tone(string tone)
		{
			return tone == "gray" ? Theme.Gray : tone == "sand" ? Theme.Yellow : tone == "peach" ? Theme.Peach : null;
		}
	}

	/// <summary>저장하는 HTML 을 문단과 표로 바꾼다</summary>
	class FlowReader
	{
		enum Spaces { Join, Lines, Keep }

		struct Look
		{
			public FontWeight? Weight;
			public FontStyle? Slant;
			public bool Under, Code;
		}

		/// <summary>첨부 주소로 그림을 찾는다. 없으면 null</summary>
		public Func<string, ImageSource> Picture = src => null;
		/// <summary>매크로 자리에 넣을 요소</summary>
		public Func<Node, UIElement> Macro = node => new TextBlock();
		/// <summary>종이에 그릴 때. 위에 겹쳐 그리던 할 일의 네모와 행 번호를 글자로 넣는다</summary>
		public bool Paper;

		public List<Block> Read(string html) { return Flow.Units(html).Select(Read).ToList(); }

		public Block Read(Unit unit)
		{
			var block = Make(unit, "top");
			var mark = Mark.Of(block);
			mark.Before = unit.Before;
			mark.After = unit.After;
			return block;
		}

		Block Make(Unit unit, string place)
		{
			Block block;
			if (unit.Nodes.Count == 1 && !Flow.IsInline(unit.Nodes[0])) block = Make(unit.Nodes[0]);
			else block = Paragraph(new Node(""), unit.Nodes);
			var mark = Mark.Of(block);
			mark.Top = place == "top" && mark.Name == "";
			Dress(block, place);
			Keep(mark, unit.Inner, new FlowWriter().Write(block, place));
			return block;
		}

		static void Keep(Mark mark, string source, string written)
		{
			if (source == written) return;
			mark.Source = source;
			mark.Written = written;
		}

		Block Make(Node node)
		{
			var shape = Flow.Bare(node);
			if (node.Name == "ul" || node.Name == "ol") return List(node);
			if (node.Name == "table") return node.Find("tr").Count == 0 ? Paragraph(new Node(""), new List<Node>()) : (Block)Table(node);
			if (node.Name == "div" && node.Has("data-macro")) return new BlockUIContainer(Macro(shape)) { Tag = new Mark(shape) };
			if (node.Children.All(Flow.IsInline)) return Paragraph(shape, node.Children);
			var section = new Section { Tag = new Mark(shape) };
			section.Blocks.AddRange(Flow.Units(node).Select(u => Make(u, "in")));
			return section;
		}

		List List(Node node)
		{
			var list = new List { Tag = new Mark(Flow.Bare(node)) };
			Dress(list);
			foreach (var unit in Flow.Units(node).DefaultIfEmpty(new Unit()))
			{
				bool plain = unit.Nodes.Count != 1 || unit.Nodes[0].Name != "li";
				var source = plain ? null : unit.Nodes[0];
				var item = new ListItem { Tag = new Mark(plain ? new Node("") : Flow.Bare(source)) };
				var inner = plain ? new List<Unit> { unit } : Flow.Units(source);
				if (inner.Count == 0) inner.Add(new Unit());
				item.Blocks.AddRange(inner.Select(u => Make(u, "li")));
				Dress(item);
				if (Paper && list.MarkerStyle == TextMarkerStyle.None && node.HasClass("check"))
				{
					var first = item.Blocks.FirstBlock as Paragraph;
					var box = new Run((Mark.Of(item).Shape["data-done"] == "1" ? "\u2611" : "\u2610") + " ");
					if (first != null && first.Inlines.Count > 0) first.Inlines.InsertBefore(first.Inlines.FirstInline, box);
					else if (first != null) first.Inlines.Add(box);
				}
				Keep(Mark.Of(item), unit.Inner, new FlowWriter().Write(item));
				list.ListItems.Add(item);
			}
			return list;
		}

		public Table Table(Node node)
		{
			var mark = new Mark(Flow.Bare(node)) { Columns = string.Concat(node.Children.Where(c => c.Name == "colgroup").Select(c => c.OuterHtml())) };
			var table = new Table { Tag = mark, CellSpacing = 0 };
			var group = new TableRowGroup();
			// 바깥에 붙기 전에 채워야 큰 표도 빨리 만든다
			foreach (var row in TableGrid.Rows(node))
			{
				var line = new TableRow { Tag = new Mark(Flow.Bare(row)) { Group = row.Parent } };
				foreach (var source in row.Children.Where(c => c.Name == "td" || c.Name == "th"))
				{
					var cell = new TableCell { Tag = new Mark(Flow.Bare(source)) };
					var units = Flow.Units(source);
					if (units.Count == 0) units.Add(new Unit());
					cell.Blocks.AddRange(units.Select(u => Make(u, "td")));
					Keep(Mark.Of(cell), source.OuterHtml(), new FlowWriter().Write(cell));
					line.Cells.Add(cell);
				}
				group.Rows.Add(line);
			}
			table.RowGroups.Add(group);
			Dress(table);
			return table;
		}

		// ---- 글 ----

		Paragraph Paragraph(Node shape, List<Node> nodes)
		{
			var paragraph = new Paragraph { Tag = new Mark(shape) };
			bool space = true;
			// DIMPage 는 p 안의 줄바꿈 글자를 줄바꿈으로 보인다
			Fill(paragraph.Inlines, nodes, new Look(), shape.Name == "pre" ? Spaces.Keep : shape.Name == "p" ? Spaces.Lines : Spaces.Join, ref space);
			var last = paragraph.Inlines.LastInline;
			var run = last as Run;
			if (run != null && shape.Name != "pre" && run.Text.EndsWith(" "))
			{
				run.Text = run.Text.Substring(0, run.Text.Length - 1);
				if (run.Text == "") paragraph.Inlines.Remove(run);
			}
			// 문단 끝의 br 하나는 화면에 보이지 않는다
			else if (last is LineBreak) paragraph.Inlines.Remove(last);
			return paragraph;
		}

		void Fill(InlineCollection to, List<Node> nodes, Look look, Spaces spaces, ref bool space)
		{
			foreach (var node in nodes)
			{
				if (node.Name == null) { Words(to, node.Value, look, spaces, ref space); continue; }
				var next = look;
				switch (node.Name)
				{
					case "br":
						to.Add(new LineBreak());
						space = true;
						continue;
					case "img":
						to.Add(Image(node));
						space = false;
						continue;
					case "a":
						if (node.Children.Count == 0) continue;
						var link = new Hyperlink { Tag = new Mark(Flow.Bare(node)), Foreground = Theme.Accent, ToolTip = node["href"] };
						to.Add(link);
						Fill(link.Inlines, node.Children, look, spaces, ref space);
						continue;
					case "b": next.Weight = FontWeights.Bold; break;
					case "strong": next.Weight = Flow.Strong; break;
					case "i": next.Slant = FontStyles.Italic; break;
					case "em": next.Slant = FontStyles.Oblique; break;
					case "u": next.Under = true; break;
					case "code": next.Code = true; break;
				}
				Fill(to, node.Children, next, spaces, ref space);
			}
		}

		static void Words(InlineCollection to, string text, Look look, Spaces spaces, ref bool space)
		{
			text = text.Replace("\r", "");
			if (spaces == Spaces.Lines) text = Regex.Replace(text, @"[ \t\f]*\n[ \t\f]*", "\n");
			var word = new StringBuilder();
			foreach (char c in text)
			{
				if (c == '\n' && spaces != Spaces.Join)
				{
					Say(to, word, look);
					to.Add(new LineBreak { Tag = "\n" });
					space = true;
				}
				else if (spaces != Spaces.Keep && (c == ' ' || c >= '\t' && c <= '\r'))
				{
					if (!space) word.Append(' ');
					space = true;
				}
				else
				{
					word.Append(c);
					space = false;
				}
			}
			Say(to, word, look);
		}

		static void Say(InlineCollection to, StringBuilder word, Look look)
		{
			if (word.Length == 0) return;
			var run = new Run(word.ToString());
			word.Clear();
			if (look.Weight != null) run.FontWeight = look.Weight.Value;
			if (look.Slant != null) run.FontStyle = look.Slant.Value;
			if (look.Under) run.TextDecorations = TextDecorations.Underline;
			if (look.Code)
			{
				run.FontFamily = Theme.Mono;
				run.Background = Theme.Gray;
			}
			to.Add(run);
		}

		public InlineUIContainer Image(Node node)
		{
			var source = Picture(node["src"]);
			UIElement shown;
			if (source == null) shown = new Border { Background = Theme.Gray, Padding = new Thickness(10, 6, 10, 6), Child = Theme.Note("그림을 볼 수 없습니다. " + node["alt"]) };
			else shown = new Image { Source = source, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
			System.Windows.Automation.AutomationProperties.SetName(shown, node["alt"]);
			return new InlineUIContainer(shown) { Tag = new Mark(Flow.Bare(node)), BaselineAlignment = BaselineAlignment.Bottom };
		}

		// ---- 모양 ----

		/// <summary>문단의 글자 크기와 간격. place 는 놓인 곳(top, li, td, in)</summary>
		public static void Dress(Block block, string place)
		{
			var mark = Mark.Of(block);
			string name = mark == null ? "" : mark.Name;
			bool tight = place == "li" || place == "td";
			if (block is Table) { block.Margin = new Thickness(0, tight ? 2 : 8, 0, tight ? 2 : 26); return; }
			if (block is List) { block.Margin = new Thickness(0, tight ? 0 : 4, 0, tight ? 0 : 14); return; }
			if (block is BlockUIContainer) { block.Margin = new Thickness(0, 6, 0, 14); return; }
			if (block is Section) { block.Margin = new Thickness(0); return; }
			foreach (var property in new[] { TextElement.FontSizeProperty, TextElement.FontWeightProperty, TextElement.FontFamilyProperty, TextElement.BackgroundProperty, Block.PaddingProperty, Block.LineHeightProperty }) block.ClearValue(property);
			block.Margin = new Thickness(0, tight ? 1 : 5, 0, tight ? 1 : 11);
			int level = name.Length == 2 && name[0] == 'h' ? name[1] - '0' : 0;
			if (level > 0)
			{
				block.FontSize = new[] { 26.0, 21.0, 17.0, 15.0 }[level - 1];
				block.LineHeight = block.FontSize * 1.5;
				block.FontWeight = FontWeights.SemiBold;
				block.Margin = new Thickness(0, tight ? 2 : level < 3 ? 26 : 18, 0, tight ? 2 : 8);
			}
			if (name != "pre") return;
			block.FontFamily = Theme.Mono;
			block.FontSize = 13;
			block.LineHeight = 21;
			block.Background = Theme.Gray;
			block.Padding = new Thickness(14, 11, 14, 11);
			block.Margin = new Thickness(0, 6, 0, 14);
		}

		public static void Dress(List list)
		{
			var mark = Mark.Of(list);
			bool check = mark.Name == "ul" && mark.Shape.HasClass("check");
			list.MarkerStyle = check ? TextMarkerStyle.None : mark.Name == "ol" ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc;
			list.Padding = new Thickness(check ? 26 : 28, 0, 0, 0);
			list.MarkerOffset = 6;
		}

		/// <summary>끝낸 할 일은 흐리게 긋는다</summary>
		public static void Dress(ListItem item)
		{
			bool done = Mark.Of(item).Shape["data-done"] == "1";
			if (done) item.Foreground = Theme.Muted;
			else item.ClearValue(TextElement.ForegroundProperty);
			foreach (var paragraph in item.Blocks.OfType<Paragraph>())
			{
				if (done) paragraph.TextDecorations = TextDecorations.Strikethrough;
				else paragraph.ClearValue(System.Windows.Documents.Paragraph.TextDecorationsProperty);
			}
		}

		void Dress(Table table)
		{
			var line = Theme.Line;
			table.BorderBrush = line;
			table.BorderThickness = new Thickness(1, 1, 0, 0);
			var map = new CellMap(table);
			for (int i = 0; i < map.Width; i++) table.Columns.Add(new TableColumn());
			foreach (var spot in map.Spots)
			{
				var cell = spot.Cell;
				cell.RowSpan = spot.Height;
				cell.ColumnSpan = spot.Width;
				cell.BorderBrush = line;
				cell.BorderThickness = new Thickness(0, 0, 1, 1);
				cell.Padding = new Thickness(CellMap.PadX, CellMap.PadY, CellMap.PadX, CellMap.PadY);
				Dress(Mark.Of(table), cell, spot.Y, spot.X);
				if (!Paper || Mark.Of(table).Shape["data-number"] != "1" || spot.X > 0) continue;
				int number = map.Number(spot.Y);
				var first = cell.Blocks.FirstBlock as Paragraph;
				if (number == 0 || first == null) continue;
				var run = new Run(number + "  ") { Foreground = Theme.Muted, FontSize = 11 };
				if (first.Inlines.Count > 0) first.Inlines.InsertBefore(first.Inlines.FirstInline, run);
				else first.Inlines.Add(run);
			}
		}

		/// <summary>셀의 제목 모양, 정렬, 배경색</summary>
		public static void Dress(Mark table, TableCell cell, int y, int x)
		{
			var mark = Mark.Of(cell);
			bool head = Flow.IsHead(table, mark, y, x);
			if (head) cell.FontWeight = FontWeights.SemiBold;
			else cell.ClearValue(TextElement.FontWeightProperty);
			var back = Flow.Tone(mark.Shape["data-tone"]) ?? (head ? Theme.Window : null);
			if (back != null) cell.Background = back;
			else cell.ClearValue(TextElement.BackgroundProperty);
			string align = mark.Shape["data-align"];
			if (align == "right" || align == "center") cell.TextAlignment = align == "right" ? TextAlignment.Right : TextAlignment.Center;
			else cell.ClearValue(TableCell.TextAlignmentProperty);
			if (x == 0 && table.Shape["data-number"] == "1") cell.Padding = new Thickness(CellMap.PadX + 24, CellMap.PadY, CellMap.PadX, CellMap.PadY);
		}
	}

	/// <summary>문단과 표를 저장하는 HTML 로 바꾼다</summary>
	class FlowWriter
	{
		class Leaf
		{
			/// <summary>글. 줄바꿈과 그림이면 null</summary>
			public string Text;
			/// <summary>줄바꿈이나 그림의 태그</summary>
			public string Tag;
			/// <summary>여는 태그. 바깥 것이 앞에 온다</summary>
			public List<string> Open;
		}

		/// <summary>이 범위만 쓴다. null 이면 전부</summary>
		readonly TextPointer from, to;
		/// <summary>문단의 몇 번째 글자 앞에 넣을 표시</summary>
		readonly Dictionary<Paragraph, List<KeyValuePair<int, char>>> spots = new Dictionary<Paragraph, List<KeyValuePair<int, char>>>();
		readonly HashSet<Mark> spaced = new HashSet<Mark>();
		/// <summary>커서 표시를 넣지 않고 쓰는 중</summary>
		bool plain;

		public FlowWriter() { }

		public FlowWriter(TextPointer from, TextPointer to)
		{
			this.from = from;
			this.to = to;
		}

		/// <summary>쓸 때 이 자리에 글자를 끼운다</summary>
		public FlowWriter Point(TextPointer at, char sign)
		{
			var paragraph = at == null ? null : at.Paragraph;
			if (paragraph == null) return this;
			List<KeyValuePair<int, char>> list;
			if (!spots.TryGetValue(paragraph, out list)) spots[paragraph] = list = new List<KeyValuePair<int, char>>();
			list.Add(new KeyValuePair<int, char>(Place.Offset(paragraph, at), sign));
			return this;
		}

		bool Outside(TextElement element)
		{
			return from != null && (element.ElementEnd.CompareTo(from) <= 0 || element.ElementStart.CompareTo(to) >= 0);
		}

		/// <summary>가장 바깥 문단 하나. 앞뒤 공백도 쓴다</summary>
		public string Unit(Block block)
		{
			var mark = Mark.Of(block);
			string text = Write(block, "top");
			return mark == null || !spaced.Add(mark) ? text : mark.Before + text + mark.After;
		}

		/// <summary>place 는 놓인 곳(top, li, td, in)</summary>
		public string Write(IEnumerable<Block> blocks, string place)
		{
			var text = new StringBuilder();
			var bare = new List<Paragraph>();
			bool afterBare = false;
			Action flush = () =>
			{
				if (bare.Count == 1) text.Append(Write(bare[0], place));
				else if (bare.Count > 1) text.Append(Words(bare, false));
				afterBare = bare.Count > 0;
				bare.Clear();
			};
			foreach (var block in blocks.Where(b => !Outside(b) && !IsGhost(b)))
			{
				var paragraph = block as Paragraph;
				if (paragraph != null && IsBare(paragraph, place))
				{
					// 태그 없는 글이 이어지면 셀과 목록에서는 줄을 바꾸고, 다른 곳에서는 문단으로 나눈다
					if (place == "li" || place == "td") { bare.Add(paragraph); continue; }
					if (afterBare) text.Append("<p>").Append(Words(new List<Paragraph> { paragraph }, false)).Append("</p>");
					else text.Append(place == "top" ? Unit(paragraph) : Write(paragraph, place));
					afterBare = !afterBare;
					continue;
				}
				flush();
				afterBare = false;
				text.Append(place == "top" ? Unit(block) : Write(block, place));
			}
			flush();
			return text.ToString();
		}

		public static bool IsGhost(Block block)
		{
			var paragraph = block as Paragraph;
			return paragraph != null && paragraph.Tag is Mark && Mark.Of(paragraph).Ghost && Place.Length(paragraph) == 0;
		}

		static bool IsBare(Paragraph paragraph, string place)
		{
			var mark = Mark.Of(paragraph);
			if (place == "li" || place == "td") return mark == null || mark.Name == "";
			return mark != null && mark.Name == "" && (place != "top" || mark.Top && Place.Length(paragraph) > 0);
		}

		/// <summary>고치지 않은 것은 원문을 쓴다</summary>
		string Kept(Mark mark, Func<string> write)
		{
			if (from != null) return write();
			if (mark != null && mark.Source != null)
			{
				// 커서 표시만 빼고 쓴다. 안쪽 요소는 읽을 때처럼 원문을 그대로 써야 Written 과 견줄 수 있다
				bool before = plain;
				string text;
				plain = true;
				try { text = write(); }
				finally { plain = before; }
				if (text == mark.Written) return mark.Source;
			}
			return write();
		}

		public string Write(Block block, string place)
		{
			var mark = Mark.Of(block);
			return Kept(mark, () =>
			{
				var paragraph = block as Paragraph;
				if (paragraph != null)
				{
					string name = IsBare(paragraph, place) ? "" : mark == null || mark.Name == "" ? "p" : mark.Name;
					string words = Words(new List<Paragraph> { paragraph }, name == "pre");
					return name == "" ? words : mark != null && mark.Name == name ? Wrap(mark.Shape, words) : "<" + name + ">" + words + "</" + name + ">";
				}
				var list = block as List;
				if (list != null) return Wrap(mark == null ? new Node(list.MarkerStyle == TextMarkerStyle.Decimal ? "ol" : "ul") : mark.Shape, string.Concat(list.ListItems.Where(i => !Outside(i)).Select(Write)));
				var table = block as Table;
				if (table != null) return Wrap(mark.Shape, mark.Columns + Rows(table));
				var section = block as Section;
				if (section != null) return Wrap(mark == null ? new Node("div") : mark.Shape, Write(section.Blocks, "in"));
				return mark == null ? "" : Wrap(mark.Shape, "");
			});
		}

		static string Wrap(Node shape, string inner)
		{
			if (shape.Name == "") return inner;
			string text = shape.OuterHtml();
			return text.Insert(text.Length - shape.Name.Length - 3, inner);
		}

		public string Write(ListItem item)
		{
			var mark = Mark.Of(item);
			return Kept(mark, () => Wrap(mark == null ? new Node("li") : mark.Shape, Write(item.Blocks, "li")));
		}

		public string Write(TableCell cell)
		{
			var mark = Mark.Of(cell);
			return Kept(mark, () => Wrap(mark == null ? new Node("td") : mark.Shape, Write(cell.Blocks, "td")));
		}

		string Rows(Table table)
		{
			var text = new StringBuilder();
			Node open = null;
			foreach (var row in table.RowGroups.SelectMany(g => g.Rows).Where(r => !Outside(r)))
			{
				var mark = Mark.Of(row);
				var group = mark == null || mark.Group == null ? open ?? new Node("tbody") : mark.Group;
				if (group != open)
				{
					if (open != null) text.Append("</").Append(open.Name).Append('>');
					text.Append('<').Append(group.Name).Append('>');
					open = group;
				}
				text.Append("<tr>");
				foreach (var cell in row.Cells.Where(c => !Outside(c))) text.Append(Write(cell));
				text.Append("</tr>");
			}
			if (open != null) text.Append("</").Append(open.Name).Append('>');
			return text.ToString();
		}

		// ---- 글 ----

		static List<string> Open(Inline inline)
		{
			object weight = null, slant = null, line = null, font = null;
			Mark link = null;
			for (DependencyObject at = inline; at is Inline; at = ((Inline)at).Parent)
			{
				weight = weight ?? Local(at, TextElement.FontWeightProperty);
				slant = slant ?? Local(at, TextElement.FontStyleProperty);
				font = font ?? Local(at, TextElement.FontFamilyProperty);
				if (at is Hyperlink) link = Mark.Of((Hyperlink)at);
				else line = line ?? Local(at, Inline.TextDecorationsProperty);
			}
			var open = new List<string>();
			if (link != null) open.Add(link.Shape.OuterHtml().Replace("</a>", ""));
			if (font != null && ((FontFamily)font).Source == Theme.Mono.Source) open.Add("<code>");
			if (weight != null && ((FontWeight)weight).ToOpenTypeWeight() >= 700) open.Add((FontWeight)weight == Flow.Strong ? "<strong>" : "<b>");
			if (slant != null && (FontStyle)slant != FontStyles.Normal) open.Add((FontStyle)slant == FontStyles.Oblique ? "<em>" : "<i>");
			if (line != null && ((TextDecorationCollection)line).Any(d => d.Location == TextDecorationLocation.Underline)) open.Add("<u>");
			return open;
		}

		static object Local(DependencyObject element, DependencyProperty property)
		{
			object value = element.ReadLocalValue(property);
			return value == DependencyProperty.UnsetValue ? null : value;
		}

		IEnumerable<Leaf> Leaves(Paragraph paragraph, bool pre)
		{
			foreach (var inline in Place.Leaves(paragraph))
			{
				if (Outside(inline)) continue;
				var run = inline as Run;
				if (run == null)
				{
					var mark = Mark.Of(inline);
					bool line = inline is LineBreak;
					if (line) yield return new Leaf { Tag = Equals(inline.Tag, "\n") || pre && inline.Tag == null ? "\n" : "<br>", Open = Open(inline) };
					else if (mark != null) yield return new Leaf { Tag = mark.Shape.OuterHtml(), Open = Open(inline) };
					continue;
				}
				string text = run.Text;
				if (from != null)
				{
					int start = run.ContentStart.CompareTo(from) < 0 ? run.ContentStart.GetOffsetToPosition(from) : 0;
					int end = run.ContentEnd.CompareTo(to) > 0 ? run.ContentStart.GetOffsetToPosition(to) : text.Length;
					text = text.Substring(start, Math.Max(0, end - start));
				}
				if (text != "") yield return new Leaf { Text = text, Open = Open(run) };
			}
		}

		/// <summary>문단의 안쪽. 여러 문단이면 사이에서 줄을 바꾼다</summary>
		string Words(List<Paragraph> paragraphs, bool pre)
		{
			var text = new StringBuilder();
			var open = new List<string>();
			Action<List<string>> turn = next =>
			{
				int same = 0;
				while (same < open.Count && same < next.Count && open[same] == next[same]) same++;
				for (int i = open.Count - 1; i >= same; i--) text.Append("</").Append(Regex.Match(open[i], "[a-z]+").Value).Append('>');
				for (int i = same; i < next.Count; i++) text.Append(next[i]);
				open = next;
			};
			bool space = true, any = false, broke = false;
			for (int k = 0; k < paragraphs.Count; k++)
			{
				if (k > 0)
				{
					turn(new List<string>());
					text.Append("<br>");
					space = any = broke = true;
				}
				List<KeyValuePair<int, char>> signs;
				if (plain || !spots.TryGetValue(paragraphs[k], out signs)) signs = new List<KeyValuePair<int, char>>();
				int offset = 0;
				Action<bool> sign = rest =>
				{
					foreach (var s in signs.Where(s => rest ? s.Key >= offset : s.Key == offset).OrderBy(s => s.Value)) text.Append(s.Value);
				};
				var leaves = Leaves(paragraphs[k], pre).ToList();
				for (int n = 0; n < leaves.Count; n++)
				{
					var leaf = leaves[n];
					turn(leaf.Open);
					any = true;
					if (leaf.Text == null)
					{
						sign(false);
						text.Append(leaf.Tag);
						offset++;
						space = broke = leaf.Tag == "<br>" || leaf.Tag == "\n";
						continue;
					}
					bool last = n + 1 == leaves.Count || leaves[n + 1].Tag == "<br>" || leaves[n + 1].Tag == "\n";
					for (int i = 0; i < leaf.Text.Length; i++, offset++)
					{
						sign(false);
						char c = leaf.Text[i];
						// 이어진 공백과 줄 끝의 공백은 HTML 에서 사라지므로 nbsp 로 쓴다
						if (!pre && c == ' ' && (space || last && i == leaf.Text.Length - 1)) c = '\u00a0';
						space = c == ' ';
						if (c == '&') text.Append("&amp;");
						else if (c == '<') text.Append("&lt;");
						else if (c == '>') text.Append("&gt;");
						else if (c == '\u00a0') text.Append("&nbsp;");
						else if (c != '\r') text.Append(c);
					}
					broke = false;
				}
				if (leaves.Count > 0) turn(new List<string>());
				sign(true);
			}
			// 끝의 줄바꿈 하나는 화면에 보이지 않는다
			if (!any || broke) text.Append(pre && any ? "\n" : "<br>");
			// pre 의 첫 줄바꿈 글자는 다시 읽을 때 사라진다
			// 맨 앞에 커서 표시가 있으면 그 뒤의 글자를 본다
			int first = 0;
			while (first < text.Length && (text[first] == Merge.From || text[first] == Merge.To)) first++;
			if (pre && first < text.Length && text[first] == '\n') text.Remove(first, 1).Insert(first, "<br>");
			return text.ToString();
		}
	}

	/// <summary>문단 안의 자리. 글자, 줄바꿈, 그림을 하나로 센다</summary>
	static class Place
	{
		public static List<Inline> Leaves(Paragraph paragraph) { return Leaves(paragraph.Inlines).ToList(); }

		static IEnumerable<Inline> Leaves(InlineCollection inlines)
		{
			foreach (var inline in inlines)
			{
				var span = inline as Span;
				if (span == null) yield return inline;
				else foreach (var inner in Leaves(span.Inlines)) yield return inner;
			}
		}

		static int Length(Inline leaf) { return leaf is Run ? ((Run)leaf).Text.Length : 1; }

		public static int Length(Paragraph paragraph) { return Leaves(paragraph).Sum(l => Length(l)); }

		public static int Offset(Paragraph paragraph, TextPointer at)
		{
			int offset = 0;
			foreach (var leaf in Leaves(paragraph))
			{
				if (leaf.ElementEnd.CompareTo(at) <= 0) { offset += Length(leaf); continue; }
				if (leaf is Run && leaf.ContentStart.CompareTo(at) < 0) offset += leaf.ContentStart.GetOffsetToPosition(at);
				break;
			}
			return offset;
		}

		public static TextPointer At(Paragraph paragraph, int offset)
		{
			foreach (var leaf in Leaves(paragraph))
			{
				int length = Length(leaf);
				if (leaf is Run && offset <= length) return leaf.ContentStart.GetPositionAtOffset(offset);
				if (offset == 0) return leaf.ElementStart;
				offset -= length;
			}
			return paragraph.ContentEnd;
		}

		/// <summary>안에 있는 모든 문단. 문서에 나오는 순서다</summary>
		public static IEnumerable<Paragraph> Paragraphs(Block block)
		{
			if (block is Paragraph) return new[] { (Paragraph)block };
			if (block is Section) return ((Section)block).Blocks.SelectMany(Paragraphs);
			if (block is List) return ((List)block).ListItems.SelectMany(i => i.Blocks).SelectMany(Paragraphs);
			if (block is Table) return ((Table)block).RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells).SelectMany(c => c.Blocks).SelectMany(Paragraphs);
			return new Paragraph[0];
		}

		/// <summary>문단의 글. 줄바꿈은 \n, 그림은 한 글자로 센다</summary>
		public static string Text(Paragraph paragraph)
		{
			return string.Concat(Leaves(paragraph).Select(l => l is Run ? ((Run)l).Text : l is LineBreak ? "\n" : "\uFFFC"));
		}

		public static string Text(Block block) { return string.Join("\n", Paragraphs(block).Select(Text)); }

		/// <summary>감싸고 있는 요소 가운데 가장 가까운 것. 없으면 null</summary>
		public static T Around<T>(TextPointer at) where T : class { return at == null ? null : Up<T>(at.Parent); }

		public static T Up<T>(DependencyObject element) where T : class
		{
			for (; element is TextElement; element = ((TextElement)element).Parent) if (element is T) return element as T;
			return null;
		}
	}
}
