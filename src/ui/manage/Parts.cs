using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace DIMDesk
{
	/// <summary>이력, 문서 정리, 설정, 관리 화면이 함께 쓰는 모양</summary>
	static class Parts
	{
		/// <summary>왼쪽에 내용, 오른쪽에 단추가 있는 한 줄</summary>
		public static Border Line(UIElement body, params UIElement[] actions)
		{
			var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
			foreach (FrameworkElement action in actions)
			{
				action.Margin = new Thickness(8, 0, 0, 0);
				bar.Children.Add(action);
			}
			DockPanel.SetDock(bar, Dock.Right);
			return new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(2, 7, 2, 7), Child = new DockPanel { Children = { bar, body } } };
		}

		/// <summary>이름을 위에 적은 입력칸</summary>
		public static StackPanel Named(string label, Control input)
		{
			var name = Theme.Label(label);
			name.Margin = new Thickness(0, 0, 0, 4);
			var box = Theme.Stack(name, input);
			box.Margin = new Thickness(0, 0, 0, 10);
			return box;
		}

		/// <summary>입력칸 묶음. 마지막 칸 아래에 단추를 두고 Enter 로도 누른다</summary>
		public static StackPanel Form(Button submit, params UIElement[] fields)
		{
			var form = Theme.Stack(fields);
			submit.HorizontalAlignment = HorizontalAlignment.Left;
			form.Children.Add(submit);
			form.HorizontalAlignment = HorizontalAlignment.Left;
			form.Width = 340;
			form.KeyDown += (s, e) =>
			{
				if (e.Key != Key.Enter || !submit.IsEnabled || !(e.OriginalSource is TextBox || e.OriginalSource is PasswordBox)) return;
				e.Handled = true;
				Dialogs.Click(submit);
			};
			return form;
		}

		public static Expander Fold(string name, UIElement body)
		{
			var fold = new Expander { Header = Theme.Label(name), Content = body, Foreground = Theme.Text };
			AutomationProperties.SetName(fold, name);
			return fold;
		}

		/// <summary>처리한 결과. 실패한 줄은 붉게 적는다</summary>
		public static TextBlock Result(string text, bool ok)
		{
			var line = Theme.Label(text, 13, false, ok ? Theme.Text : Theme.Danger);
			line.Margin = new Thickness(0, 2, 0, 2);
			return line;
		}

		/// <summary>오래 걸리는 일을 뒤에서 한다. 그동안 단추를 막고, 실패해도 다시 푼다</summary>
		public static void Run<T>(Shell shell, Button button, string status, Func<T> job, Action<T> done)
		{
			button.IsEnabled = false;
			shell.Session.Background(status, () =>
			{
				try { return job(); }
				finally { button.Dispatcher.BeginInvoke(new Action(() => button.IsEnabled = true)); }
			}, done);
		}
	}
}
