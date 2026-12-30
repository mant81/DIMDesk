using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace DIMDesk
{
	/// <summary>입력 창의 한 줄. 확인을 누르면 Value 가 입력한 값으로 바뀐다. 체크 칸의 값은 "true" 와 "false" 다</summary>
	class Field
	{
		public string Label, Value = "", Hint = "";
		public bool Secret, Multi, Check;
		/// <summary>있으면 고르기 상자. 값은 Key 다</summary>
		public List<KeyValuePair<string, string>> Choices;

		public Field(string label, string value = "") { Label = label; Value = value ?? ""; }
	}

	/// <summary>안내, 확인, 입력, 문서 고르기 창. 창, 메뉴, 파일 고르기, 다른 프로그램 실행은 모두 이곳을 거친다</summary>
	static class Dialogs
	{
		const string Product = "DIMDesk";
		/// <summary>테스트와 화면 그리기. 아무 창도 띄우지 않고 Expect 로 미리 정한 답을 쓴다. 답이 없으면 예외가 난다</summary>
		internal static bool Quiet;
		static readonly Queue<KeyValuePair<string, object>> planned = new Queue<KeyValuePair<string, object>>();
		static bool? finished;
		/// <summary>테스트에서 Copy 로 복사한 글자. 사용자의 클립보드를 건드리지 않는다</summary>
		internal static string Copied;

		/// <summary>
		/// 다음에 열릴 창의 답. part 는 제목이나 문구에 들어 있어야 할 글자다. 답의 종류:
		/// Message 없음, Confirm bool, Prompt string, Form string[](칸 순서), PickPage 문서 번호, SaveFile string, OpenFiles string[], Print bool,
		/// Popup 고를 메뉴 이름("콘텐츠 추가 > 폴더"), Show bool. 어느 창이든 null 은 취소다. 창을 직접 다루려면 Action&lt;Window&gt; 를 준다
		/// </summary>
		internal static void Expect(string part, object answer = null) { planned.Enqueue(new KeyValuePair<string, object>(part, answer)); }

		/// <summary>테스트 하나가 끝날 때. 열리지 않은 창이 있으면 예외</summary>
		internal static void Done()
		{
			string left = string.Join(", ", planned.Select(p => p.Key));
			planned.Clear();
			if (left != "") throw new InvalidOperationException("열리지 않은 창: " + left);
		}

		static object Answer(string text)
		{
			if (planned.Count == 0 || !text.Contains(planned.Peek().Key)) throw new InvalidOperationException("답을 정하지 않은 창: " + text);
			return planned.Dequeue().Value;
		}

		internal static void Click(ButtonBase button) { button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

		/// <summary>Frame 으로 만든 창을 닫는다</summary>
		internal static void Finish(Window window, bool result)
		{
			if (Quiet) finished = result;
			else window.DialogResult = result;
		}

		/// <summary>창을 띄우고 닫힐 때까지 기다린다. 화면마다 만든 창도 이것으로 띄운다</summary>
		public static bool Show(Window window, string text = null) { return Show(window, text, null); }

		/// <summary>fill 은 정한 답을 창에 넣고 확인을 누른다</summary>
		static bool Show(Window window, string text, Action<object> fill)
		{
			if (!Quiet) return window.ShowDialog() == true;
			object answer = Answer(text ?? window.Title);
			finished = null;
			if (answer is Action<Window>) ((Action<Window>)answer)(window);
			else if (answer == null || answer is bool && fill == null) finished = Equals(answer, true);
			else if (fill != null)
			{
				fill(answer);
				if (finished == null) throw new InvalidOperationException("창이 닫히지 않았습니다: " + string.Join(" / ", Labels(window.Content)));
			}
			else throw new InvalidOperationException("이 창에 맞지 않는 답: " + answer);
			return finished == true;
		}

		static IEnumerable<string> Labels(object root)
		{
			var element = root as DependencyObject;
			if (element == null) return new string[0];
			var label = root as TextBlock;
			return label != null ? new[] { label.Text } : LogicalTreeHelper.GetChildren(element).Cast<object>().SelectMany(Labels);
		}

		/// <summary>at 아래에 메뉴를 연다. at 이 null 이면 마우스 자리에 연다</summary>
		public static void Popup(ContextMenu menu, UIElement at)
		{
			if (Quiet)
			{
				object answer = Answer("메뉴 " + AutomationProperties.GetName(menu));
				if (answer == null) return;
				ItemsControl list = menu;
				foreach (string name in ((string)answer).Split(new[] { " > " }, StringSplitOptions.None))
				{
					var item = list.Items.OfType<MenuItem>().FirstOrDefault(i => Equals(i.Header, name));
					if (item == null || !item.IsEnabled) throw new InvalidOperationException("고를 수 없는 메뉴: " + name);
					list = item;
				}
				list.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, list));
				return;
			}
			menu.PlacementTarget = at;
			menu.Placement = at == null ? PlacementMode.MousePoint : PlacementMode.Bottom;
			menu.IsOpen = true;
		}

		/// <summary>저장할 파일의 경로. 취소하면 null</summary>
		public static string SaveFile(Window owner, string title, string name, string filter)
		{
			if (Quiet) return (string)Answer(title);
			var dialog = new Microsoft.Win32.SaveFileDialog { Title = title, FileName = name, Filter = filter };
			return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
		}

		/// <summary>고른 파일의 경로. 취소하면 빈 배열</summary>
		public static string[] OpenFiles(Window owner, string title, string filter, bool many)
		{
			if (Quiet) return (string[])Answer(title) ?? new string[0];
			var dialog = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter, Multiselect = many };
			return dialog.ShowDialog(owner) == true ? dialog.FileNames : new string[0];
		}

		/// <summary>Windows 인쇄 창. 취소하면 false</summary>
		public static bool Print(PrintDialog dialog)
		{
			return Quiet ? Equals(Answer("인쇄"), true) : dialog.ShowDialog() == true;
		}

		/// <summary>파일이나 주소를 Windows 에서 정한 프로그램으로 연다. 열 프로그램이 없으면 Win32Exception</summary>
		public static void Start(string target, string arguments = "")
		{
			if (Quiet) Answer("실행 " + target + " " + arguments);
			else using (System.Diagnostics.Process.Start(target, arguments)) { }
		}

		/// <summary>클립보드에 글자를 넣는다. 다른 프로그램이 클립보드를 잡고 있으면 false</summary>
		public static bool Copy(string text)
		{
			Copied = text;
			if (Quiet) return true;
			try { Clipboard.SetText(text); }
			catch (System.Runtime.InteropServices.COMException) { return false; }
			return true;
		}

		/// <summary>owner 가 닫혔거나 아직 보이지 않으면 화면 가운데에 띄운다</summary>
		internal static Window Frame(Window owner, string title, UIElement body, double width, params Button[] buttons)
		{
			var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
			foreach (var button in buttons)
			{
				button.MinWidth = 92;
				button.Margin = new Thickness(8, 0, 0, 0);
				bar.Children.Add(button);
			}
			DockPanel.SetDock(bar, Dock.Bottom);
			var content = new DockPanel { Margin = new Thickness(22, 20, 22, 18), Children = { bar, body } };
			var window = new Window
			{
				Title = title, Content = content, Width = width, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.CenterScreen
			};
			Theme.Prepare(window);
			if (owner != null && owner.IsVisible)
			{
				window.Owner = owner;
				window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
			}
			else window.ShowInTaskbar = true;
			return window;
		}

		static Button Close(string text, bool primary)
		{
			Button button = null;
			button = primary ? Theme.Primary(text, () => Finish(Window.GetWindow(button), true)) : Theme.Button(text, null);
			button.IsDefault = primary;
			button.IsCancel = !primary;
			return button;
		}

		static ScrollViewer Words(string text)
		{
			var label = Theme.Label(text, 14);
			label.LineHeight = 21;
			return new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = label };
		}

		public static void Message(Window owner, string text)
		{
			Logs.Debug("Dialog", "안내 " + text);
			var ok = Close("확인", true);
			// 단추가 하나라 Esc 로도 닫힌다
			ok.IsCancel = true;
			var window = Frame(owner, Product, Words(text), 420, ok);
			window.Loaded += (s, e) => ok.Focus();
			Show(window, text);
		}

		public static bool Confirm(Window owner, string text)
		{
			bool yes = Show(ConfirmWindow(owner, text), text);
			Logs.Debug("Dialog", "확인 " + text + " -> " + (yes ? "확인" : "취소"));
			return yes;
		}

		internal static Window ConfirmWindow(Window owner, string text)
		{
			var ok = Close("확인", true);
			var window = Frame(owner, Product, Words(text), 440, ok, Close("취소", false));
			window.Loaded += (s, e) => ok.Focus();
			return window;
		}

		/// <summary>취소하면 null. 앞뒤 공백은 뺀다</summary>
		public static string Prompt(Window owner, string title, string label, string value = "")
		{
			var field = new Field(label, value);
			return Form(owner, title, "확인", null, null, field) ? field.Value.Trim() : null;
		}

		/// <summary>submit 이 ApiException 을 던지면 이유를 보여 주고 창을 닫지 않는다. submit 과 note 는 null 이어도 된다</summary>
		public static bool Form(Window owner, string title, string okText, string note, Action submit, params Field[] fields)
		{
			Action<object> fill;
			var window = FormWindow(owner, title, okText, note, submit, fields, out fill);
			return Show(window, title, fill);
		}

		internal static Window FormWindow(Window owner, string title, string okText, string note, Action submit, Field[] fields, out Action<object> fill)
		{
			var grid = new Grid();
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 92, MaxWidth = 170 });
			grid.ColumnDefinitions.Add(new ColumnDefinition());
			var inputs = new List<Control>();
			foreach (var field in fields)
			{
				Control input;
				if (field.Check) input = Theme.Check(field.Hint == "" ? field.Label : field.Hint, field.Value == "true");
				else if (field.Choices != null) input = Theme.Select(field.Label, field.Choices, field.Value);
				else if (field.Secret) input = Theme.Secret(field.Label);
				else if (field.Multi) input = Theme.Memo(field.Label, field.Hint, field.Value);
				else input = Theme.Input(field.Label, field.Hint, field.Value);
				input.Margin = new Thickness(0, 0, 0, 10);
				inputs.Add(input);
				grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
				var label = Theme.Label(field.Check ? "" : field.Label);
				label.Margin = new Thickness(0, field.Multi ? 7 : 0, 14, field.Multi ? 0 : 10);
				label.VerticalAlignment = field.Multi ? VerticalAlignment.Top : VerticalAlignment.Center;
				Grid.SetRow(label, inputs.Count - 1);
				Grid.SetRow(input, inputs.Count - 1);
				Grid.SetColumn(input, 1);
				grid.Children.Add(label);
				grid.Children.Add(input);
			}
			var error = Theme.Label("", 13, false, Theme.Danger);
			error.Visibility = Visibility.Collapsed;
			AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
			var body = Theme.Stack(grid, note == null ? null : Theme.Note(note), error);

			Window window = null;
			var ok = Theme.Primary(okText, () =>
			{
				for (int i = 0; i < fields.Length; i++) fields[i].Value = Read(inputs[i]);
				try { if (submit != null) submit(); }
				catch (ApiException e)
				{
					error.Text = e.Message;
					error.Visibility = Visibility.Visible;
					return;
				}
				Finish(window, true);
			});
			ok.IsDefault = true;
			fill = answer =>
			{
				var values = answer as string[] ?? new[] { (string)answer };
				if (values.Length != inputs.Count) throw new InvalidOperationException(title + ": 칸은 " + inputs.Count + "개, 답은 " + values.Length + "개");
				for (int i = 0; i < values.Length; i++) Write(inputs[i], values[i]);
				Click(ok);
			};
			window = Frame(owner, title, body, 520, ok, Close("취소", false));
			window.Loaded += (s, e) =>
			{
				var first = inputs.FirstOrDefault(i => i is TextBox || i is PasswordBox) ?? inputs.FirstOrDefault();
				if (first == null) return;
				first.Focus();
				if (first is TextBox) ((TextBox)first).SelectAll();
			};
			return window;
		}

		static void Write(Control input, string value)
		{
			if (input is TextBox) ((TextBox)input).Text = value;
			else if (input is PasswordBox) ((PasswordBox)input).Password = value;
			else if (input is CheckBox) ((CheckBox)input).IsChecked = value == "true";
			else ((ComboBox)input).SelectedValue = value;
		}

		static string Read(Control input)
		{
			if (input is TextBox) return ((TextBox)input).Text;
			if (input is PasswordBox) return ((PasswordBox)input).Password;
			if (input is CheckBox) return ((CheckBox)input).IsChecked == true ? "true" : "false";
			return Theme.Chosen((ComboBox)input) ?? "";
		}

		/// <summary>문서나 공간 하나를 고른다. 취소하면 null. describe 는 고른 곳에 맞춰 아래에 보일 설명이며 null 이어도 된다</summary>
		public static Page PickPage(Shell shell, string title, string okText, IEnumerable<Page> allowed, long? chosen = null, Func<Page, string> describe = null)
		{
			Func<Page> read;
			Action<object> fill;
			var window = PickWindow(shell, title, okText, allowed, chosen, describe, out read, out fill);
			return Show(window, title, fill) ? read() : null;
		}

		internal static Window PickWindow(Shell shell, string title, string okText, IEnumerable<Page> allowed, long? chosen, Func<Page, string> describe, out Func<Page> read, out Action<object> fill)
		{
			var pages = allowed.ToList();
			var search = Theme.Input("찾기", "이름으로 찾기");
			var list = new ListBox { Height = 300, Margin = new Thickness(0, 8, 0, 8) };
			AutomationProperties.SetName(list, "문서 목록");
			var note = Theme.Note("");
			var ok = Close(okText, true);
			Action draw = () =>
			{
				string word = search.Text.Trim();
				long? now = list.SelectedItem == null ? chosen : ((Page)((ListBoxItem)list.SelectedItem).Tag).Id;
				list.Items.Clear();
				foreach (var page in pages)
				{
					string path = shell.Index.Path(page.Id);
					if (path.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
					var item = new ListBoxItem { Content = Theme.Label(path), Tag = page };
					AutomationProperties.SetName(item, path);
					list.Items.Add(item);
					if (page.Id == now) list.SelectedItem = item;
				}
				if (list.SelectedItem == null && list.Items.Count > 0) list.SelectedIndex = 0;
				if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
				ok.IsEnabled = list.SelectedItem != null;
			};
			Func<Page> selected = () => list.SelectedItem == null ? null : (Page)((ListBoxItem)list.SelectedItem).Tag;
			list.SelectionChanged += (s, e) =>
			{
				ok.IsEnabled = list.SelectedItem != null;
				note.Text = describe == null || list.SelectedItem == null ? "" : describe(selected());
			};
			search.TextChanged += (s, e) => draw();
			search.PreviewKeyDown += (s, e) =>
			{
				if (e.Key != Key.Down && e.Key != Key.Up || list.Items.Count == 0) return;
				list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + (e.Key == Key.Down ? 1 : -1)));
				list.ScrollIntoView(list.SelectedItem);
				e.Handled = true;
			};
			var window = Frame(shell, title, Theme.Stack(search, list, note), 560, ok, Close("취소", false));
			list.MouseDoubleClick += (s, e) => { if (selected() != null && e.OriginalSource is DependencyObject && ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) != null) Finish(window, true); };
			window.Loaded += (s, e) => search.Focus();
			draw();
			read = selected;
			fill = answer =>
			{
				list.SelectedItem = list.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((Page)i.Tag).Id == Convert.ToInt64(answer));
				if (list.SelectedItem == null) throw new InvalidOperationException(title + ": 고를 수 없는 문서 " + answer);
				Click(ok);
			};
			return window;
		}
	}
}
