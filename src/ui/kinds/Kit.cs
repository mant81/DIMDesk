using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DIMDesk
{
	/// <summary>보드와 목록 화면이 함께 쓰는 조각</summary>
	static class Kit
	{
		public static readonly string[] Phases = { "시작 전", "진행 중", "완료" };
		const string CardFormat = "DIMDesk.Card";
		const double LaneWidth = 180;

		// ---- 오른쪽 패널의 입력 양식 ----

		public static void Panel(Shell shell, string title, params UIElement[] content)
		{
			var stack = Theme.Stack(content);
			stack.Margin = new Thickness(16, 14, 16, 16);
			shell.ShowPanel(title, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = stack });
		}

		public static StackPanel Labeled(string label, FrameworkElement input)
		{
			input.Margin = new Thickness(0, 4, 0, 0);
			var box = Theme.Stack(Theme.Note(label), input);
			box.Margin = new Thickness(0, 0, 0, 12);
			return box;
		}

		/// <summary>한 줄 입력칸에서 Enter 를 누르면 submit 을 부른다</summary>
		public static StackPanel Form(Action submit, params UIElement[] content)
		{
			var form = Theme.Stack(content);
			form.KeyDown += (s, e) =>
			{
				var box = e.OriginalSource as TextBox;
				if (e.Key != Key.Enter || box == null || box.AcceptsReturn) return;
				e.Handled = true;
				submit();
			};
			return form;
		}

		public static Button Danger(string text, Action click)
		{
			var button = Theme.Flat(text, click);
			button.Foreground = Theme.Danger;
			return button;
		}

		/// <summary>긴 이름은 다음 줄로 내리는 글자 링크</summary>
		public static Button Link(string text, Action click)
		{
			var button = Theme.Link(text, click);
			button.HorizontalContentAlignment = HorizontalAlignment.Left;
			button.Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
			return button;
		}

		/// <summary>화면에 붙은 뒤에 포커스를 준다</summary>
		public static void Focus(UIElement element)
		{
			element.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));
		}

		// ---- 배치 ----

		/// <summary>창이 좁으면 min 폭을 지키고 가로로 굴린다</summary>
		public static ScrollViewer Wide(FrameworkElement content, double min)
		{
			var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = content };
			content.HorizontalAlignment = HorizontalAlignment.Left;
			content.Width = min;
			scroll.SizeChanged += (s, e) => content.Width = Math.Max(min, e.NewSize.Width);
			PassWheel(scroll, up => false);
			return scroll;
		}

		/// <summary>안쪽이 더 구를 곳이 없으면(uses 가 false) 바깥 화면을 굴린다</summary>
		public static void PassWheel(UIElement inner, Func<bool, bool> uses)
		{
			inner.PreviewMouseWheel += (s, e) =>
			{
				if (e.Handled || uses(e.Delta > 0)) return;
				var parent = VisualTreeHelper.GetParent(inner) as UIElement;
				if (parent == null) return;
				// 안에 있는 다른 스크롤 영역이 쓸 수 있으면 그쪽에 맡긴다
				for (var at = e.OriginalSource as DependencyObject; at != null && at != inner; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
				{
					var scroll = at as ScrollViewer;
					if (scroll != null && CanScroll(scroll, e.Delta > 0)) return;
				}
				e.Handled = true;
				parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = inner });
			};
		}

		public static bool CanScroll(ScrollViewer scroll, bool up) { return up ? scroll.VerticalOffset > 0 : scroll.VerticalOffset < scroll.ScrollableHeight; }

		static Button Tab(string text, bool on, Action click)
		{
			var button = Theme.Flat(text, click);
			button.BorderThickness = new Thickness(0, 0, 0, 2);
			button.BorderBrush = on ? Theme.Accent : Brushes.Transparent;
			button.Foreground = on ? Theme.Text : Theme.Muted;
			if (on) button.FontWeight = FontWeights.SemiBold;
			AutomationProperties.SetItemStatus(button, on ? "선택됨" : "");
			return button;
		}

		/// <summary>보기 두 가지를 고르는 줄. tools 는 오른쪽에 놓는다. null 은 뺀다</summary>
		public static Border Tabs(string first, string second, bool isSecond, Action<bool> pick, params UIElement[] tools)
		{
			var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { Tab(first, !isSecond, () => pick(false)), Tab(second, isSecond, () => pick(true)) } };
			var right = Theme.Row(tools.Where(t => t != null).ToArray());
			right.HorizontalAlignment = HorizontalAlignment.Right;
			foreach (FrameworkElement tool in right.Children) tool.Margin = new Thickness(8, 0, 0, 4);
			DockPanel.SetDock(left, Dock.Left);
			return new Border
			{
				BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 16),
				Child = new DockPanel { Children = { left, right } }
			};
		}

		/// <summary>제목 줄이 있는 간단한 표. weights 는 열 너비의 비율이다</summary>
		public static ScrollViewer Table(string[] heads, double[] weights, IEnumerable<UIElement[]> rows)
		{
			var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
			foreach (double weight in weights) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
			Action<UIElement[], Brush> add = (cells, back) =>
			{
				grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
				for (int i = 0; i < cells.Length; i++)
				{
					var cell = new Border { Background = back, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 7, 10, 7), Child = cells[i] };
					Grid.SetRow(cell, grid.RowDefinitions.Count - 1);
					Grid.SetColumn(cell, i);
					grid.Children.Add(cell);
				}
			};
			add(heads.Select(h => (UIElement)Theme.Label(h, 12, true, Theme.Muted)).ToArray(), Theme.Window);
			foreach (var row in rows) add(row, null);
			return Wide(grid, 560);
		}

		// ---- 끌어 옮기는 카드 ----

		/// <summary>카드를 끌어 다른 칸에 놓는 보드. 놓은 카드가 이 보드의 것인지는 drop 이 확인한다</summary>
		public static UIElement Lanes(IList<string> names, Func<int, IEnumerable<object>> items, Func<object, string> title, Func<object, string> detail, bool locked,
			Action<int> add, Action<object> open, Action<object, int> drop)
		{
			var grid = new Grid();
			for (int i = 0; i < names.Count; i++)
			{
				int at = i;
				grid.ColumnDefinitions.Add(new ColumnDefinition());
				var cards = items(i).ToList();
				var mark = new Ellipse { Width = 9, Height = 9, Stroke = i == 1 ? Theme.Accent : i == 2 ? Theme.Success : Theme.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
				if (i == 1 || i == 2) mark.Fill = mark.Stroke;
				var count = Theme.Note(cards.Count.ToString());
				count.Margin = new Thickness(8, 0, 0, 0);
				DockPanel.SetDock(count, Dock.Right);
				var head = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 2), Padding = new Thickness(2, 4, 2, 9), Margin = new Thickness(0, 0, 0, 8), Child = new DockPanel { Children = { count, mark, Theme.Label(names[i], 14, true) } } };
				var stack = Theme.Stack(head);
				foreach (object item in cards) stack.Children.Add(Card(item, title(item), detail(item), locked, open));
				if (!locked)
				{
					var more = Theme.Flat("＋ 항목 추가", () => add(at));
					more.HorizontalAlignment = HorizontalAlignment.Left;
					more.Foreground = Theme.Muted;
					AutomationProperties.SetName(more, names[i] + " 항목 추가");
					stack.Children.Add(more);
				}
				// 빈 곳에도 놓을 수 있게 바탕을 칠한다
				var lane = new Border { Background = Theme.Panel, CornerRadius = new CornerRadius(6), Padding = new Thickness(6), Margin = new Thickness(i == 0 ? 0 : 6, 0, i == names.Count - 1 ? 0 : 6, 12), MinHeight = 120, AllowDrop = !locked, Child = stack };
				AutomationProperties.SetName(lane, names[i]);
				lane.DragOver += (s, e) =>
				{
					bool ok = e.Data.GetDataPresent(CardFormat);
					e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
					if (ok) lane.Background = Theme.Hover;
					e.Handled = true;
				};
				lane.DragLeave += (s, e) => lane.Background = Theme.Panel;
				lane.Drop += (s, e) =>
				{
					lane.Background = Theme.Panel;
					e.Handled = true;
					if (e.Data.GetDataPresent(CardFormat)) drop(e.Data.GetData(CardFormat), at);
				};
				Grid.SetColumn(lane, i);
				grid.Children.Add(lane);
			}
			return Wide(grid, names.Count * LaneWidth);
		}

		static Button Card(object item, string title, string detail, bool locked, Action<object> open)
		{
			var card = Theme.CardButton(title, detail, () => open(item));
			if (locked)
			{
				card.IsHitTestVisible = card.Focusable = false;
				return card;
			}
			var pressed = new Point();
			card.PreviewMouseLeftButtonDown += (s, e) => pressed = e.GetPosition(card);
			card.PreviewMouseMove += (s, e) =>
			{
				if (e.LeftButton != MouseButtonState.Pressed || !card.IsMouseCaptured) return;
				var moved = e.GetPosition(card) - pressed;
				if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
				// 놓은 뒤에 눌린 것으로 되지 않게 먼저 놓아준다
				card.ReleaseMouseCapture();
				DragDrop.DoDragDrop(card, new DataObject(CardFormat, item), DragDropEffects.Move);
			};
			return card;
		}

		// ---- 보드의 값 ----

		/// <summary>새 항목의 ID</summary>
		public static string NewId() { return Now().ToString("x", CultureInfo.InvariantCulture) + Guid.NewGuid().ToString("N").Substring(0, 6); }

		static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

		/// <summary>보드에 적는 시각. 1970년부터의 밀리초</summary>
		public static long Now() { return (long)(DateTime.UtcNow - Epoch).TotalMilliseconds; }

		public static DateTime Time(double milliseconds) { return Epoch.AddMilliseconds(milliseconds); }

		public static double Number(object node, string name)
		{
			object value = Json.Get(node, name);
			return value is long || value is double ? Convert.ToDouble(value) : 0;
		}

		public static object Copy(object value) { return value == null ? null : Json.Parse(Json.Write(value)); }

		/// <summary>열려 있는 입력 양식이 가리키는 객체를 유지한 채 값을 바꾼다</summary>
		public static object Adopt(object old, object next)
		{
			var from = old as List<object>;
			var to = next as List<object>;
			if (from != null && to != null)
			{
				// id, 같은 값, 같은 이름, 같은 자리 순으로 같은 항목을 찾는다
				var rules = new Func<object, object, int, bool>[]
				{
					(o, v, k) => Json.Str(v, "id") != "" && Json.Str(o, "id") == Json.Str(v, "id"),
					(o, v, k) => Json.Write(o) == Json.Write(v),
					(o, v, k) => Json.Str(v, "title") != "" && Json.Str(v, "id") == "" && Json.Str(o, "title") == Json.Str(v, "title"),
					(o, v, k) => Json.Str(v, "id") == "" && from.Count == to.Count && ReferenceEquals(o, from[k])
				};
				var left = from.ToList();
				var found = new object[to.Count];
				foreach (var rule in rules)
				{
					for (int k = 0; k < to.Count; k++)
					{
						int at = found[k] != null ? -1 : left.FindIndex(o => rule(o, to[k], k));
						if (at < 0) continue;
						found[k] = left[at];
						left.RemoveAt(at);
					}
				}
				var result = to.Select((v, k) => found[k] == null ? v : Adopt(found[k], v)).ToList();
				from.Clear();
				from.AddRange(result);
				return from;
			}
			var map = old as Dictionary<string, object>;
			var other = next as Dictionary<string, object>;
			if (map == null || other == null) return next;
			foreach (string key in map.Keys.Where(k => !other.ContainsKey(k)).ToList()) map.Remove(key);
			foreach (var pair in other) map[pair.Key] = Adopt(Json.Get(map, pair.Key), pair.Value);
			return map;
		}
	}

	/// <summary>날짜 칸. 값은 2027-01-05 형식이거나 빈 글자다</summary>
	class DateBox : DockPanel
	{
		public readonly TextBox Box;
		/// <summary>사용자가 맞는 날짜를 넣거나 비웠을 때</summary>
		public event Action Changed;
		string value = "";

		public DateBox(string name, string value)
		{
			Box = Theme.Input(name, "연-월-일");
			Button open = null;
			open = Theme.IconButton("\uE787", name + " 달력", () => Pick(open));
			SetDock(open, Dock.Right);
			Children.Add(open);
			Children.Add(Box);
			Value = value;
			Box.TextChanged += (s, e) =>
			{
				string next = Read(Box.Text);
				if (next == null || next == this.value) return;
				this.value = next;
				if (Changed != null) Changed();
			};
			// 날짜가 아닌 글자는 남기지 않는다
			Box.LostKeyboardFocus += (s, e) => { if (Box.Text != this.value) Box.Text = this.value; };
		}

		public string Value
		{
			get { return value; }
			set
			{
				this.value = value ?? "";
				if (Box.Text != this.value) Box.Text = this.value;
			}
		}

		static string Read(string text)
		{
			DateTime day;
			if (text.Trim() == "") return "";
			return DateTime.TryParseExact(text.Trim(), "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
		}

		void Pick(UIElement at)
		{
			if (Dialogs.Quiet) throw new InvalidOperationException("답을 정하지 않은 창: 달력");
			var calendar = new System.Windows.Controls.Calendar();
			DateTime day;
			if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) calendar.SelectedDate = calendar.DisplayDate = day;
			var popup = new Popup { Child = calendar, PlacementTarget = at, Placement = PlacementMode.Bottom, StaysOpen = false };
			calendar.SelectedDatesChanged += (s, e) =>
			{
				// Ctrl 을 누르고 클릭하면 고른 날이 풀린다
				if (calendar.SelectedDate == null) return;
				Box.Text = calendar.SelectedDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
				popup.IsOpen = false;
				// 달력이 잡은 마우스를 놓아야 다음 클릭이 바로 듣는다
				Mouse.Capture(null);
			};
			popup.IsOpen = true;
		}
	}
}
