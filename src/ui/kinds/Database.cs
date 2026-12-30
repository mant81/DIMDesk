using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace DIMDesk
{
	/// <summary>데이터베이스. 열 종류가 있는 표, 거르기와 정렬, 선택 열 기준 보드</summary>
	[Kind("database")]
	class DatabaseEditor : BoardEditor
	{
		/// <summary>표의 칸 하나. 입력칸의 Tag 에 넣어 두고 다시 그린 뒤 같은 칸을 찾는다</summary>
		class Cell
		{
			public string Row, Column;
			public Control Input;
			/// <summary>자료의 값을 칸에 보인다</summary>
			public Action Show;
		}

		/// <summary>보이는 줄만 만든다</summary>
		class RowList : ItemsControl
		{
			readonly Func<object, UIElement> make;

			public RowList(Func<object, UIElement> make)
			{
				this.make = make;
				Focusable = false;
				MaxHeight = 620;
				VirtualizingPanel.SetIsVirtualizing(this, true);
				VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
				const string space = " xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'";
				ItemsPanel = (ItemsPanelTemplate)XamlReader.Parse("<ItemsPanelTemplate" + space + "><VirtualizingStackPanel/></ItemsPanelTemplate>");
				Template = (ControlTemplate)XamlReader.Parse("<ControlTemplate" + space + " TargetType='ItemsControl'><ScrollViewer CanContentScroll='True' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' Focusable='False'><ItemsPresenter/></ScrollViewer></ControlTemplate>");
			}

			protected override bool IsItemItsOwnContainerOverride(object item) { return false; }

			protected override DependencyObject GetContainerForItemOverride() { return new ContentControl { Focusable = false }; }

			protected override void PrepareContainerForItemOverride(DependencyObject element, object item) { ((ContentControl)element).Content = make(item); }

			protected override void ClearContainerForItemOverride(DependencyObject element, object item) { ((ContentControl)element).Content = null; }
		}

		static readonly string[] TypeNames = { "text=글", "number=숫자", "select=선택", "date=날짜", "check=체크" };
		static readonly Regex NumberText = new Regex(@"^-?(\d+(\.\d+)?|\.\d+)([eE][-+]?\d+)?\z", RegexOptions.ECMAScript);
		const double ToolWidth = 38;

		readonly ContentControl head = new ContentControl { Focusable = false }, area = new ContentControl { Focusable = false };
		readonly TextBox filter = Theme.Input("거르기", "거르기");
		RowList table;
		/// <summary>지금 그린 표의 열과 줄. 값만 바뀌었으면 칸을 새로 만들지 않는다</summary>
		string shape;
		/// <summary>오른쪽 패널에 연 행의 칸</summary>
		List<Cell> open = new List<Cell>();
		// 거르기와 정렬은 보는 사람의 화면에만 적용한다
		string sort = "|";
		bool showing;

		public DatabaseEditor(Shell shell) : base(shell)
		{
			filter.Width = 150;
			filter.TextChanged += (s, e) => DrawRows();
			Content = Theme.Stack(head, area);
		}

		// ---- 자료 ----

		static object Starter()
		{
			Func<string, string, string, Dictionary<string, object>> column = (id, name, type) => new Dictionary<string, object> { { "id", id }, { "name", name }, { "type", type } };
			var status = column("status", "상태", "select");
			status["options"] = Kit.Phases.Cast<object>().ToList();
			return new Dictionary<string, object> { { "type", "database" }, { "columns", new List<object> { column("name", "이름", "text"), status, column("owner", "담당자", "text"), column("due", "기한", "date") } }, { "rows", new List<object>() } };
		}

		/// <summary>처음 고칠 때 저장할 자리를 만든다. 열어 보기만 해서는 바뀌지 않는다</summary>
		object Table { get { return Data ?? (starter ?? (starter = Starter())); } }
		/// <summary>고치기 시작하면 Data 가 되므로, 보드가 다시 비면 새로 만든다</summary>
		object starter;

		void Prepare()
		{
			if (Data != null) return;
			Data = Table;
			starter = null;
		}

		List<object> Columns { get { return Items(Table, "columns"); } }

		List<object> Rows { get { return Items(Table, "rows"); } }

		static string Id(object item) { return Json.Str(item, "id"); }

		static string Kind(object column) { return Json.Str(column, "type"); }

		static object Raw(object row, string column) { return Json.Get(Json.Get(row, "values"), column); }

		static string Text(object row, object column)
		{
			object value = Raw(row, Id(column));
			return Kind(column) == "check" ? Truthy(value) ? "예" : "아니요" : Json.Str(value);
		}

		static bool Truthy(object value) { return value is bool ? (bool)value : value is string ? (string)value != "" : value != null && Convert.ToDouble(value) != 0; }

		static IEnumerable<string> Options(object column) { return Items(column, "options").Select(Json.Str); }

		void Put(object row, string column, object value)
		{
			var map = (Dictionary<string, object>)row;
			var values = Json.Get(row, "values") as Dictionary<string, object>;
			if (values == null) map["values"] = values = new Dictionary<string, object>();
			values[column] = value;
		}

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
		static extern int CompareStringEx(string locale, int flags, string a, int lengthA, string b, int lengthB, IntPtr version, IntPtr reserved, IntPtr param);

		/// <summary>한국어 순서. 숫자는 크기로 비교해 "2번" 이 "10번" 앞에 온다</summary>
		static int Compare(string a, string b)
		{
			const int digitsAsNumbers = 8;
			return CompareStringEx("ko-KR", digitsAsNumbers, a, a.Length, b, b.Length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) - 2;
		}

		static double Value(string text)
		{
			double number;
			return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) ? number : 0;
		}

		List<object> Shown()
		{
			string word = filter.Text.Trim().ToLowerInvariant();
			var rows = Rows.Where(r => word == "" || Columns.Any(c => Text(r, c).ToLowerInvariant().Contains(word)));
			int mark = sort.LastIndexOf('|');
			bool down = sort.EndsWith("|desc");
			object column = Columns.FirstOrDefault(c => Id(c) == sort.Substring(0, mark));
			if (column == null) return rows.ToList();
			var options = Options(column).ToList();
			Comparison<object> order = (x, y) =>
			{
				string a = Text(x, column), b = Text(y, column);
				return Kind(column) == "number" ? Value(a).CompareTo(Value(b)) : Kind(column) == "select" ? options.IndexOf(a).CompareTo(options.IndexOf(b)) : Compare(a, b);
			};
			// 빈 값은 방향과 관계없이 뒤에 둔다
			return rows.OrderBy(r => Text(r, column) == "").ThenBy(r => r, Comparer<object>.Create((x, y) => down ? order(y, x) : order(x, y))).ToList();
		}

		// ---- 그리기 ----

		protected override void Draw()
		{
			var orders = new List<KeyValuePair<string, string>> { Theme.Option("|", "정렬 없음") };
			foreach (object column in Columns)
			{
				orders.Add(Theme.Option(Id(column) + "|", Json.Str(column, "name") + " ↑"));
				orders.Add(Theme.Option(Id(column) + "|desc", Json.Str(column, "name") + " ↓"));
			}
			if (orders.All(o => o.Key != sort)) sort = "|";
			var sorts = Theme.Select("정렬", orders, sort, chosen => { sort = chosen; DrawRows(); });
			sorts.MinWidth = 120;
			// 쓰던 거르기 칸은 그대로 두고 나머지만 바꾼다
			bool typing = filter.IsKeyboardFocused;
			var old = filter.Parent as Panel;
			if (old != null) old.Children.Remove(filter);
			head.Content = Kit.Tabs("표", "보드", Second, second => { Second = second; Draw(); }, filter, sorts, Locked ? null : Theme.Flat("＋ 열", () => EditColumn(null)), Locked ? null : Theme.Flat("＋ 행", () => Add(new Dictionary<string, object>())));
			if (typing) Kit.Focus(filter);
			DrawRows();
			showing = true;
			foreach (var cell in open) cell.Show();
			showing = false;
		}

		void DrawRows()
		{
			if (Page == null) return;
			var rows = Shown();
			if (Second)
			{
				shape = null;
				table = null;
				object group = Columns.FirstOrDefault(c => Kind(c) == "select");
				area.Content = group == null ? Theme.Empty("보드로 보려면 선택 종류의 열을 추가하세요.") : Lanes(rows, group);
				return;
			}
			string next = Locked + Json.Write(Columns) + string.Join(",", rows.Select(Id));
			if (table != null && next == shape)
			{
				showing = true;
				foreach (object row in rows) foreach (var cell in CellsOf(row)) cell.Show();
				showing = false;
				return;
			}
			var old = Keyboard.FocusedElement as FrameworkElement;
			var focused = old != null && table != null && table.IsAncestorOf(old) ? CellAt(old) : null;
			var typed = focused == null ? null : focused.Input as TextBox;
			int caret = typed == null ? 0 : typed.CaretIndex;
			double offset = table == null ? 0 : Scroll == null ? 0 : Scroll.VerticalOffset;
			shape = next;
			area.Content = MakeTable(rows);
			if (offset > 0)
			{
				UpdateLayout();
				if (Scroll != null) Scroll.ScrollToVerticalOffset(offset);
			}
			if (focused != null) FocusCell(focused.Row, focused.Column, caret, typed == null ? null : typed.Text);
		}

		ScrollViewer Scroll { get { return Theme.Inside<ScrollViewer>(table); } }

		static Cell CellAt(DependencyObject at)
		{
			for (; at != null; at = VisualTreeHelper.GetParent(at))
			{
				var element = at as FrameworkElement;
				if (element != null && element.Tag is Cell) return (Cell)element.Tag;
			}
			return null;
		}

		List<Cell> CellsOf(object row)
		{
			var line = table.ItemContainerGenerator.ContainerFromItem(row) as ContentControl;
			return line == null || line.Content == null ? new List<Cell>() : (List<Cell>)((Grid)line.Content).Tag;
		}

		/// <summary>column 이 null 이면 첫 칸. text 는 아직 값이 되지 않은 날짜와 숫자다</summary>
		void FocusCell(string rowId, string column, int caret, string text)
		{
			object row = table.Items.Cast<object>().FirstOrDefault(r => Id(r) == rowId);
			if (row == null) return;
			UpdateLayout();
			var panel = Theme.Inside<VirtualizingStackPanel>(table);
			if (panel == null) return;
			panel.BringIndexIntoViewPublic(table.Items.IndexOf(row));
			UpdateLayout();
			var cell = CellsOf(row).FirstOrDefault(c => column == null || c.Column == column);
			if (cell == null) return;
			cell.Input.Focus();
			var box = cell.Input as TextBox;
			if (box == null) return;
			if (text != null && Kind(Columns.First(c => Id(c) == cell.Column)) != "text") box.Text = text;
			box.CaretIndex = Math.Min(caret, box.Text.Length);
		}

		static double Least(object column) { return Kind(column) == "check" ? 80 : Kind(column) == "text" ? 170 : 140; }

		Grid Line()
		{
			var grid = new Grid();
			foreach (object column in Columns) grid.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = Least(column), Width = new GridLength(Least(column), GridUnitType.Star) });
			if (!Locked) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ToolWidth) });
			return grid;
		}

		static void Put(Grid line, int column, UIElement child, Brush back)
		{
			var cell = new Border { Background = back, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 1, 1), Child = child };
			Grid.SetColumn(cell, column);
			line.Children.Add(cell);
		}

		UIElement MakeTable(List<object> rows)
		{
			var titles = Line();
			for (int i = 0; i < Columns.Count; i++)
			{
				string id = Id(Columns[i]), name = Json.Str(Columns[i], "name");
				var button = Theme.Flat(name, () => EditColumn(id));
				button.HorizontalContentAlignment = HorizontalAlignment.Left;
				button.FontWeight = FontWeights.SemiBold;
				button.ToolTip = "열 설정";
				button.IsHitTestVisible = button.Focusable = !Locked;
				Put(titles, i, button, Theme.Window);
			}
			if (!Locked) Put(titles, Columns.Count, null, Theme.Window);
			table = new RowList(MakeRow) { ItemsSource = rows };
			AutomationProperties.SetName(table, "행");
			var list = table;
			Kit.PassWheel(list, up =>
			{
				var scroll = Theme.Inside<ScrollViewer>(list);
				return scroll != null && Kit.CanScroll(scroll, up);
			});
			// 세로 스크롤 막대만큼 제목 줄도 줄여 열을 맞춘다
			list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) =>
			{
				if (e.OriginalSource == Theme.Inside<ScrollViewer>(list)) titles.Margin = new Thickness(0, 0, Math.Max(0, list.ActualWidth - e.ViewportWidth), 0);
			}));
			var box = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(1, 1, 0, 0), Child = Theme.Stack(titles, list) };
			double least = Columns.Sum(c => Least(c)) + (Locked ? 0 : ToolWidth) + 14;
			return Theme.Stack(Kit.Wide(box, least), rows.Count > 0 ? null : Theme.Empty(Rows.Count > 0 ? "조건에 맞는 행이 없습니다." : "아직 행이 없습니다."));
		}

		UIElement MakeRow(object row)
		{
			var line = Line();
			var cells = new List<Cell>();
			for (int i = 0; i < Columns.Count; i++)
			{
				FrameworkElement shown;
				var cell = MakeCell(row, Columns[i], null, out shown);
				if (cell.Input is CheckBox) cell.Input.Margin = new Thickness(10, 0, 0, 0);
				else cell.Input.BorderBrush = Brushes.Transparent;
				cells.Add(cell);
				Put(line, i, shown, null);
			}
			if (!Locked)
			{
				var remove = Theme.IconButton("\uE711", "행 삭제", () => Remove(row), 10);
				Put(line, Columns.Count, remove, null);
			}
			line.Tag = cells;
			return line;
		}

		/// <summary>값 하나의 입력칸. after 는 값이 바뀐 뒤에 부른다</summary>
		Cell MakeCell(object row, object column, Action after, out FrameworkElement shown)
		{
			string id = Id(column), name = Json.Str(column, "name"), kind = Kind(column);
			var cell = new Cell { Row = Id(row), Column = id };
			Action<object> put = value =>
			{
				if (showing) return;
				Put(row, id, value);
				if (after != null) after();
				OnChanged();
			};
			if (kind == "select")
			{
				var options = new List<string> { "" };
				options.AddRange(Options(column));
				ComboBox box = null;
				box = Theme.Select(name, options.Distinct().Select(o => Theme.Option(o, o)), null, value => { if (value != null) put(value); });
				cell.Show = () =>
				{
					string value = Json.Str(Raw(row, id));
					bool before = showing;
					showing = true;
					// 항목을 지워도 이미 고른 값은 보여 준다
					if (!box.Items.Cast<KeyValuePair<string, string>>().Any(o => o.Key == value)) box.ItemsSource = box.Items.Cast<KeyValuePair<string, string>>().Concat(new[] { Theme.Option(value, value) }).ToList();
					box.SelectedValue = value;
					showing = before;
				};
				// 표를 굴리다가 값이 바뀌지 않게 한다
				Kit.PassWheel(box, up => box.IsDropDownOpen);
				cell.Input = box;
				shown = box;
			}
			else if (kind == "check")
			{
				var box = Theme.Check(name, false, on => put(on));
				box.Content = null;
				cell.Show = () => box.IsChecked = Truthy(Raw(row, id));
				cell.Input = box;
				shown = box;
			}
			else if (kind == "date")
			{
				var box = new DateBox(name, "");
				box.Changed += () => put(box.Value);
				cell.Show = () => { if (!box.Box.IsKeyboardFocused) box.Value = Json.Str(Raw(row, id)); };
				cell.Input = box.Box;
				shown = box;
			}
			else
			{
				var box = Theme.Input(name);
				bool number = kind == "number";
				cell.Show = () =>
				{
					string value = Json.Str(Raw(row, id));
					if (box.Text == value || number && box.IsKeyboardFocused) return;
					int caret = box.CaretIndex;
					bool before = showing;
					showing = true;
					box.Text = value;
					showing = before;
					box.CaretIndex = Math.Min(caret, value.Length);
				};
				box.TextChanged += (s, e) =>
				{
					string value = number ? box.Text.Trim() : box.Text;
					if (value != Json.Str(Raw(row, id)) && (!number || value == "" || NumberText.IsMatch(value))) put(value);
				};
				// 숫자가 아닌 글자는 남기지 않는다
				if (number) box.LostKeyboardFocus += (s, e) => cell.Show();
				cell.Input = box;
				shown = box;
			}
			cell.Input.Tag = cell;
			cell.Show();
			shown.IsEnabled = !Locked;
			return cell;
		}

		UIElement Lanes(List<object> rows, object group)
		{
			string key = Id(group);
			object title = Columns.FirstOrDefault(c => Kind(c) == "text");
			var names = Options(group).Concat(Rows.Select(r => Json.Str(Raw(r, key)))).Distinct().ToList();
			if (names.Count == 0) names.Add("");
			return Kit.Lanes(names.Select(n => n == "" ? "미지정" : n).ToList(), i => rows.Where(r => Json.Str(Raw(r, key)) == names[i]),
				r => title == null || Text(r, title) == "" ? "제목 없음" : Text(r, title),
				r => string.Join("　·　", Columns.Where(c => c != title && c != group && Kind(c) != "check").Select(c => Text(r, c)).Where(t => t != "")),
				Locked, i => Add(new Dictionary<string, object> { { key, names[i] } }), EditRow, (r, i) => Move(r, key, names[i]));
		}

		// ---- 고치기 ----

		internal void Move(object row, string column, string value)
		{
			if (Locked || !Rows.Contains(row)) return;
			Put(row, column, value);
			Draw();
			OnChanged();
		}

		void EditRow(object row)
		{
			open = new List<Cell>();
			var fields = new List<UIElement>();
			foreach (object column in Columns)
			{
				FrameworkElement shown;
				open.Add(MakeCell(row, column, DrawRows, out shown));
				fields.Add(Kit.Labeled(Json.Str(column, "name"), shown));
			}
			Kit.Panel(Shell, "행", fields.ToArray());
		}

		void Add(Dictionary<string, object> values)
		{
			Prepare();
			var row = new Dictionary<string, object> { { "id", Kit.NewId() }, { "values", values } };
			Rows.Add(row);
			// 거르기 때문에 새 행이 안 보이는 일을 막는다
			filter.Text = "";
			Draw();
			OnChanged();
			if (Second) EditRow(row);
			else FocusCell(Id(row), null, 0, null);
		}

		void Remove(object row)
		{
			if (!Dialogs.Confirm(Shell, "이 행을 삭제할까요? 저장 이력에서 복원할 수 있습니다.") || !KeepHistory()) return;
			Rows.Remove(row);
			Draw();
			OnChanged();
		}

		void Finish()
		{
			Shell.ClosePanel();
			Draw();
			OnChanged();
		}

		void Shift(string id, int by)
		{
			Prepare();
			var list = Columns;
			int at = list.FindIndex(c => Id(c) == id), to = at + by;
			if (at < 0 || to < 0 || to >= list.Count) return;
			object column = list[at];
			list.RemoveAt(at);
			list.Insert(to, column);
			Draw();
			OnChanged();
		}

		void RemoveColumn(string id, string name)
		{
			if (!Dialogs.Confirm(Shell, name + " 열과 값을 삭제할까요? 저장 이력에서 복원할 수 있습니다.") || !KeepHistory()) return;
			Prepare();
			Columns.RemoveAll(c => Id(c) == id);
			foreach (object row in Rows)
			{
				var values = Json.Get(row, "values") as Dictionary<string, object>;
				if (values != null) values.Remove(id);
			}
			Finish();
		}

		/// <summary>id 가 null 이면 새 열</summary>
		void EditColumn(string id)
		{
			object column = Columns.FirstOrDefault(c => Id(c) == id);
			var name = Theme.Input("열 이름", "", Json.Str(column, "name"));
			name.MaxLength = 100;
			var options = Theme.Memo("선택 항목", "", string.Join("\n", Options(column)));
			var choices = Kit.Labeled("선택 항목(한 줄에 하나)", options);
			var type = Theme.Select("종류", TypeNames.Select(t => Theme.Option(t.Split('=')[0], t.Split('=')[1])), Kind(column), value => choices.Visibility = value == "select" ? Visibility.Visible : Visibility.Collapsed);
			choices.Visibility = Theme.Chosen(type) == "select" ? Visibility.Visible : Visibility.Collapsed;
			Action submit = () =>
			{
				if (name.Text.Blank())
				{
					Dialogs.Message(Shell, "열 이름을 입력하세요.");
					name.Focus();
					return;
				}
				Prepare();
				var next = new Dictionary<string, object> { { "id", id ?? Kit.NewId() }, { "name", name.Text.Trim() }, { "type", Theme.Chosen(type) } };
				if (Theme.Chosen(type) == "select") next["options"] = options.Text.Split('\n').Select(o => o.Trim()).Where(o => o != "").Distinct().Cast<object>().ToList();
				int at = Columns.FindIndex(c => Id(c) == id);
				if (at < 0) Columns.Add(next);
				else Columns[at] = next;
				Finish();
			};
			var tools = new List<UIElement> { Theme.Primary("적용", submit) };
			if (column != null)
			{
				tools.Add(Theme.Button("← 왼쪽", () => Shift(id, -1)));
				tools.Add(Theme.Button("오른쪽 →", () => Shift(id, 1)));
				if (Columns.Count > 1) tools.Add(Kit.Danger("열 삭제", () => RemoveColumn(id, Json.Str(column, "name"))));
			}
			Kit.Panel(Shell, column == null ? "열 추가" : "열 설정", Kit.Form(submit, Kit.Labeled("열 이름", name), Kit.Labeled("종류", type), choices, Theme.Row(tools.ToArray())));
			Kit.Focus(name);
		}
	}
}
