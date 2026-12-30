using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace DIMDesk
{
	/// <summary>공간의 문서를 한꺼번에 옮기고, 보관하고, 지우고, 내보내고, 가져온다</summary>
	[View("manage")]
	class ManageView : View
	{
		static readonly Dictionary<string, string> Actions = new Dictionary<string, string> { { "move", "이동" }, { "archive", "보관" }, { "trash", "휴지통으로 이동" } };

		readonly Shell shell;
		readonly long spaceId;
		readonly ListBox list = new ListBox { SelectionMode = SelectionMode.Multiple };
		readonly TextBlock path = Theme.Note(""), picked = Theme.Note(""), empty = Theme.Empty("문서가 없습니다.");
		readonly CheckBox all;
		readonly List<Button> bulk = new List<Button>();
		readonly StackPanel results = new StackPanel(), imports;
		readonly WrapPanel bar;
		readonly Button import;
		bool checking;

		public ManageView(Shell shell, string argument)
		{
			this.shell = shell;
			long.TryParse(argument, out spaceId);
			AutomationProperties.SetName(list, "문서");
			all = Theme.Check("모두", false, CheckAll);
			picked.MinWidth = 70;
			bar = Theme.Row(all, picked);
			foreach (string action in Actions.Keys) AddBulk(action);
			import = Theme.Primary("가져오기...", ChooseFiles);

			var back = Theme.Link("공간으로 돌아가기", () => shell.Open("space:" + spaceId));
			back.HorizontalAlignment = HorizontalAlignment.Right;
			DockPanel.SetDock(back, Dock.Right);
			var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14), Children = { back, Theme.Stack(Theme.Label("문서 정리", 24, true), path) } };
			var export = Theme.Button("공간 내보내기...", () => shell.Actions.Export(Space(), true));
			export.HorizontalAlignment = import.HorizontalAlignment = HorizontalAlignment.Left;
			imports = Theme.Stack(Theme.Section("가져오기"), Hint("HTML, 마크다운, 텍스트 또는 이들을 담은 ZIP을 고르세요. 한 번에 50 MB까지 가져올 수 있습니다."), import);
			AutomationProperties.SetLiveSetting(results, AutomationLiveSetting.Polite);
			var firstTitle = Theme.Section("내보내기");
			firstTitle.Margin = new Thickness(0, 0, 0, 8);
			var side = new ScrollViewer
			{
				VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(24, 0, 0, 0),
				Content = Theme.Stack(firstTitle, Hint("공간의 문서와 첨부를 HTML ZIP으로 받습니다. 보기나 편집을 제한한 문서는 넣지 않습니다."), export, imports, results)
			};

			DockPanel.SetDock(bar, Dock.Top);
			DockPanel.SetDock(empty, Dock.Top);
			var documents = new DockPanel { Children = { bar, empty, list } };
			var grid = new Grid();
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MaxWidth = 420 });
			Grid.SetColumn(side, 1);
			grid.Children.Add(documents);
			grid.Children.Add(side);
			DockPanel.SetDock(head, Dock.Top);
			Content = new Border { Background = Theme.Panel, Padding = new Thickness(28, 22, 28, 24), Child = new DockPanel { Children = { head, grid } } };

			list.SelectionChanged += (s, e) => { if (!checking) Count(); };
			// 다른 탭에서 문서를 고치고 돌아올 때
			Loaded += (s, e) => { if (shell.Index.Find(spaceId) != null) Refresh(); };
			Refresh();
		}

		public override string Title
		{
			get
			{
				var space = shell.Index.Find(spaceId);
				return "문서 정리" + (space == null ? "" : " - " + PageIndex.Name(space));
			}
		}

		static TextBlock Hint(string text)
		{
			var note = Theme.Note(text);
			note.Margin = new Thickness(0, 0, 0, 10);
			return note;
		}

		Page Space()
		{
			var space = shell.Index.Find(spaceId);
			if (space == null || !space.Space) throw ApiException.NotFound("공간이 없습니다.");
			return space;
		}

		void AddBulk(string action)
		{
			var button = Theme.Button(action == "trash" ? "휴지통으로" : Actions[action], null);
			button.Click += (s, e) => Bulk_(action, button);
			button.Margin = new Thickness(0, 0, 8, 6);
			bulk.Add(button);
			bar.Children.Add(button);
		}

		public override void Refresh()
		{
			var space = Space();
			var chosen = new HashSet<long>(Picked());
			path.Text = PageIndex.Name(space);
			bar.Visibility = imports.Visibility = PageIndex.Writable(space) ? Visibility.Visible : Visibility.Collapsed;
			checking = true;
			list.Items.Clear();
			foreach (var page in shell.Index.Children(spaceId)) AddRow(page, 0, chosen);
			foreach (var page in shell.Index.Documents.Where(p => p.Kind == PageIndex.Blog && shell.Index.Root(p.Id) == space)) AddRow(page, 0, chosen, false);
			checking = false;
			empty.Visibility = list.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
			list.Visibility = list.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
			Count();
		}

		/// <summary>트리 순서대로 보여 준다</summary>
		void AddRow(Page page, int depth, HashSet<long> chosen, bool below = true)
		{
			string name = PageIndex.Name(page);
			var row = new ListBoxItem { Tag = page.Id, IsEnabled = PageIndex.Writable(page) };
			// 줄을 누르거나 스페이스를 눌러 고른다
			var box = new CheckBox { IsHitTestVisible = false, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
			box.SetBinding(CheckBox.IsCheckedProperty, new Binding("IsSelected") { Source = row, Mode = BindingMode.OneWay });
			var icon = Theme.KindIcon(page.Kind);
			icon.Margin = new Thickness(6, 0, 8, 0);
			var kind = Theme.Note(page.Kind);
			DockPanel.SetDock(kind, Dock.Right);
			var title = Theme.Label(name);
			title.TextWrapping = TextWrapping.NoWrap;
			title.TextTrimming = TextTrimming.CharacterEllipsis;
			title.Margin = new Thickness(0, 0, 10, 0);
			row.Content = new DockPanel { Margin = new Thickness(depth * 20, 0, 0, 0), Children = { box, icon, kind, title } };
			AutomationProperties.SetName(row, name);
			list.Items.Add(row);
			row.IsSelected = row.IsEnabled && chosen.Contains(page.Id);
			if (below) foreach (var child in shell.Index.Children(page.Id)) AddRow(child, depth + 1, chosen);
		}

		IEnumerable<ListBoxItem> Rows { get { return list.Items.Cast<ListBoxItem>(); } }

		/// <summary>고른 문서. 화면에 보이는 순서다</summary>
		List<long> Picked() { return Rows.Where(r => r.IsSelected).Select(r => (long)r.Tag).ToList(); }

		void CheckAll(bool on)
		{
			checking = true;
			foreach (var row in Rows.Where(r => r.IsEnabled)) row.IsSelected = on;
			checking = false;
			Count();
		}

		void Count()
		{
			int count = list.SelectedItems.Count;
			picked.Text = count == 0 ? "" : count + "개 선택";
			all.IsChecked = count > 0 && count == Rows.Count(r => r.IsEnabled);
			foreach (var button in bulk) button.IsEnabled = count > 0;
		}

		void Bulk_(string action, Button button)
		{
			var ids = Picked();
			long? parentId = null;
			if (action == "move")
			{
				var to = Dialogs.PickPage(shell, "선택한 문서 이동", "이동", shell.Index.Holders, null, p => "옮긴 문서는 새 위치의 권한을 따릅니다.");
				if (to == null) return;
				parentId = to.Id;
			}
			else if (!Dialogs.Confirm(shell, "문서 " + ids.Count + "개와 그 하위 문서를 " + Actions[action] + "할까요?")) return;
			var before = shell.Index;
			Parts.Run(shell, button, "문서 " + Actions[action] + " 중", () => Bulk.Run(ids, action, parentId), done =>
			{
				shell.RefreshTree();
				if (action != "move") foreach (var result in done.Where(r => r.Ok)) shell.Forget(before, result.Id, "manage:" + spaceId);
				Finish(done.Select(r => new KeyValuePair<string, bool>(PageIndex.Name(before.Find(r.Id)) + " · " + (r.Ok ? Actions[action] + (r.Reason == null ? "" : " (" + r.Reason + ")") : r.Reason), r.Ok)).ToList());
			});
		}

		void Finish(List<KeyValuePair<string, bool>> lines)
		{
			int failed = lines.Count(l => !l.Value);
			results.Children.Clear();
			results.Children.Add(Theme.Section("결과"));
			results.Children.Add(Parts.Result("성공 " + (lines.Count - failed) + "건, 실패 " + failed + "건", failed == 0));
			foreach (var line in lines) results.Children.Add(Parts.Result(line.Key, line.Value));
			list.UnselectAll();
			if (shell.Index.Find(spaceId) != null) Refresh();
		}

		void ChooseFiles()
		{
			var files = Dialogs.OpenFiles(shell, "가져오기", "가져올 수 있는 파일|*.html;*.htm;*.md;*.txt;*.zip", true);
			if (files.Length == 0) return;
			Parts.Run(shell, import, "가져오는 중", () =>
			{
				if (files.Where(File.Exists).Sum(f => new FileInfo(f).Length) > Files.Limit) throw ApiException.BadRequest("한 번에 50 MB까지 가져올 수 있습니다.");
				return files.SelectMany(Import).ToList();
			}, done =>
			{
				shell.RefreshTree();
				Finish(done.Select(r => new KeyValuePair<string, bool>(r.Name + " · " + (r.Ok ? "가져옴" : r.Reason), r.Ok)).ToList());
			});
		}

		/// <summary>읽지 못한 파일이 있어도 나머지는 가져온다</summary>
		List<Importer.Result> Import(string file)
		{
			string name = Path.GetFileName(file);
			try
			{
				using (var stream = File.OpenRead(file)) return Importer.Run(spaceId, new[] { new Importer.Source { Name = name, Content = stream } });
			}
			catch (IOException e) { return new List<Importer.Result> { new Importer.Result { Name = name, Reason = e.Message } }; }
			catch (UnauthorizedAccessException e) { return new List<Importer.Result> { new Importer.Result { Name = name, Reason = e.Message } }; }
		}
	}
}
