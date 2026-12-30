using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DIMDesk
{
	/// <summary>목록 화면의 공통 부분. 보고 있는 동안 트리가 바뀌면 다시 읽는다</summary>
	abstract class ListScreen : View
	{
		protected readonly Shell Shell;
		readonly string title;
		PageIndex seen;
		string drawn;

		protected ListScreen(Shell shell, string title)
		{
			Shell = shell;
			this.title = title;
			var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
			watch.Tick += (s, e) =>
			{
				// 창이 닫혔는데 Unloaded 가 오지 않았으면 여기서 멈춘다
				if (Shell.All.Contains(Shell)) using (Logs.Mute()) Watch();
				else watch.Stop();
			};
			Loaded += (s, e) => watch.Start();
			Unloaded += (s, e) => watch.Stop();
			Mark();
		}

		public override string Title { get { return title; } }

		/// <summary>목록은 저장할 것이 없다</summary>
		public override bool Rescue() { return true; }

		void Mark()
		{
			seen = Shell.Index;
			var text = new StringBuilder().Append(Shell.Unread).Append(Clock.Zone.Id).Append(string.Join(",", Shell.Disabled));
			foreach (var p in seen.All)
			{
				text.Append('\n').Append(p.Id).Append('|').Append(p.ParentId).Append('|').Append(p.Frozen).Append(p.Favorite).Append(p.Role).Append('|').Append(p.UpdatedAt.Ticks).Append('|').Append(string.Join(",", p.Labels)).Append('|').Append(p.Title);
			}
			drawn = text.ToString();
		}

		/// <summary>창은 바뀐 것이 없어도 트리를 다시 읽으므로 내용을 비교한다</summary>
		internal void Watch()
		{
			if (seen == Shell.Index) return;
			string before = drawn;
			Mark();
			if (before != drawn) Refresh();
		}

		protected T Read<T>(Func<T> job) { return Shell.Session.Read(job); }

		protected static UIElement[] One(UIElement element) { return new[] { element }; }

		/// <summary>목록을 갈아 끼운다. 비었으면 empty 를 보인다. 많으면 나눠 보인다</summary>
		protected static void Fill<T>(StackPanel box, IList<T> items, Func<T, UIElement> row, string empty)
		{
			box.Children.Clear();
			if (items.Count == 0)
			{
				box.Children.Add(Theme.Empty(empty));
				return;
			}
			More(box, items, row, 0);
		}

		static void More<T>(StackPanel box, IList<T> items, Func<T, UIElement> row, int from)
		{
			const int step = 100;
			foreach (var item in items.Skip(from).Take(step)) box.Children.Add(row(item));
			int left = items.Count - from - step;
			if (left <= 0) return;
			Button more = null;
			more = Theme.Button("더 보기 (" + left + "건 남음)", () =>
			{
				box.Children.Remove(more);
				More(box, items, row, from + step);
			});
			box.Children.Add(more);
		}

		/// <summary>문서 목록. 누르면 연다</summary>
		protected void Links(StackPanel box, IList<Page> pages)
		{
			Fill(box, pages, p => Theme.CardButton(PageIndex.Name(p), Shell.Index.Path(p.Id), () => Shell.Actions.Open(p), p.Space ? Theme.Initial(PageIndex.Name(p)) : Theme.KindIcon(p.Kind)), "아직 항목이 없습니다.");
		}

		protected void Activities(StackPanel box, IList<Activity> list, Dictionary<long, string> names)
		{
			Fill(box, list, a =>
			{
				string who;
				if (names == null || !names.TryGetValue(a.UserId, out who)) who = null;
				return Theme.CardButton((who == null ? "" : who + " · ") + (a.PageTitle == "" ? "제목 없음" : a.PageTitle), (a.Type == "COMMENT" ? "댓글을 남김" : "문서를 저장함") + "　·　" + Theme.Stamp(a.CreatedAt), () => OpenPage(a.PageId, a.CommentId));
			}, "볼 수 있는 활동이 없습니다.");
		}

		protected void OpenPage(long id, long? commentId) { Shell.Open("page:" + id + (commentId == null ? "" : "?comment=" + commentId)); }

		/// <summary>아래에 선이 있는 한 줄. tools 는 오른쪽에 놓는다. null 은 뺀다</summary>
		protected static Border Line(UIElement content, params UIElement[] tools)
		{
			var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
			foreach (var tool in tools.Where(t => t != null))
			{
				((FrameworkElement)tool).Margin = new Thickness(8, 0, 0, 0);
				right.Children.Add(tool);
			}
			DockPanel.SetDock(right, Dock.Right);
			return new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 11, 4, 11), Child = new DockPanel { Children = { right, content } } };
		}

		/// <summary>고르기 상자의 항목을 바꾸되 고른 값은 남긴다</summary>
		protected static void Choices(ComboBox box, IEnumerable<KeyValuePair<string, string>> options, string chosen)
		{
			var list = options.ToList();
			box.ItemsSource = list;
			box.SelectedValue = list.Any(o => o.Key == chosen) ? chosen : list[0].Key;
		}
	}
}
