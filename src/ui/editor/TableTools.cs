using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DIMDesk
{
	/// <summary>본문 표를 다루는 손: 셀 고르기, 손잡이와 끌기, 도구와 메뉴, 키보드, 복사와 붙여넣기. column 이 참이면 열, 거짓이면 행이다</summary>
	class TableTools
	{
		const double Near = 6, Least = 38;

		class Drag
		{
			public Editor.Lines Lines;
			public bool Column, Movable;
			public int From, To, Line;
			/// <summary>놓을 경계. 아직 끌지 않았으면 -1</summary>
			public int Dest = -1;
			public double Start;
			public FrameworkElement Handle;
		}

		class Resize
		{
			public Editor.Lines Lines;
			public int Line;
			public double Start;
			public double[] Widths, Next;
		}

		readonly Editor editor;
		readonly Border bar;
		readonly Canvas grips = new Canvas();
		readonly Rectangle mark = new Rectangle { Fill = Theme.Accent, IsHitTestVisible = false, Visibility = Visibility.Collapsed }, head = new Rectangle { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
		/// <summary>고르기 시작한 칸과 끝 칸</summary>
		int anchorY, anchorX, endY, endX;
		Table hover;
		string shown;
		CellMap.Spot dragged;
		bool moved, quiet;
		Drag drag;
		Resize resize;

		/// <summary>고른 셀이 있는 표. 없으면 null</summary>
		public Table Current { get; private set; }
		/// <summary>보이는 표들</summary>
		public List<Editor.Lines> Seen { get; private set; }

		public TableTools(Editor editor)
		{
			this.editor = editor;
			Seen = new List<Editor.Lines>();
			bar = new Border { Background = Theme.Panel, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(3), Visibility = Visibility.Collapsed };
			AutomationProperties.SetName(bar, "표 편집");
			foreach (UIElement part in new UIElement[] { head, grips, mark, bar }) editor.Over.Children.Add(part);
			var box = editor.Box;
			box.PreviewMouseLeftButtonDown += OnDown;
			box.PreviewMouseMove += OnMove;
			box.PreviewMouseLeftButtonUp += (s, e) => Finish();
			box.LostMouseCapture += (s, e) => Finish();
			box.MouseLeave += (s, e) => { if (resize == null) box.ClearValue(FrameworkElement.CursorProperty); };
			box.PreviewMouseRightButtonDown += OnRight;
		}

		// ---- 고르기 ----

		CellMap Map { get { return new CellMap(Current); } }

		/// <summary>고른 네모. 병합한 셀이 걸치면 그 셀까지다</summary>
		public Area Picked
		{
			get
			{
				var map = Map;
				CellMap.Spot a = map.At(anchorY, anchorX), b = map.At(endY, endX);
				Area x = a == null ? new Area(anchorY, anchorX, anchorY, anchorX) : a.Area, y = b == null ? new Area(endY, endX, endY, endX) : b.Area;
				return new Area(Math.Min(x.Top, y.Top), Math.Min(x.Left, y.Left), Math.Max(x.Bottom, y.Bottom), Math.Max(x.Right, y.Right));
			}
		}

		/// <summary>셀을 둘 이상 골랐는지</summary>
		public bool Ranged
		{
			get
			{
				if (Current == null || anchorY == endY && anchorX == endX) return false;
				var map = Map;
				return map.At(anchorY, anchorX) != map.At(endY, endX);
			}
		}

		public List<TableCell> Chosen()
		{
			if (Current == null) return new List<TableCell>();
			var area = Picked;
			var map = Map;
			return Enumerable.Range(area.Top, area.Rows).SelectMany(y => Enumerable.Range(area.Left, area.Cols).Select(x => map.At(y, x))).Where(s => s != null).Distinct().Select(s => s.Cell).ToList();
		}

		/// <summary>끌고 있어 다른 사람의 변경을 잠시 미뤄야 하는지</summary>
		public bool Busy { get { return drag != null || resize != null || moved; } }

		public void End()
		{
			Current = null;
			shown = null;
			editor.Refresh();
		}

		public void Pick(Table table, int y, int x, bool extend = false)
		{
			if (editor.ReadOnly) return;
			if (!extend || Current != table)
			{
				Current = table;
				anchorY = y;
				anchorX = x;
			}
			endY = y;
			endX = x;
			shown = null;
			editor.Refresh();
		}

		/// <summary>범위를 고르고 첫 셀에 커서를 둔다</summary>
		public void Pick(Table table, Area area)
		{
			var map = new CellMap(table);
			int top = Math.Min(area.Top, map.Height - 1), left = Math.Min(area.Left, map.Width - 1);
			Put(map, top, left);
			Pick(table, top, left);
			Pick(table, Math.Min(area.Bottom, map.Height - 1), Math.Min(area.Right, map.Width - 1), true);
		}

		void Put(CellMap map, int y, int x)
		{
			var spot = map.At(y, x) ?? map.Spots[0];
			quiet = true;
			editor.Caret(spot.Cell.ContentStart);
			quiet = false;
		}

		void Focus(Table table, int y, int x)
		{
			Pick(table, new Area(y, x, y, x));
			editor.Show(editor.Box.CaretPosition);
		}

		public void PickLines(bool column, int from, int to)
		{
			var map = Map;
			Pick(Current, column ? new Area(0, from, map.Height - 1, to) : new Area(from, 0, to, map.Width - 1));
		}

		public void PickAll() { PickLines(false, 0, Map.Height - 1); }

		/// <summary>커서가 옮겨 간 셀을 고른다. 셀을 넘어 고른 글은 셀 단위로 바꾼다</summary>
		public void Follow()
		{
			if (quiet || editor.ReadOnly || moved) return;
			var selection = editor.Box.Selection;
			TableCell start = Place.Around<TableCell>(selection.Start), end = Place.Around<TableCell>(selection.IsEmpty ? selection.Start : selection.End);
			var table = Place.Up<Table>(start);
			if (start == null || end == null || table != Place.Up<Table>(end))
			{
				if (Current != null && selection.IsEmpty) End();
				return;
			}
			var map = new CellMap(table);
			CellMap.Spot from = map.Of(start), to = map.Of(end);
			if (from == null || to == null) return;
			if (from != to)
			{
				Put(map, from.Y, from.X);
				Pick(table, from.Y, from.X);
				Pick(table, to.Y, to.X, true);
			}
			else if (selection.IsEmpty && (Current != table || map.At(anchorY, anchorX) != from)) Pick(table, from.Y, from.X);
		}

		/// <summary>글을 쓰기 시작하면 범위는 풀고 첫 셀에 쓴다</summary>
		public void Type()
		{
			if (Ranged) Pick(Current, anchorY, anchorX);
		}

		/// <summary>다른 사람의 변경으로 표가 새로 그려져도 선택을 이어 간다. 고른 자리가 달라졌을 수 있으면 놓는다</summary>
		public Action Hold()
		{
			if (Current == null) return () => { };
			Func<string> texts = () => string.Join("\n", Chosen().Select(c => new FlowWriter().Write(c)));
			var old = Current;
			bool ranged = Ranged;
			var map = Map;
			string before = texts();
			int at = Tables().IndexOf(old);
			return () =>
			{
				if (old.Parent != null && Tables().Contains(old)) return;
				var next = Tables().ElementAtOrDefault(at);
				Current = null;
				if (!ranged) { Follow(); return; }
				if (next == null) return;
				var now = new CellMap(next);
				if (now.Height != map.Height || now.Width != map.Width) return;
				Current = next;
				if (texts() != before) End();
			};
		}

		List<Table> Tables() { return editor.Box.Document.Blocks.OfType<Table>().ToList(); }

		// ---- 바꾸기 ----

		/// <summary>표를 HTML 로 고쳐 다시 그린다. job 은 고를 범위를 돌려준다. null 이면 고른 자리를 그대로 둔다</summary>
		public void Edit(Func<Node, Area> job)
		{
			editor.Record(() =>
			{
				var node = Html.Fragment(editor.Source(Current)).Children[0];
				var now = new Area(anchorY, anchorX, endY, endX);
				var area = job(node);
				var next = editor.Swap(Current, node);
				if (area != null) { Pick(next, area); return; }
				Put(new CellMap(next), anchorY, anchorX);
				Pick(next, now.Top, now.Left);
				Pick(next, now.Bottom, now.Right, true);
			});
		}

		public void Insert(bool column, int at, int count = 1)
		{
			int y = anchorY, x = anchorX;
			Edit(node =>
			{
				TableGrid.Insert(node, column, at, count);
				return column ? new Area(y, at, y, at) : new Area(at, x, at, x);
			});
			editor.Show(editor.Box.CaretPosition);
		}

		public void Remove(bool column, int from, int to)
		{
			bool left = true;
			Edit(node =>
			{
				left = TableGrid.Remove(node, column, from, to);
				return !left ? null : column ? new Area(0, from, 0, from) : new Area(from, 0, from, 0);
			});
			if (!left) RemoveTable();
			else editor.Say((column ? "열" : "행") + " " + (to - from + 1) + "개를 삭제했습니다.");
		}

		public void RemoveTable()
		{
			var table = Current;
			editor.Record(() =>
			{
				End();
				editor.Erase(table);
			});
			editor.Say("표를 삭제했습니다.");
		}

		/// <summary>from~to 줄을 dest 번째 경계로 옮긴다</summary>
		public void Move(bool column, int from, int to, int dest)
		{
			var grid = TableGrid.Matrix(Html.Fragment(editor.Source(Current)).Children[0]);
			int all = column ? grid[0].Count : grid.Count;
			if (!TableGrid.Movable(grid, column)) { editor.Warn("병합한 셀을 분할하면 옮길 수 있습니다"); return; }
			if (dest < 0 || dest > all || dest >= from && dest <= to + 1) return;
			Edit(node => { int at = TableGrid.Move(node, column, from, to, dest); return Whole(node, column, at, at + to - from); });
		}

		static Area Whole(Node node, bool column, int from, int to)
		{
			var grid = TableGrid.Matrix(node);
			return column ? new Area(0, from, grid.Count - 1, to) : new Area(from, 0, to, grid[0].Count - 1);
		}

		public void Paint(string name, string value)
		{
			var area = Picked;
			Edit(node => { TableGrid.Paint(node, area, name, value); return null; });
		}

		void Clear(Area area) { Edit(node => { TableGrid.Clear(node, area); return null; }); }

		static double Measure(string text)
		{
			return new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 16, Theme.Text, 1).WidthIncludingTrailingWhitespace;
		}

		void SetWidths(IList<double> widths)
		{
			var holder = new Node("table");
			TableGrid.SetWidths(holder, widths);
			editor.Record(() =>
			{
				var next = Mark.Of(Current).With("", null);
				next.Columns = holder.InnerHtml();
				Current.Tag = next;
			});
		}

		/// <summary>도구와 메뉴의 단추가 부르는 이름</summary>
		public void Act(string name)
		{
			if (Current == null || editor.ReadOnly) return;
			var area = Picked;
			var map = Map;
			bool rows = area.Left == 0 && area.Right == map.Width - 1;
			switch (name)
			{
				case "rowAbove": Insert(false, area.Top, area.Rows); break;
				case "rowBelow": Insert(false, area.Bottom + 1, area.Rows); break;
				case "colLeft": Insert(true, area.Left, area.Cols); break;
				case "colRight": Insert(true, area.Right + 1, area.Cols); break;
				case "dropRows": Remove(false, area.Top, area.Bottom); break;
				case "dropCols": Remove(true, area.Left, area.Right); break;
				case "drop": Remove(!rows, rows ? area.Top : area.Left, rows ? area.Bottom : area.Right); break;
				case "merge": Edit(node => { TableGrid.Merge(node, area); return new Area(area.Top, area.Left, area.Top, area.Left); }); break;
				case "split": Edit(node => { TableGrid.Split(node, area); return new Area(area.Top, area.Left, area.Top, area.Left); }); break;
				case "clear": Clear(area); break;
				case "sortUp":
				case "sortDown": Edit(node => { TableGrid.Sort(node, area.Left, name == "sortDown"); return Whole(node, true, area.Left, area.Left); }); break;
				case "copyRows":
				case "copyCols":
					bool column = name == "copyCols";
					Edit(node => { TableGrid.Duplicate(node, column, area.From(column), area.To(column)); return Whole(node, column, area.To(column) + 1, area.To(column) * 2 + 1 - area.From(column)); });
					break;
				case "fit": Edit(node => { TableGrid.Fit(node, Measure); return null; }); break;
				case "even": SetWidths(null); break;
				case "all": PickAll(); break;
				case "copy": PickAll(); editor.Copy(); break;
				case "remove": RemoveTable(); break;
				case "head":
				case "side":
				case "number":
				case "fixed": Toggle(name); break;
				default: throw new ArgumentException(name);
			}
		}

		bool IsOn(string name)
		{
			var shape = Mark.Of(Current).Shape;
			if (name == "fixed") return shape.Has("width");
			if (name == "number") return shape["data-number"] == "1";
			if (shape.Has("data-" + name)) return shape["data-" + name] == "1";
			var map = Map;
			return name == "head" ? map.Titled : map.Spots.Where(s => s.X == 0).All(s => Mark.Of(s.Cell).Name == "th");
		}

		void Toggle(string name)
		{
			bool on = IsOn(name);
			double width = Math.Round(Current.Columns.Sum(c => c.Width.Value) + 1);
			Edit(node =>
			{
				if (name != "fixed") node["data-" + name] = on ? "0" : "1";
				else if (on) node.Unset("width");
				else node["width"] = width.ToString(System.Globalization.CultureInfo.InvariantCulture);
				return null;
			});
		}

		// ---- 메뉴 ----

		/// <summary>mode 는 행, 열, 셀, 표</summary>
		public ContextMenu Menu(string mode)
		{
			var menu = new ContextMenu();
			AutomationProperties.SetName(menu, mode);
			var area = Picked;
			var map = Map;
			Action<string, string, bool, string> add = (text, act, on, gesture) =>
			{
				var item = Theme.Item(text, () => Act(act), gesture);
				item.IsEnabled = on;
				menu.Items.Add(item);
			};
			Action rule = () => menu.Items.Add(new Separator());
			if (mode == "표")
			{
				foreach (var toggle in new[] { new[] { "head", "첫 행을 제목으로" }, new[] { "side", "첫 열을 제목으로" }, new[] { "number", "행 번호 표시" }, new[] { "fixed", "표 너비 고정" } })
				{
					add(toggle[1], toggle[0], true, null);
					((MenuItem)menu.Items[menu.Items.Count - 1]).IsChecked = IsOn(toggle[0]);
				}
				rule();
				add("열 너비를 내용에 맞추기", "fit", true, null);
				add("열 너비 똑같이", "even", Mark.Of(Current).Columns != "", null);
				rule();
				add("표 전체 선택", "all", true, "Ctrl+A");
				add("표 복사 (엑셀에 붙여넣기)", "copy", true, null);
				menu.Items.Add(Theme.Item("CSV로 저장...", () => { if (Csv != null) Csv(TableGrid.Csv(Html.Fragment(editor.Source(Current)).Children[0])); }));
				rule();
				add("표 삭제", "remove", true, null);
				return menu;
			}
			if (mode == "셀")
			{
				var tones = new MenuItem { Header = "배경색" };
				string tone = Mark.Of(Chosen()[0]).Shape["data-tone"];
				foreach (var pair in Tones)
				{
					var item = Theme.Item(pair.Value, () => Paint("data-tone", pair.Key));
					item.IsChecked = tone == (pair.Key ?? "");
					tones.Items.Add(item);
				}
				menu.Items.Add(tones);
				foreach (var pair in Aligns) menu.Items.Add(Theme.Item(pair.Value, () => Paint("data-align", pair.Key)));
				rule();
				add("아래에 행 추가", "rowBelow", true, "Ctrl+Enter");
				add("오른쪽에 열 추가", "colRight", true, null);
				rule();
				add("내용 지우기", "clear", true, Ranged ? "Delete" : null);
				add("행 삭제", "dropRows", true, null);
				add("열 삭제", "dropCols", true, null);
				return menu;
			}
			bool column = mode == "열";
			string name = column ? "열" : "행";
			int count = column ? area.Cols : area.Rows, from = area.From(column), to = area.To(column), all = column ? map.Width : map.Height;
			string many = count > 1 ? " " + count + "개" : "";
			bool free = map.Spots.All(s => (column ? s.Width : s.Height) == 1);
			if (column)
			{
				bool can = count == 1 && map.Spots.Where(s => !map.Titled || s.Y > 0).All(s => s.Height == 1);
				add("오름차순 정렬", "sortUp", can, null);
				add("내림차순 정렬", "sortDown", can, null);
				rule();
			}
			add((column ? "왼쪽에 열" : "위에 행") + many + " 추가", column ? "colLeft" : "rowAbove", true, null);
			add((column ? "오른쪽에 열" : "아래에 행") + many + " 추가", column ? "colRight" : "rowBelow", true, !column && count == 1 ? "Ctrl+Enter" : null);
			add(name + " 복제", column ? "copyCols" : "copyRows", free, null);
			rule();
			var back = Theme.Item(column ? "왼쪽으로 이동" : "위로 이동", () => Move(column, from, to, from - 1), column ? null : "Alt+↑");
			back.IsEnabled = free && from > 0;
			menu.Items.Add(back);
			var forth = Theme.Item(column ? "오른쪽으로 이동" : "아래로 이동", () => Move(column, from, to, to + 2), column ? null : "Alt+↓");
			forth.IsEnabled = free && to + 1 < all;
			menu.Items.Add(forth);
			rule();
			menu.Items.Add(Theme.Item("내용 지우기", () => { PickLines(column, from, to); Act("clear"); }));
			add(name + many + " 삭제", column ? "dropCols" : "dropRows", true, null);
			return menu;
		}

		/// <summary>CSV 로 저장할 글을 받는다</summary>
		public event Action<string> Csv;

		static readonly KeyValuePair<string, string>[] Tones = { Pair(null, "기본"), Pair("gray", "회색"), Pair("sand", "노랑"), Pair("peach", "살구") };
		static readonly KeyValuePair<string, string>[] Aligns = { Pair("left", "왼쪽 정렬"), Pair("center", "가운데 정렬"), Pair("right", "오른쪽 정렬") };

		static KeyValuePair<string, string> Pair(string key, string value) { return new KeyValuePair<string, string>(key, value); }

		// ---- 그리기 ----

		static string Short(double value) { return value.ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture); }

		/// <summary>고른 숫자의 합계와 평균. 숫자가 둘보다 적으면 빈 글자</summary>
		public string Sum()
		{
			var cells = Ranged ? Chosen() : new List<TableCell>();
			var values = cells.Select(c => TableGrid.Number(string.Join("\n", c.Blocks.Select(Place.Text)).Replace('\u00a0', ' '))).Where(v => !double.IsNaN(v)).ToList();
			return values.Count < 2 ? "" : "합계 " + Short(values.Sum()) + "　평균 " + Short(values.Average());
		}

		void Draw(string key)
		{
			if (shown == key) return;
			shown = key;
			var area = Picked;
			var map = Map;
			var cells = new HashSet<TableCell>(Chosen());
			var row = new StackPanel { Orientation = Orientation.Horizontal };
			Action<UIElement> put = e => row.Children.Add(e);
			Action rule = () => put(new Border { Width = 1, Background = Theme.Line, Margin = new Thickness(4, 3, 4, 3) });
			Action<string, string, string> tool = (text, name, act) =>
			{
				var button = Theme.Flat(text, () => Act(act));
				button.ToolTip = name;
				AutomationProperties.SetName(button, name);
				put(button);
			};
			var size = Theme.Note(area.Rows + " × " + area.Cols);
			size.Margin = new Thickness(6, 0, 6, 0);
			size.VerticalAlignment = VerticalAlignment.Center;
			put(size);
			string sum = Sum();
			if (sum != "")
			{
				var note = Theme.Label(sum, 12);
				note.VerticalAlignment = VerticalAlignment.Center;
				note.Margin = new Thickness(4, 0, 6, 0);
				put(note);
			}
			rule();
			string align = Mark.Of(cells.First()).Shape["data-align"], tone = Mark.Of(cells.First()).Shape["data-tone"];
			foreach (var pair in Aligns)
			{
				var button = Theme.IconButton(pair.Key == "left" ? "\uE8E4" : pair.Key == "center" ? "\uE8E3" : "\uE8E2", pair.Value, () => Paint("data-align", pair.Key), 13);
				if (pair.Key == (align == "" ? "left" : align)) button.Background = Theme.Soft;
				put(button);
			}
			rule();
			foreach (var pair in Tones)
			{
				var button = Theme.Flat("", () => Paint("data-tone", pair.Key));
				button.Content = new Ellipse { Width = 15, Height = 15, Fill = Flow.Tone(pair.Key) ?? Theme.Panel, Stroke = (pair.Key ?? "") == tone ? Theme.Accent : Theme.Line, StrokeThickness = (pair.Key ?? "") == tone ? 2 : 1 };
				button.ToolTip = pair.Value + " 배경";
				AutomationProperties.SetName(button, pair.Value + " 배경");
				put(button);
			}
			rule();
			bool closed = map.Spots.All(s => !cells.Contains(s.Cell) || s.Y >= area.Top && s.X >= area.Left && s.Area.Bottom <= area.Bottom && s.Area.Right <= area.Right);
			if (closed && cells.Count > 1) tool("셀 병합", "셀 병합", "merge");
			if (map.Spots.Any(s => cells.Contains(s.Cell) && s.Height + s.Width > 2)) tool("분할", "셀 분할", "split");
			bool rows = area.Left == 0 && area.Right == map.Width - 1, cols = area.Top == 0 && area.Bottom == map.Height - 1;
			if (cols && area.Cols == 1 && map.Height > 1)
			{
				tool("정렬 ↑", "오름차순 정렬", "sortUp");
				tool("정렬 ↓", "내림차순 정렬", "sortDown");
			}
			if (rows != cols) tool(rows ? "행 삭제" : "열 삭제", rows ? "행 삭제" : "열 삭제", "drop");
			foreach (string mode in new[] { "행", "열", "셀", "표" })
			{
				Button button = null;
				button = Theme.Flat(mode + " ⌄", () => Dialogs.Popup(Menu(mode), button));
				AutomationProperties.SetName(button, mode + " 메뉴");
				put(button);
			}
			put(Theme.IconButton("\uE711", "표 도구 닫기", End, 10));
			bar.Child = row;
			// 도구를 눌러도 본문의 커서가 남게 한다
			foreach (var button in row.Children.OfType<Button>()) button.Focusable = false;
		}

		static T At<T>(T element, double x, double y, double width, double height) where T : FrameworkElement
		{
			Canvas.SetLeft(element, x);
			Canvas.SetTop(element, y);
			element.Width = Math.Max(0, width);
			element.Height = Math.Max(0, height);
			return element;
		}

		/// <summary>배치가 끝난 뒤 손잡이와 도구를 제자리에 놓는다</summary>
		public void Draw()
		{
			if (Current != null && Current.Parent == null) End();
			Seen = editor.Grids();
			if (drag != null) return;
			var view = editor.View;
			DrawHead(view);
			var lines = Seen.FirstOrDefault(l => l.Table == (Current ?? hover));
			grips.Children.Clear();
			mark.Visibility = Visibility.Collapsed;
			bool on = lines != null && !editor.ReadOnly;
			bar.Visibility = on && Current != null ? Visibility.Visible : Visibility.Collapsed;
			if (!on) return;
			DrawGrips(lines, view);
			if (Current == null) return;
			Draw(string.Join(",", anchorY, anchorX, endY, endX, Current.GetHashCode(), Sum()));
			bar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			var all = lines.All;
			var cell = lines.Map.At(endY, endX) == null ? all : lines.Of(lines.Map.At(endY, endX).Area);
			double height = bar.DesiredSize.Height, top = Math.Max(view.Top, Math.Min(view.Bottom - height - 6, all.Bottom + 22));
			// 긴 표에서는 도구가 화면 아래에 머문다. 고른 셀을 가리면 셀 위로 올린다
			if (top < cell.Bottom && top + height > cell.Top && cell.Top - height - 6 > view.Top) top = cell.Top - height - 6;
			Canvas.SetLeft(bar, Math.Max(view.Left, Math.Min(all.Left, view.Right - bar.DesiredSize.Width - 5)));
			Canvas.SetTop(bar, top);
		}

		/// <summary>긴 표를 내려도 제목 행이 보이게 한다</summary>
		void DrawHead(Rect view)
		{
			var lines = Seen.FirstOrDefault(l => l.Map.Titled && l.Ys[0] < view.Top && l.Ys[l.Ys.Length - 1] > view.Top + (l.Ys[1] - l.Ys[0]) * 2);
			head.Visibility = lines == null ? Visibility.Collapsed : Visibility.Visible;
			if (lines == null) return;
			var row = new Rect(new Point(lines.Xs[0] - 1, lines.Ys[0] - 1), new Point(lines.Xs[lines.Xs.Length - 1], lines.Ys[1]));
			head.Fill = new VisualBrush(editor.Box) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = row, Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
			At(head, row.X, view.Top, row.Width, row.Height);
		}

		void DrawGrips(Editor.Lines lines, Rect view)
		{
			var all = lines.All;
			foreach (bool column in new[] { false, true })
			{
				var edges = column ? lines.Xs : lines.Ys;
				double low = column ? view.Left : view.Top, high = column ? view.Right : view.Bottom;
				// 표의 위쪽이 화면 밖이면 열 손잡이는 그리지 않는다
				if (column && (all.Top < view.Top + 2 || all.Top > view.Bottom)) continue;
				double side = column ? all.Top - 13 : Math.Max(all.Left, view.Left) - (all.Left - view.Left > 13 ? 13 : 5);
				var area = Current == lines.Table ? Picked : null;
				bool whole = area != null && (column ? area.Top == 0 && area.Bottom == lines.Map.Height - 1 : area.Left == 0 && area.Right == lines.Map.Width - 1);
				for (int i = 0; i + 1 < edges.Length; i++)
				{
					double from = Math.Max(edges[i], low), to = Math.Min(edges[i + 1], high);
					if (to - from < 6) continue;
					bool chosen = whole && i >= area.From(column) && i <= area.To(column);
					var grip = new Border { Background = chosen ? Theme.Accent : Theme.Line, CornerRadius = new CornerRadius(3), Cursor = Cursors.Hand, ToolTip = i + 1 + (column ? "열" : "행") + " 선택, 끌어서 이동" };
					int line = i;
					grip.MouseLeftButtonDown += (s, e) => { StartDrag(lines, column, line, grip, e); };
					grip.MouseMove += (s, e) => MoveDrag(e);
					grip.MouseLeftButtonUp += (s, e) => EndDrag(true);
					grip.LostMouseCapture += (s, e) => EndDrag(false);
					grip.MouseRightButtonUp += (s, e) =>
					{
						e.Handled = true;
						if (!chosen) { Current = lines.Table; PickLines(column, line, line); }
						Dialogs.Popup(Menu(column ? "열" : "행"), null);
					};
					grips.Children.Add(column ? At(grip, from + 1, side, to - from - 2, 8) : At(grip, side, from + 1, 8, to - from - 2));
				}
				for (int i = 0; i < edges.Length; i++)
				{
					if (edges[i] < low - 1 || edges[i] > high + 1) continue;
					int at = i;
					var add = Plus(column ? "여기에 열 추가" : "여기에 행 추가", lines, column, at, 9);
					add.Opacity = 0;
					add.MouseEnter += (s, e) => { add.Opacity = 1; ShowLine(lines, column, at); };
					add.MouseLeave += (s, e) => { add.Opacity = 0; mark.Visibility = Visibility.Collapsed; };
					grips.Children.Add(column ? At(add, edges[i] - 7, side - 5, 14, 14) : At(add, side - 3, edges[i] - 7, 14, 14));
				}
			}
			if (all.Bottom > view.Top && all.Bottom < view.Bottom - 18) grips.Children.Add(At(Plus("맨 아래에 행 추가", lines, false, lines.Map.Height, 10), Math.Max(all.Left, view.Left), all.Bottom + 3, Math.Min(all.Right, view.Right) - Math.Max(all.Left, view.Left), 14));
			double top = Math.Max(all.Top, view.Top), bottom = Math.Min(all.Bottom, view.Bottom);
			if (all.Right + 16 <= view.Right && bottom - top > 16) grips.Children.Add(At(Plus("맨 오른쪽에 열 추가", lines, true, lines.Map.Width, 10), all.Right + 3, top, 13, bottom - top));
		}

		Button Plus(string name, Editor.Lines lines, bool column, int at, double size)
		{
			var button = Theme.IconButton("\uE710", name, () =>
			{
				if (Current != lines.Table) Pick(lines.Table, 0, 0);
				Insert(column, at);
			}, size);
			button.Focusable = false;
			button.Padding = new Thickness();
			button.MinWidth = button.MinHeight = 0;
			button.Background = Theme.Band;
			return button;
		}

		void ShowLine(Editor.Lines lines, bool column, int at)
		{
			var all = lines.All;
			if (column) At(mark, lines.Xs[at] - 1, all.Top, 2, all.Height);
			else At(mark, all.Left, lines.Ys[at] - 1, all.Width, 2);
			mark.Visibility = Visibility.Visible;
		}

		// ---- 마우스 ----

		void StartDrag(Editor.Lines lines, bool column, int line, FrameworkElement grip, MouseButtonEventArgs e)
		{
			e.Handled = true;
			int from = line, to = line;
			if (Current == lines.Table)
			{
				var area = Picked;
				if ((column ? area.Rows == lines.Map.Height : area.Cols == lines.Map.Width) && line >= area.From(column) && line <= area.To(column))
				{
					from = area.From(column);
					to = area.To(column);
				}
			}
			var at = e.GetPosition(editor.Box);
			drag = new Drag { Lines = lines, Column = column, Line = line, From = from, To = to, Start = column ? at.X : at.Y, Handle = grip, Movable = lines.Map.Spots.All(s => (column ? s.Width : s.Height) == 1) };
			grip.CaptureMouse();
		}

		void MoveDrag(MouseEventArgs e)
		{
			if (drag == null) return;
			var point = e.GetPosition(editor.Box);
			double at = drag.Column ? point.X : point.Y;
			if (drag.Dest < 0 && Math.Abs(at - drag.Start) < 5) return;
			if (!drag.Movable) { drag.Handle.Cursor = Cursors.No; drag.Dest = int.MaxValue; return; }
			editor.Edge(point);
			var edges = drag.Column ? drag.Lines.Xs : drag.Lines.Ys;
			drag.Dest = Enumerable.Range(0, edges.Length).OrderBy(i => Math.Abs(edges[i] - at)).First();
			ShowLine(drag.Lines, drag.Column, drag.Dest);
		}

		void EndDrag(bool done)
		{
			var was = drag;
			if (was == null) return;
			drag = null;
			was.Handle.ReleaseMouseCapture();
			mark.Visibility = Visibility.Collapsed;
			editor.Refresh();
			if (!done) return;
			if (was.Dest >= 0)
			{
				Current = was.Lines.Table;
				if (!was.Movable) editor.Warn("병합한 셀을 분할하면 옮길 수 있습니다");
				else Move(was.Column, was.From, was.To, was.Dest);
				return;
			}
			ClickLine(was.Lines.Table, was.Column, was.Line, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
		}

		/// <summary>줄 고르기. extend 는 이어서 고른다</summary>
		public void ClickLine(Table table, bool column, int line, bool extend)
		{
			int from = extend && Current == table ? column ? anchorX : anchorY : line;
			Current = table;
			PickLines(column, Math.Min(from, line), Math.Max(from, line));
		}

		Editor.Lines Under(Point at) { return Seen.LastOrDefault(l => { var all = l.All; all.Inflate(3, 0); return all.Contains(at); }); }

		/// <summary>끌어서 너비를 바꿀 열 경계. 없으면 -1. 표의 오른쪽 끝은 아니다</summary>
		static int Boundary(Editor.Lines lines, Point at)
		{
			if (lines == null) return -1;
			int line = Array.FindIndex(lines.Xs, x => Math.Abs(x - at.X) <= Near);
			if (line <= 0 || line >= lines.Map.Width) return -1;
			int y = Array.FindLastIndex(lines.Ys, v => v <= at.Y);
			// 병합한 셀의 가운데는 경계가 아니다
			return lines.Map.At(y, line - 1) == lines.Map.At(y, line) ? -1 : line;
		}

		void OnDown(object sender, MouseButtonEventArgs e)
		{
			if (e.Handled || editor.ReadOnly) return;
			var at = e.GetPosition(editor.Box);
			var lines = Under(at);
			int line = Boundary(lines, at);
			if (line >= 0)
			{
				e.Handled = true;
				if (e.ClickCount == 2)
				{
					Pick(lines.Table, 0, 0);
					Act("fit");
					return;
				}
				var widths = lines.Table.Columns.Select(c => c.Width.Value).ToArray();
				resize = new Resize { Lines = lines, Line = line, Start = at.X, Widths = widths, Next = widths };
				End();
				editor.Box.CaptureMouse();
				return;
			}
			var spot = lines == null ? null : lines.At(at);
			if (spot == null) return;
			if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && Current == lines.Table)
			{
				e.Handled = true;
				Pick(Current, spot.Y, spot.X, true);
				return;
			}
			Pick(lines.Table, spot.Y, spot.X);
			dragged = spot;
		}

		/// <summary>양옆 열의 너비를 함께 바꾼다</summary>
		static double[] Resized(double[] widths, int line, double delta)
		{
			delta = Math.Max(Least - widths[line - 1], Math.Min(widths[line] - Least, delta));
			return widths.Select((w, i) => i == line - 1 ? w + delta : i == line ? w - delta : w).ToArray();
		}

		void OnMove(object sender, MouseEventArgs e)
		{
			var at = e.GetPosition(editor.Box);
			if (resize != null)
			{
				e.Handled = true;
				resize.Next = Resized(resize.Widths, resize.Line, at.X - resize.Start);
				for (int i = 0; i < resize.Next.Length; i++) resize.Lines.Table.Columns[i].Width = new GridLength(resize.Next[i]);
				return;
			}
			var lines = Under(at);
			if (dragged != null && e.LeftButton == MouseButtonState.Pressed)
			{
				if (moved) { e.Handled = true; editor.Edge(at); }
				var spot = lines == null || lines.Table != Current ? null : lines.At(at);
				if (spot == null || !moved && spot.Cell == dragged.Cell) return;
				if (!moved) Put(Map, anchorY, anchorX);
				moved = e.Handled = true;
				Pick(Current, spot.Y, spot.X, true);
				return;
			}
			if (editor.ReadOnly || e.LeftButton == MouseButtonState.Pressed) return;
			if (Boundary(lines, at) >= 0) editor.Box.Cursor = Cursors.SizeWE;
			else editor.Box.ClearValue(FrameworkElement.CursorProperty);
			// 표에 올리면 고르기 전에도 손잡이를 보여 준다
			var next = lines == null ? null : lines.Table;
			if (Current != null || next == hover) return;
			hover = next;
			editor.Refresh();
		}

		void Finish()
		{
			dragged = null;
			moved = false;
			var was = resize;
			if (was == null) return;
			resize = null;
			editor.Box.ReleaseMouseCapture();
			if (was.Next == was.Widths) return;
			SetWidth(was.Lines.Table, was.Next);
		}

		void SetWidth(Table table, double[] widths)
		{
			Current = table;
			SetWidths(widths);
			End();
		}

		/// <summary>열 경계를 delta 만큼 옮긴다. line 은 왼쪽에서 센 경계</summary>
		public void MoveBoundary(Table table, int line, double delta) { SetWidth(table, Resized(table.Columns.Select(c => c.Width.Value).ToArray(), line, delta)); }

		void OnRight(object sender, MouseButtonEventArgs e)
		{
			if (editor.ReadOnly) return;
			var at = e.GetPosition(editor.Box);
			var lines = Under(at);
			var spot = lines == null ? null : lines.At(at);
			if (spot == null || !Ranged || lines.Table != Current || !Picked.Has(spot.Y, spot.X)) return;
			e.Handled = true;
			var area = Picked;
			bool rows = area.Cols == lines.Map.Width, cols = area.Rows == lines.Map.Height;
			Dialogs.Popup(Menu(rows && !cols ? "행" : cols && !rows ? "열" : "셀"), null);
		}

		// ---- 키보드 ----

		/// <summary>커서가 셀 안의 첫 줄이나 마지막 줄에 있는지</summary>
		bool OnEdge(TableCell cell, bool down)
		{
			var now = editor.Box.CaretPosition.GetCharacterRect(LogicalDirection.Forward);
			var end = (down ? cell.ContentEnd.GetInsertionPosition(LogicalDirection.Backward) : cell.ContentStart.GetInsertionPosition(LogicalDirection.Forward)).GetCharacterRect(LogicalDirection.Forward);
			return now.IsEmpty || end.IsEmpty || Math.Abs(end.Top - now.Top) < now.Height / 2;
		}

		static string TextOf(TableCell cell) { return string.Join("\n", cell.Blocks.Select(Place.Text)).Trim(); }

		public bool Press(Key key, ModifierKeys mods)
		{
			if (key == Key.Escape)
			{
				if (Current == null) return false;
				End();
				return true;
			}
			var box = editor.Box;
			var cell = Place.Around<TableCell>(box.CaretPosition);
			var table = Place.Up<Table>(cell);
			if (editor.ReadOnly || table == null) return false;
			bool ctrl = mods.HasFlag(ModifierKeys.Control), shift = mods.HasFlag(ModifierKeys.Shift), alt = mods.HasFlag(ModifierKeys.Alt);
			var map = new CellMap(table);
			var spot = map.Of(cell);
			if (spot == null) return false;
			if (Current != table) Pick(table, spot.Y, spot.X);
			int dy = key == Key.Up ? -1 : key == Key.Down ? 1 : 0, dx = key == Key.Left ? -1 : key == Key.Right ? 1 : 0;
			if (key == Key.Tab && !ctrl)
			{
				var next = map.Spots.ElementAtOrDefault(map.Spots.IndexOf(spot) + (shift ? -1 : 1));
				if (next != null) Focus(table, next.Y, next.X);
				else if (!shift)
				{
					Insert(false, map.Height);
					Focus(Current, map.Height, 0);
				}
				return true;
			}
			if (ctrl && key == Key.Enter)
			{
				Pick(table, spot.Y, spot.X);
				Act("rowBelow");
				return true;
			}
			if (ctrl && key == Key.A)
			{
				// 한 번 누르면 셀의 글, 한 번 더 누르면 표 전체, 그다음은 본문 전체
				if (Chosen().Count == map.Spots.Count && map.Spots.Count > 1) return false;
				string text = TextOf(cell);
				if (Ranged || text == "" || editor.Quote == text) PickAll();
				else box.Selection.Select(cell.ContentStart.GetInsertionPosition(LogicalDirection.Forward), cell.ContentEnd.GetInsertionPosition(LogicalDirection.Backward));
				return true;
			}
			if (alt && dy != 0)
			{
				var area = Picked;
				Move(false, area.Top, area.Bottom, dy < 0 ? area.Top - 1 : area.Bottom + 2);
				return true;
			}
			if (Ranged && dy + dx != 0)
			{
				if (!shift) { Pick(table, spot.Y, spot.X); return false; }
				// 줄마다 칸 수가 다른 표는 끝 자리에 셀이 없을 수 있다
				var last = map.At(endY, endX);
				if (last == null) return true;
				var end = last.Area;
				var next = map.At(dy > 0 ? end.Bottom + 1 : end.Top + dy, dx > 0 ? end.Right + 1 : end.Left + dx);
				if (next == null) return true;
				Pick(table, next.Y, next.X, true);
				editor.Show(next.Cell.ContentStart);
				return true;
			}
			if (dy != 0 && !ctrl && OnEdge(cell, dy > 0))
			{
				// 위아래로는 늘 같은 열로 옮긴다
				var next = map.At(dy > 0 ? spot.Area.Bottom + 1 : spot.Y - 1, spot.X);
				if (next == null) return false;
				if (!shift) { Focus(table, next.Y, next.X); return true; }
				Put(map, spot.Y, spot.X);
				Pick(table, spot.Y, spot.X);
				Pick(table, next.Y, next.X, true);
				return true;
			}
			if (Ranged && (key == Key.Delete || key == Key.Back))
			{
				Act("clear");
				return true;
			}
			return false;
		}

		// ---- 복사와 붙여넣기 ----

		/// <summary>고른 셀들. 셀을 둘 이상 고르지 않았으면 null</summary>
		public DataObject Copy()
		{
			if (!Ranged) return null;
			var grid = TableGrid.Matrix(Html.Fragment(editor.Source(Current)).Children[0]);
			var area = Picked;
			string text = TableGrid.Lines(grid.Skip(area.Top).Take(area.Rows).Select(r => r.Skip(area.Left).Take(area.Cols).ToList()).ToList());
			return Clips.Make(text, TableGrid.Part(grid, area).OuterHtml());
		}

		bool Refuse()
		{
			editor.Warn("표는 " + TableGrid.MaxRows + "행 " + TableGrid.MaxCols + "열까지 넣을 수 있습니다. 더 큰 자료는 파일로 첨부하세요.");
			return true;
		}

		/// <summary>표로 처리했으면 참. 거짓이면 글로 붙인다</summary>
		public bool Paste(string html, string text)
		{
			var grid = TableGrid.Pasted(html, text);
			if (grid != null && TableGrid.TooBig(grid)) return Refuse();
			var cell = Place.Around<TableCell>(editor.Box.CaretPosition);
			if (cell != null)
			{
				var table = Place.Up<Table>(cell);
				if (Current != table)
				{
					var spot = new CellMap(table).Of(cell);
					Pick(table, spot.Y, spot.X);
				}
				if (grid == null && Ranged) grid = new List<List<Node>> { new List<Node> { TableGrid.TextCell(text.Trim().Replace("\r\n", "\n")) } };
				if (grid == null || grid.Count * grid[0].Count == 1 && !Ranged) return false;
				var area = Picked;
				Edit(node => TableGrid.Fill(node, area, grid));
				return true;
			}
			if (grid != null)
			{
				if (grid.Count * grid[0].Count == 1) return false;
				Create(grid);
				return true;
			}
			string mixed = html.Contains("<t") ? TableGrid.Mixed(html) : null;
			if (mixed == null) return false;
			if (mixed == "") return Refuse();
			editor.Insert(mixed, true);
			editor.Say("표와 글을 넣었습니다.");
			return true;
		}

		/// <summary>붙여넣은 표나 CSV 를 새 표로 넣는다</summary>
		public bool Create(List<List<Node>> grid)
		{
			if (TableGrid.TooBig(grid)) return !Refuse();
			var node = TableGrid.Create(grid);
			if (grid[0].Count > 3) TableGrid.Fit(node, Measure);
			Add(node);
			editor.Say(grid.Count + "행 × " + grid[0].Count + "열 표를 넣었습니다.");
			return true;
		}

		/// <summary>빈 표를 넣는다</summary>
		public void Create(int rows, int cols, bool head) { Add(TableGrid.Create(rows, cols, head)); }

		void Add(Node node)
		{
			var added = editor.Insert(node.OuterHtml(), true);
			if (added.Count > 0) Pick((Table)added[0], new Area(0, 0, 0, 0));
		}
	}
}
