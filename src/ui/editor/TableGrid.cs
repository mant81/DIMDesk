using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Documents;

namespace DIMDesk
{
	/// <summary>표에서 고른 네모 범위</summary>
	class Area
	{
		public int Top, Left, Bottom, Right;
		public int Rows { get { return Bottom - Top + 1; } }
		public int Cols { get { return Right - Left + 1; } }

		public Area(int top, int left, int bottom, int right) { Top = top; Left = left; Bottom = bottom; Right = right; }

		public bool Has(int y, int x) { return y >= Top && y <= Bottom && x >= Left && x <= Right; }

		public int From(bool column) { return column ? Left : Top; }

		public int To(bool column) { return column ? Right : Bottom; }
	}

	/// <summary>화면의 표를 칸으로 읽은 것</summary>
	class CellMap
	{
		public const double PadX = 12, PadY = 7;

		public class Spot
		{
			public TableCell Cell;
			public int Y, X, Height, Width;
			public Area Area { get { return new Area(Y, X, Y + Height - 1, X + Width - 1); } }
		}

		public readonly List<Spot> Spots = new List<Spot>();
		public readonly int Width, Height;
		readonly List<List<Spot>> grid = new List<List<Spot>>();
		readonly Dictionary<TableCell, Spot> byCell = new Dictionary<TableCell, Spot>();
		readonly bool titled;

		public CellMap(Table table)
		{
			var rows = table.RowGroups.SelectMany(g => g.Rows).ToList();
			Height = rows.Count;
			for (int y = 0; y < Height; y++) grid.Add(new List<Spot>());
			for (int y = 0; y < Height; y++)
			{
				int x = 0;
				foreach (var cell in rows[y].Cells)
				{
					while (x < grid[y].Count && grid[y][x] != null) x++;
					var shape = Mark.Of(cell).Shape;
					var spot = new Spot { Cell = cell, Y = y, X = x, Height = Math.Min(Height - y, TableGrid.Span(shape, "rowspan")), Width = TableGrid.Span(shape, "colspan") };
					for (int i = y; i < y + spot.Height; i++)
					{
						while (grid[i].Count < x + spot.Width) grid[i].Add(null);
						for (int j = x; j < x + spot.Width; j++) grid[i][j] = spot;
					}
					Spots.Add(spot);
					byCell[cell] = spot;
					x += spot.Width;
				}
			}
			Width = Height == 0 ? 0 : grid.Max(r => r.Count);
			string head = Mark.Of(table).Shape["data-head"];
			titled = head == "1" || head == "" && Height > 0 && rows[0].Cells.All(c => Mark.Of(c).Name == "th");
		}

		/// <summary>빈 자리와 표 밖은 null</summary>
		public Spot At(int y, int x) { return y < 0 || y >= Height || x < 0 || x >= grid[y].Count ? null : grid[y][x]; }

		public Spot Of(TableCell cell)
		{
			Spot spot;
			return cell != null && byCell.TryGetValue(cell, out spot) ? spot : null;
		}

		/// <summary>첫 행이 제목인지</summary>
		public bool Titled { get { return titled; } }

		/// <summary>행 번호. 제목 행은 0</summary>
		public int Number(int y) { return titled ? y : y + 1; }
	}

	/// <summary>
	/// 표를 칸의 격자로 읽고 고친다. 병합한 셀은 차지하는 모든 칸에 들어 있다.
	/// 화면과 상관없이 저장하는 HTML 의 table 요소를 바꾼다. column 이 참이면 열, 거짓이면 행이다
	/// </summary>
	static class TableGrid
	{
		public const int MaxRows = 1000, MaxCols = 50;
		// 단위나 쉼표가 붙은 숫자도 숫자로 읽는다
		static readonly Regex Amount = new Regex(@"^([-+]?)[₩$€¥]?\s?([0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(\.[0-9]+)?\s?(?:%|원|개|명|건|일|시간|점)?$");
		static readonly CompareInfo Korean = new CultureInfo("ko-KR").CompareInfo;
		static readonly HashSet<string> InCell = Html.Set("b strong em i u ul ol li a br code"), InText = Html.Set("p h1 h2 h3 h4 ul ol li b strong em i u a br pre code hr"), Paragraphs = Html.Set("p h1 h2 h3 h4 ul ol pre");
		static readonly HashSet<string> Hidden = Html.Set("head style script title meta link template"), Breaking = Html.Set("p div h1 h2 h3 h4 h5 h6 tr");

		// ---- 읽기와 쓰기 ----

		public static int Span(Node cell, string name)
		{
			int value;
			return int.TryParse(cell[name], out value) ? Math.Max(1, Math.Min(1000, value)) : 1;
		}

		/// <summary>안에 든 표의 행은 빼고</summary>
		public static List<Node> Rows(Node table)
		{
			return table.Children.SelectMany(c => c.Name == "tr" ? new List<Node> { c } : c.Name == "thead" || c.Name == "tbody" || c.Name == "tfoot" ? c.Children : new List<Node>()).Where(r => r.Name == "tr").ToList();
		}

		public static Node Blank(string tag = "td")
		{
			var cell = new Node(tag);
			cell.Add("br");
			return cell;
		}

		public static List<List<Node>> Matrix(Node table)
		{
			var rows = Rows(table);
			var grid = rows.Select(r => new List<Node>()).ToList();
			for (int y = 0; y < rows.Count; y++)
			{
				int x = 0;
				foreach (var cell in rows[y].Children.Where(c => c.Name == "td" || c.Name == "th"))
				{
					while (x < grid[y].Count && grid[y][x] != null) x++;
					int width = Span(cell, "colspan");
					for (int i = y; i < Math.Min(rows.Count, y + Span(cell, "rowspan")); i++)
					{
						while (grid[i].Count < x + width) grid[i].Add(null);
						for (int j = x; j < x + width; j++) grid[i][j] = cell;
					}
					x += width;
				}
			}
			int all = grid.Max(r => r.Count);
			foreach (var row in grid)
			{
				while (row.Count < all) row.Add(null);
				for (int x = 0; x < all; x++) if (row[x] == null) row[x] = Blank();
			}
			return grid;
		}

		/// <summary>범위에 든 셀. 병합한 셀은 한 번만 나온다</summary>
		public static List<Node> Cells(List<List<Node>> grid, Area area)
		{
			return grid.Skip(area.Top).Take(area.Rows).SelectMany(r => r.Skip(area.Left).Take(area.Cols)).Distinct().ToList();
		}

		public static bool HasHead(Node table, List<List<Node>> grid) { return table.Has("data-head") ? table["data-head"] == "1" : grid[0].All(c => c.Name == "th"); }

		public static bool HasSide(Node table, List<List<Node>> grid) { return table.Has("data-side") ? table["data-side"] == "1" : grid.All(r => r[0].Name == "th") && !(grid.Count == 1 && grid[0].Count > 1 && grid[0].All(c => c.Name == "th")); }

		/// <summary>열 너비의 비율. 정하지 않았으면 null</summary>
		public static List<double> Widths(Node table)
		{
			var list = table.Children.Where(c => c.Name == "colgroup").SelectMany(c => c.Children).Where(c => c.Name == "col").Select(c =>
			{
				double value;
				return double.TryParse(c["width"].TrimEnd('%', ' '), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : 0;
			}).ToList();
			return list.Count > 0 && list.All(w => w > 0) ? list : null;
		}

		public static void SetWidths(Node table, IList<double> widths)
		{
			foreach (var old in table.Children.Where(c => c.Name == "colgroup").ToList()) old.Remove();
			if (widths == null) return;
			var group = table.Insert(0, new Node("colgroup"));
			foreach (double width in widths) group.Add("col")["width"] = (width * 100 / widths.Sum()).ToString("0.000", CultureInfo.InvariantCulture) + "%";
		}

		static void Spanned(Node cell, string name, int value)
		{
			if (value > 1) cell[name] = value.ToString();
			else cell.Unset(name);
		}

		/// <summary>격자를 표로 쓴다</summary>
		public static void Rebuild(Node table, List<List<Node>> grid)
		{
			var body = new Node("tbody");
			var seen = new Dictionary<Node, int[]>();
			for (int y = 0; y < grid.Count; y++)
			{
				var row = body.Add("tr");
				for (int x = 0; x < grid[y].Count; x++)
				{
					int[] at;
					if (!seen.TryGetValue(grid[y][x], out at))
					{
						seen[grid[y][x]] = new[] { y, x, 1, 1 };
						row.Add(grid[y][x]);
						continue;
					}
					at[2] = Math.Max(at[2], y - at[0] + 1);
					at[3] = Math.Max(at[3], x - at[1] + 1);
				}
			}
			foreach (var pair in seen)
			{
				Spanned(pair.Key, "rowspan", pair.Value[2]);
				Spanned(pair.Key, "colspan", pair.Value[3]);
			}
			var columns = table.Children.FirstOrDefault(c => c.Name == "colgroup");
			foreach (var child in table.Children.ToList()) child.Remove();
			if (columns != null && columns.Children.Count == grid[0].Count) table.Add(columns);
			table.Add(body);
		}

		/// <summary>줄을 바꿔도 첫 행과 첫 열의 제목 모양, 열 너비를 지킨다. order 는 새 열이 가리키는 이전 열이며 새로 만든 열은 -1</summary>
		static List<List<Node>> Reshape(Node table, Func<List<List<Node>>, List<List<Node>>> job, List<int> order = null)
		{
			var grid = Matrix(table);
			bool head = HasHead(table, grid), side = HasSide(table, grid);
			HashSet<Node> oldRow = new HashSet<Node>(grid[0]), oldCol = new HashSet<Node>(grid.Select(r => r[0]));
			var widths = Widths(table);
			var next = job(grid);
			HashSet<Node> row = new HashSet<Node>(next[0]), col = new HashSet<Node>(next.Select(r => r[0]));
			if (head)
			{
				foreach (var cell in row) cell.Name = "th";
				foreach (var cell in oldRow.Where(c => !row.Contains(c) && !(side && col.Contains(c)))) cell.Name = "td";
			}
			if (side)
			{
				foreach (var cell in col) cell.Name = "th";
				foreach (var cell in oldCol.Where(c => !col.Contains(c) && !(head && row.Contains(c)))) cell.Name = "td";
			}
			if (order != null && widths != null) SetWidths(table, order.Select(i => i < 0 || i >= widths.Count ? widths.Average() : widths[i]).ToList());
			Rebuild(table, next);
			return next;
		}

		// ---- 줄 ----

		/// <summary>병합한 셀이 걸쳐 있으면 줄을 옮길 수 없다</summary>
		public static bool Movable(List<List<Node>> grid, bool column, int from = 0)
		{
			return grid.Skip(from).SelectMany(r => r).All(c => Span(c, column ? "colspan" : "rowspan") == 1);
		}

		static IEnumerable<int> Range(int from, int to) { return Enumerable.Range(from, Math.Max(0, to - from)); }

		public static void Insert(Node table, bool column, int at, int count = 1)
		{
			int width = Matrix(table)[0].Count;
			Reshape(table, grid =>
			{
				if (column)
				{
					var tags = grid.Select(r => width > 1 && r.All(c => c.Name == "th") ? "th" : "td").ToList();
					for (int k = 0; k < count; k++)
						for (int y = 0; y < grid.Count; y++) grid[y].Insert(at, at > 0 && at < grid[y].Count && grid[y][at] == grid[y][at - 1] ? grid[y][at] : Blank(tags[y]));
				}
				else
				{
					var tags = Range(0, width).Select(j => grid.Count > 1 && grid.All(r => r[j].Name == "th") ? "th" : "td").ToList();
					for (int k = 0; k < count; k++) grid.Insert(at, tags.Select((tag, j) => at > 0 && at < grid.Count && grid[at - 1][j] == grid[at][j] ? grid[at][j] : Blank(tag)).ToList());
				}
				return grid;
			}, column ? Range(0, at).Concat(Enumerable.Repeat(-1, count)).Concat(Range(at, width)).ToList() : null);
		}

		/// <summary>모두 지우게 되면 거짓. 그때는 표를 지운다</summary>
		public static bool Remove(Node table, bool column, int from, int to)
		{
			var now = Matrix(table);
			int all = column ? now[0].Count : now.Count, count = to - from + 1;
			if (count >= all) return false;
			Reshape(table, grid =>
			{
				if (column) foreach (var row in grid) row.RemoveRange(from, count);
				else grid.RemoveRange(from, count);
				return grid;
			}, column ? Range(0, all).Where(j => j < from || j > to).ToList() : null);
			return true;
		}

		static List<List<Node>> Order(List<List<Node>> grid, bool column, List<int> order)
		{
			return column ? grid.Select(r => order.Select(j => r[j]).ToList()).ToList() : order.Select(i => grid[i]).ToList();
		}

		/// <summary>from~to 줄을 dest 번째 경계로 옮기고 옮긴 자리를 돌려준다. 옮기지 않았으면 -1</summary>
		public static int Move(Node table, bool column, int from, int to, int dest)
		{
			var grid = Matrix(table);
			int all = column ? grid[0].Count : grid.Count;
			if (dest < 0 || dest > all || dest >= from && dest <= to + 1 || !Movable(grid, column)) return -1;
			var rest = Range(0, all).Where(i => i < from || i > to).ToList();
			int at = dest > to ? dest - (to - from + 1) : dest;
			var order = rest.Take(at).Concat(Range(from, to + 1)).Concat(rest.Skip(at)).ToList();
			Reshape(table, g => Order(g, column, order), column ? order : null);
			return at;
		}

		public static bool Duplicate(Node table, bool column, int from, int to)
		{
			var now = Matrix(table);
			if (!Movable(now, column)) return false;
			int all = column ? now[0].Count : now.Count, count = to - from + 1;
			var order = Range(0, to + 1).Concat(Range(from, to + 1)).Concat(Range(to + 1, all)).ToList();
			Reshape(table, grid =>
			{
				var twin = new Dictionary<Node, Node>();
				Func<Node, int, Node> pick = (cell, k) =>
				{
					if (k <= to || k > to + count) return cell;
					Node copy;
					if (!twin.TryGetValue(cell, out copy)) twin[cell] = copy = cell.Clone();
					return copy;
				};
				return column ? grid.Select(r => order.Select((j, k) => pick(r[j], k)).ToList()).ToList() : order.Select((i, k) => grid[i].Select(c => pick(c, k)).ToList()).ToList();
			}, column ? order : null);
			return true;
		}

		/// <summary>숫자가 아니면 NaN</summary>
		public static double Number(string text)
		{
			var match = Amount.Match(text.Trim());
			return match.Success ? double.Parse(match.Groups[1].Value + match.Groups[2].Value.Replace(",", "") + match.Groups[3].Value, CultureInfo.InvariantCulture) : double.NaN;
		}

		static int Compare(string a, string b)
		{
			double x = Number(a), y = Number(b);
			if (!double.IsNaN(x) && !double.IsNaN(y)) return x.CompareTo(y);
			// 글 안의 숫자는 크기로 견준다
			Func<string, string> pad = s => Regex.Replace(s, "[0-9]+", m => m.Value.PadLeft(20, '0'));
			return Korean.Compare(pad(a), pad(b));
		}

		/// <summary>제목 행을 빼고 한 열의 값으로 정렬한다. 병합한 셀이 있으면 하지 않는다</summary>
		public static bool Sort(Node table, int column, bool descending)
		{
			var now = Matrix(table);
			int head = HasHead(table, now) ? 1 : 0;
			if (!Movable(now, false, head)) return false;
			Reshape(table, grid =>
			{
				var rows = grid.Skip(head).Select(r => new { Row = r, Text = Text(r[column]).Trim() }).ToList();
				var by = Comparer<string>.Create((a, b) => descending ? -Compare(a, b) : Compare(a, b));
				// 빈칸은 방향과 관계없이 아래에 둔다
				return grid.Take(head).Concat(rows.OrderBy(r => r.Text == "").ThenBy(r => r.Text, by).Select(r => r.Row)).ToList();
			});
			return true;
		}

		// ---- 셀 ----

		static void Fill(Node cell, Node source)
		{
			foreach (var child in cell.Children.ToList()) child.Remove();
			foreach (var child in source.Children) cell.Add(child.Clone());
			if (cell.Children.Count == 0) cell.Add("br");
		}

		public static void Clear(Node table, Area area)
		{
			foreach (var cell in Cells(Matrix(table), area)) Fill(cell, Blank());
		}

		public static void Paint(Node table, Area area, string name, string value)
		{
			foreach (var cell in Cells(Matrix(table), area))
			{
				if (value == null) cell.Unset(name);
				else cell[name] = value;
			}
		}

		public static void Merge(Node table, Area area)
		{
			Reshape(table, grid =>
			{
				var cells = Cells(grid, area);
				var full = cells.Where(c => Text(c).Trim() != "" || c.Find("img").Count > 0).ToList();
				var joined = new Node("td");
				foreach (var cell in full)
				{
					if (joined.Children.Count > 0) joined.Add("br");
					foreach (var child in cell.Children) joined.Add(child.Clone());
				}
				Fill(cells[0], joined);
				for (int y = area.Top; y <= area.Bottom; y++) for (int x = area.Left; x <= area.Right; x++) grid[y][x] = cells[0];
				return grid;
			});
		}

		public static void Split(Node table, Area area)
		{
			Reshape(table, grid =>
			{
				HashSet<Node> chosen = new HashSet<Node>(Cells(grid, area)), seen = new HashSet<Node>();
				foreach (var row in grid)
				{
					for (int x = 0; x < row.Count; x++)
					{
						if (!seen.Add(row[x]) && chosen.Contains(row[x])) row[x] = Blank(row[x].Name);
					}
				}
				return grid;
			});
		}

		/// <summary>격자를 고른 셀부터 채운다. 모자란 행과 열은 늘린다. 채운 범위를 돌려준다</summary>
		public static Area Fill(Node table, Area area, List<List<Node>> source)
		{
			if (source.Count == 1 && source[0].Count == 1)
			{
				foreach (var cell in Cells(Matrix(table), area)) Fill(cell, source[0][0]);
				return area;
			}
			var now = Matrix(table);
			int rows = area.Top + source.Count - now.Count, cols = area.Left + source[0].Count - now[0].Count;
			if (rows > 0) Insert(table, false, now.Count, rows);
			if (cols > 0) Insert(table, true, now[0].Count, cols);
			var target = Matrix(table);
			HashSet<Node> used = new HashSet<Node>(), written = new HashSet<Node>();
			for (int y = 0; y < source.Count; y++)
				for (int x = 0; x < source[0].Count; x++)
				{
					Node from = source[y][x], to = target[area.Top + y][area.Left + x];
					bool again = !used.Add(from);
					if (!written.Add(to)) continue;
					Fill(to, again ? Blank() : from);
					if (from["data-align"] != "") to["data-align"] = from["data-align"];
				}
			return new Area(area.Top, area.Left, area.Top + source.Count - 1, area.Left + source[0].Count - 1);
		}

		// ---- 글 ----

		/// <summary>화면에 보이는 글. 줄은 \n 으로 나눈다</summary>
		public static string Text(Node cell)
		{
			var text = new StringBuilder();
			Collect(cell, text);
			return text.ToString().Replace('\u00a0', ' ').TrimEnd('\n');
		}

		static void Collect(Node node, StringBuilder text)
		{
			Action line = () => { if (text.Length > 0 && text[text.Length - 1] != '\n') text.Append('\n'); };
			foreach (var child in node.Children)
			{
				if (child.Name == null) { text.Append(Regex.Replace(child.Value, "[ \t\r\n]+", " ")); continue; }
				if (child.Name == "br") { text.Append('\n'); continue; }
				if (child.IsBlock) line();
				Collect(child, text);
				if (child.IsBlock) line();
			}
		}

		static string Quoted(string text, char separator) { return text.IndexOfAny(new[] { separator, '"', '\n' }) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text; }

		/// <summary>엑셀에 붙일 글. 병합한 셀의 글은 첫 칸에만 쓴다</summary>
		public static string Lines(List<List<Node>> grid, char separator = '\t', Func<Node, string> read = null)
		{
			var seen = new HashSet<Node>();
			return string.Join("\r\n", grid.Select(r => string.Join(separator.ToString(), r.Select(c => seen.Add(c) ? Quoted((read ?? Text)(c), separator) : ""))));
		}

		public static string Csv(Node table)
		{
			// 엑셀이 글을 수식으로 실행하지 않게 한다
			return Lines(Matrix(table), ',', c =>
			{
				string value = Text(c);
				return Regex.IsMatch(value, "^[=+\\-@\t]") && double.IsNaN(Number(value)) ? "'" + value : value;
			});
		}

		/// <summary>격자의 일부로 새 표를 만든다. 원래 셀은 그대로 둔다</summary>
		public static Node Part(List<List<Node>> grid, Area area)
		{
			var twin = new Dictionary<Node, Node>();
			var table = new Node("table");
			Rebuild(table, grid.Skip(area.Top).Take(area.Rows).Select(r => r.Skip(area.Left).Take(area.Cols).Select(c =>
			{
				Node copy;
				if (!twin.TryGetValue(c, out copy)) twin[c] = copy = c.Clone();
				return copy;
			}).ToList()).ToList());
			return table;
		}

		public static List<List<string>> Split(string text, char separator)
		{
			var rows = new List<List<string>> { new List<string>() };
			var value = new StringBuilder();
			bool quote = false;
			text = Regex.Replace(text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n'), "\n\\z", "");
			for (int k = 0; k < text.Length; k++)
			{
				char c = text[k];
				if (quote)
				{
					if (c != '"') value.Append(c);
					else if (k + 1 < text.Length && text[k + 1] == '"') { value.Append('"'); k++; }
					else quote = false;
				}
				else if (c == '"' && value.Length == 0) quote = true;
				else if (c == separator || c == '\n')
				{
					rows[rows.Count - 1].Add(value.ToString());
					value.Clear();
					if (c == '\n') rows.Add(new List<string>());
				}
				else value.Append(c);
			}
			rows[rows.Count - 1].Add(value.ToString());
			return rows;
		}

		public static Node TextCell(string text)
		{
			var cell = new Node("td");
			foreach (string line in text.Split('\n'))
			{
				if (cell.Children.Count > 0) cell.Add("br");
				if (line != "") cell.AddText(line);
			}
			return cell.Children.Count == 0 ? Blank() : cell;
		}

		public static List<List<Node>> TextGrid(List<List<string>> rows)
		{
			int width = rows.Max(r => r.Count);
			return rows.Select(r => Range(0, width).Select(x => TextCell(x < r.Count ? r[x] : "")).ToList()).ToList();
		}

		/// <summary>CSV 나 TSV 파일. 내용이 없으면 null</summary>
		public static List<List<Node>> ReadFile(byte[] bytes)
		{
			string text;
			// 한글 엑셀의 CSV 는 UTF-8 이 아닐 수 있다
			try { text = new UTF8Encoding(false, true).GetString(bytes); }
			catch (DecoderFallbackException) { text = Encoding.GetEncoding(949).GetString(bytes); }
			if (text.TrimStart('\uFEFF').Trim() == "") return null;
			string line = text.Split('\n')[0];
			return TextGrid(Split(text, line.Contains("\t") ? '\t' : line.Contains(";") && !line.Contains(",") ? ';' : ','));
		}

		// ---- 붙여넣기: 엑셀, 구글 시트, 웹 페이지의 표 ----

		/// <summary>허용하지 않는 태그는 껍질만 벗기고 글은 남긴다</summary>
		static void Unwrap(Node from, Node to, HashSet<string> keep)
		{
			for (int i = 0; i < from.Children.Count; i++)
			{
				var child = from.Children[i];
				if (child.Name == null)
				{
					if (!child.Data) to.AddText(Regex.Replace(child.Value, "[ \t\r\n]+", " "));
				}
				else if (keep.Contains(child.Name))
				{
					var copy = new Node(child.Name);
					copy.Attributes.AddRange(child.Attributes);
					Unwrap(child, copy, keep);
					to.Add(copy);
				}
				else if (!Hidden.Contains(child.Name))
				{
					Unwrap(child, to, keep);
					if (Breaking.Contains(child.Name) && child.InnerText() != "" && from.Children.Skip(i + 1).Any(n => n.Name != null || n.Value.Trim() != "")) to.Add("br");
				}
			}
		}

		static Node ForeignCell(Node source)
		{
			var inner = new Node("div");
			Unwrap(source, inner, InCell);
			var cell = new Node(source.Name);
			foreach (var child in Html.Fragment(Sanitizer.Clean(inner.InnerHtml()).Trim()).Children.ToList()) cell.Add(child);
			if (cell.Children.Count == 0) cell.Add("br");
			string align = source["data-align"];
			if (align == "") align = Regex.Match(source["style"], @"text-align\s*:\s*(\w+)").Groups[1].Value;
			if (align == "") align = source["align"];
			if (Regex.IsMatch(align, "^(left|center|right)$")) cell["data-align"] = align;
			if (source["data-tone"] != "") cell["data-tone"] = source["data-tone"];
			return cell;
		}

		static List<List<Node>> ForeignGrid(Node table)
		{
			var made = new Dictionary<Node, Node>();
			return Matrix(table).Select(r => r.Select(c =>
			{
				Node cell;
				if (!made.TryGetValue(c, out cell)) made[c] = cell = ForeignCell(c);
				return cell;
			}).ToList()).ToList();
		}

		/// <summary>붙여넣는 내용이 표 하나이면 그 격자, 아니면 null</summary>
		public static List<List<Node>> Pasted(string html, string text)
		{
			if (html.Contains("<t"))
			{
				var body = Html.Document(html).Children[1];
				var tables = body.Find("table");
				if (tables.Count == 1 && Rows(tables[0]).Any(HasCell))
				{
					var table = tables[0];
					table.Remove();
					if (body.InnerText() == "") return ForeignGrid(table);
				}
			}
			// 들여쓴 글이나 코드가 표가 되지 않게, 모든 줄의 칸 수가 같을 때만 표로 본다
			if (!text.Contains("\t")) return null;
			var rows = Split(text, '\t');
			return rows[0].Count > 1 && rows.All(r => r.Count == rows[0].Count) && rows.Any(r => r[0].Trim() != "") ? TextGrid(rows) : null;
		}

		public static bool TooBig(List<List<Node>> grid) { return grid.Count > MaxRows || grid[0].Count > MaxCols; }

		/// <summary>글과 표가 섞인 내용을 표와 제목, 목록을 살려 옮긴 본문. 표가 없으면 null, 너무 큰 표가 있으면 빈 글자</summary>
		public static string Mixed(string html)
		{
			var body = Html.Document(html).Children[1];
			var tables = body.Find("table").Where(t => Rows(t).Any(HasCell) && !Inside(t, "table")).ToList();
			if (tables.Count == 0) return null;
			if (tables.Any(t => TooBig(Matrix(t)))) return "";
			var made = new Queue<Node>();
			foreach (var table in tables)
			{
				var next = new Node("table");
				Rebuild(next, ForeignGrid(table));
				made.Enqueue(next);
				var parent = table.Parent;
				int at = parent.Children.IndexOf(table);
				table.Remove();
				parent.Insert(at, new Node("hr").Set("data-table", "1"));
			}
			var plain = new Node("div");
			Unwrap(body, plain, InText);
			Node box = new Node("div"), line = null;
			foreach (var node in plain.Children.ToList())
			{
				if (node.Name == "hr")
				{
					if (node.Has("data-table")) box.Add(made.Dequeue());
					line = null;
				}
				else if (node.Name != null && Paragraphs.Contains(node.Name))
				{
					// 문단 안에 들어 있던 표는 문단 뒤로 뺀다
					var inner = node.Find("hr");
					box.Add(node);
					foreach (var mark in inner)
					{
						if (mark.Has("data-table")) box.Add(made.Dequeue());
						mark.Remove();
					}
					line = null;
				}
				else
				{
					// 굵은 글씨 같은 서식 안에 들어 있던 표도 잃지 않고 그 글 뒤로 뺀다
					var inner = node.Name == null ? new List<Node>() : node.Find("hr").Where(m => m.Has("data-table")).ToList();
					foreach (var mark in inner) mark.Remove();
					if (line != null || node.Name != null && node.Name != "br" && node.InnerText() != "" || node.Name == null && node.Value.Trim() != "") (line = line ?? box.Add("p")).Add(node);
					foreach (var mark in inner) box.Add(made.Dequeue());
					if (inner.Count > 0) line = null;
				}
			}
			var clean = Html.Fragment(Sanitizer.Clean(box.InnerHtml()));
			foreach (var empty in clean.Children.Where(c => c.Name == "p" && c.InnerText() == "").ToList()) empty.Remove();
			return clean.InnerHtml();
		}

		/// <summary>셀이 하나도 없는 줄은 표로 만들 수 없다</summary>
		static bool HasCell(Node row) { return row.Children.Any(c => c.Name == "td" || c.Name == "th"); }

		static bool Inside(Node node, string name)
		{
			for (node = node.Parent; node != null; node = node.Parent) if (node.Name == name) return true;
			return false;
		}

		/// <summary>붙여넣은 격자로 만든 새 표. 첫 행이 모두 글이면 제목으로 본다</summary>
		public static Node Create(List<List<Node>> grid)
		{
			var first = grid[0].Distinct().ToList();
			bool head = grid.Count > 1 && (first.All(c => c.Name == "th") || first.All(c => Text(c).Trim() != "" && double.IsNaN(Number(Text(c)))) && !grid.All(r => r[0].Name == "th"));
			var table = new Node("table");
			Rebuild(table, grid);
			table["data-head"] = head ? "1" : "0";
			return table;
		}

		/// <summary>빈 표</summary>
		public static Node Create(int rows, int cols, bool head)
		{
			var table = new Node("table");
			Rebuild(table, Range(0, rows).Select(y => Range(0, cols).Select(x => Blank(y == 0 && head ? "th" : "td")).ToList()).ToList());
			return table;
		}

		/// <summary>열 너비를 글 길이에 맞춘다. measure 는 한 줄의 너비</summary>
		public static void Fit(Node table, Func<string, double> measure)
		{
			var grid = Matrix(table);
			var widths = Range(0, grid[0].Count).Select(x => grid.Select((r, y) => new { Cell = r[x], First = y == 0 || grid[y - 1][x] != r[x] })
				.Where(c => c.First && Span(c.Cell, "colspan") == 1)
				.Select(c => Text(c.Cell).Split('\n').Max(l => measure(l)) + CellMap.PadX * 2 + 5).DefaultIfEmpty(56).Max()).ToList();
			SetWidths(table, widths.Select(w => Math.Min(420, Math.Max(56, w))).ToList());
		}
	}
}
