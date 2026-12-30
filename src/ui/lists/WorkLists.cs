using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace DIMDesk
{
	/// <summary>내 초안: 이어서 쓰기, 읽기만 되는 초안, 폐기</summary>
	[View("drafts")]
	class DraftsView : ListScreen
	{
		const double Short = 66;
		readonly StackPanel list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };

		public DraftsView(Shell shell, string argument) : base(shell, "내 초안")
		{
			Content = Theme.Sheet(Theme.Stack(Theme.Heading("내 초안"), Theme.Note("내가 고쳤지만 아직 버전으로 저장하지 않은 문서입니다. 폐기해도 저장된 버전은 남습니다."), list));
			Refresh();
		}

		public override void Refresh() { Fill(list, Read(() => Drafts.List()), Row, "저장하지 않은 초안이 없습니다."); }

		static string TitleOf(Draft draft) { return draft.Title == "" ? "제목 없음" : draft.Title; }

		UIElement Row(Draft draft)
		{
			bool read = draft.State == "READ";
			var page = Shell.Index.Find(draft.PageId);
			string info = string.Join("　·　", new[]
			{
				read ? "편집 권한이 없어 읽기만 할 수 있습니다" : draft.VersionNo != null ? "v" + draft.VersionNo + " 뒤에 고침" : "저장한 버전 없음", draft.Others.Count > 0 ? string.Join(", ", draft.Others) + " 함께 고침" : "",
				Theme.Stamp(draft.UpdatedAt), page == null || page.ParentId == null ? "" : Shell.Index.Path(page.ParentId.Value)
			}.Where(t => t != ""));
			var text = Theme.Note(draft.Text);
			text.MaxHeight = Short;
			text.Margin = new Thickness(0, 5, 0, 0);
			var open = Theme.Button(read ? "전체 보기" : "이어서 쓰기", () =>
			{
				if (read) text.MaxHeight = double.IsInfinity(text.MaxHeight) ? Short : double.PositiveInfinity;
				else Shell.Open("page:" + draft.PageId);
			});
			var discard = read ? null : Theme.Flat(draft.VersionNo != null ? "폐기" : "휴지통으로", () => Discard(draft));
			return Line(Theme.Stack(Theme.Label(TitleOf(draft), 14, true), Theme.Note(info), draft.Text == "" ? null : text), open, discard);
		}

		void Discard(Draft draft)
		{
			if (draft.VersionNo == null)
			{
				var before = Shell.Index;
				if (Dialogs.Confirm(Shell, TitleOf(draft) + " 문서는 저장한 버전이 없습니다. 휴지통으로 옮길까요?") && Shell.Commit(() => Pages.MoveToTrash(draft.PageId))) Shell.Forget(before, draft.PageId, "drafts");
			}
			else if (Dialogs.Confirm(Shell, TitleOf(draft) + " 초안을 버리고 v" + draft.VersionNo + "(으)로 되돌릴까요?" + (draft.Others.Count > 0 ? " " + string.Join(", ", draft.Others) + " 님이 고친 내용도 함께 사라집니다." : "") + " 버린 내용은 복구할 수 없습니다."))
			{
				Shell.Commit(() => Versions.DiscardDraft(draft.PageId, draft.Revision));
			}
			Refresh();
		}
	}

	/// <summary>내 작업: 문서의 할 일과 프로젝트 보드에서 내가 맡은 것</summary>
	[View("tasks")]
	class TasksView : ListScreen
	{
		readonly StackPanel list = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
		readonly CheckBox done;
		List<MyTask> tasks;

		public TasksView(Shell shell, string argument) : base(shell, "내 작업")
		{
			done = Theme.Check("완료한 작업 보기", false, on => Draw());
			done.Margin = new Thickness(0, 10, 0, 0);
			Content = Theme.Sheet(Theme.Stack(Theme.Heading("내 작업"), Theme.Note("문서의 할 일에 @내 이름이 있거나 프로젝트 보드의 담당자가 나인 항목입니다. 여기서 완료하면 문서에도 반영됩니다."), done, list));
			Refresh();
		}

		public override void Refresh()
		{
			tasks = Read(() => Tasks.Mine());
			Draw();
		}

		void Draw()
		{
			string today = Clock.Today();
			Fill(list, tasks.Where(t => done.IsChecked == true || !t.Done).ToList(), t => Row(t, today), tasks.Count > 0 ? "남은 작업이 없습니다." : "맡은 작업이 없습니다.");
		}

		UIElement Row(MyTask task, string today)
		{
			bool late = !task.Done && task.Due != "" && string.CompareOrdinal(task.Due, today) < 0;
			var text = Theme.Label(task.Text == "" ? "내용 없음" : task.Text, 14, false, task.Done ? Theme.Muted : null);
			if (task.Done) text.TextDecorations = TextDecorations.Strikethrough;
			var page = Kit.Link(task.PageTitle == "" ? "제목 없음" : task.PageTitle, () => Shell.Open("page:" + task.PageId));
			page.FontSize = 12;
			var check = Theme.Check("완료", task.Done, on =>
			{
				if (Shell.Try(() => Shell.Session.Write(() => Tasks.Check(task.PageId, task.Source, task.Index, task.Text, on))))
				{
					task.Done = on;
					Draw();
				}
				else Refresh();
			});
			check.Content = null;
			check.VerticalAlignment = VerticalAlignment.Top;
			check.Margin = new Thickness(0, 3, 10, 0);
			check.IsEnabled = task.Editable;
			if (!task.Editable)
			{
				check.ToolTip = "편집 권한이 없는 문서입니다";
				ToolTipService.SetShowOnDisabled(check, true);
			}
			return Line(new DockPanel { Children = { check, Theme.Stack(text, page) } }, Theme.Label(task.Due, 12, late, late ? Theme.Danger : Theme.Muted));
		}
	}

	/// <summary>블로그: 날짜순 글 목록. 공간과 달로 좁힌다</summary>
	[View("blog")]
	class BlogView : ListScreen
	{
		readonly StackPanel list = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
		readonly ComboBox space, month;
		readonly Button write;
		List<Page> posts;
		bool filling;

		public BlogView(Shell shell, string argument) : base(shell, "블로그")
		{
			var none = new[] { Theme.Option("", "") };
			Action<string> changed = value => { if (!filling) Draw(); };
			space = Theme.Select("공간", none, null, changed);
			month = Theme.Select("달", none, null, changed);
			write = Theme.Primary("글 쓰기", Write);
			Content = Theme.Sheet(Theme.Stack(Theme.Heading("블로그"), Theme.Row(space, month, write), list));
			Refresh();
		}

		static string Month(Page page) { return Theme.Stamp(page.CreatedAt).Substring(0, 7); }

		Page Root(Page page) { return Shell.Index.Root(page.Id); }

		static string Text(Page page) { return Html.Fragment(page.Content).InnerText().Trim(); }

		public override void Refresh()
		{
			posts = Read(() => Pages.Active()).Where(p => p.Kind == PageIndex.Blog && Shell.Index.Find(p.Id) != null && (p.Title != "" || PageIndex.Writable(p) || Text(p) != "")).OrderByDescending(p => p.CreatedAt).ToList();
			filling = true;
			Choices(space, new[] { Theme.Option("", "모든 공간") }.Concat(posts.Select(Root).Distinct().Select(p => Theme.Option(p.Id, PageIndex.Name(p)))), Theme.Chosen(space));
			Choices(month, new[] { Theme.Option("", "모든 달") }.Concat(posts.Select(Month).Distinct().Select(m => Theme.Option(m, m))), Theme.Chosen(month));
			filling = false;
			write.Visibility = Shell.Disabled.Contains(PageIndex.Blog) ? Visibility.Collapsed : Visibility.Visible;
			Draw();
		}

		void Draw()
		{
			string spaceId = Theme.Chosen(space), when = Theme.Chosen(month);
			Fill(list, posts.Where(p => (spaceId == "" || Root(p).Id.ToString() == spaceId) && (when == "" || Month(p) == when)).ToList(), p =>
			{
				var card = Theme.CardButton(PageIndex.Name(p), null, () => Shell.Actions.Open(p));
				var text = Theme.Label(Text(p).Cut(300), 13, false, Theme.Muted);
				text.MaxHeight = 66;
				text.Margin = new Thickness(0, 6, 0, 0);
				card.Content = Theme.Stack(Theme.Label(PageIndex.Name(p), 17, true), Theme.Note(string.Join("　·　", p.Author ?? "미상", Theme.Stamp(p.CreatedAt), PageIndex.Name(Root(p)))), text.Text == "" ? null : text);
				return card;
			}, "글이 없습니다.");
		}

		void Write()
		{
			var places = Shell.Index.Holders.Where(p => p.Space).ToList();
			var mine = Shell.Index.Mine;
			var first = places.FirstOrDefault(p => p.Id.ToString() == Theme.Chosen(space)) ?? places.FirstOrDefault(p => p != mine) ?? mine;
			var note = Theme.Note("");
			note.Margin = new Thickness(0, 0, 0, 12);
			ComboBox to = null;
			Action hint = () => note.Text = Theme.Chosen(to) == mine.Id.ToString() ? "개인 공간의 글은 나만 볼 수 있습니다." : "이 공간의 멤버가 볼 수 있습니다.";
			to = Theme.Select("올릴 공간", places.Select(p => Theme.Option(p.Id, PageIndex.Name(p))), first.Id.ToString(), value => hint());
			hint();
			Kit.Panel(Shell, "글 쓰기", Kit.Labeled("올릴 공간", to), note, Theme.Row(Theme.Primary("쓰기", () =>
			{
				Shell.ClosePanel();
				Shell.Actions.Add(Shell.Index.Find(long.Parse(Theme.Chosen(to))), PageIndex.Blog);
			})));
		}
	}

	/// <summary>모든 첨부파일 목록</summary>
	[View("files")]
	class FilesView : ListScreen
	{
		class Row
		{
			public string Id { get; set; }
			public long PageId { get; set; }
			public string Name { get; set; }
			public string Page { get; set; }
			public string Size { get; set; }
			public string Date { get; set; }
		}

		readonly TextBox word = Theme.Input("파일 검색", "파일 이름 또는 페이지 검색");
		readonly ListView table = new ListView { Margin = new Thickness(0, 14, 0, 0) };
		readonly TextBlock none = Theme.Empty("");
		List<Row> rows;

		public FilesView(Shell shell, string argument) : base(shell, "파일")
		{
			var grid = new GridView();
			grid.Columns.Add(new GridViewColumn { Header = "이름", Width = 340, CellTemplate = LinkCell("Name", "내려받기") });
			grid.Columns.Add(new GridViewColumn { Header = "페이지", Width = 360, CellTemplate = LinkCell("Page", "페이지 열기") });
			grid.Columns.Add(new GridViewColumn { Header = "크기", Width = 90, DisplayMemberBinding = new Binding("Size") });
			grid.Columns.Add(new GridViewColumn { Header = "첨부 시각", Width = 140, DisplayMemberBinding = new Binding("Date") });
			table.View = grid;
			AutomationProperties.SetName(table, "파일");
			TextSearch.SetTextPath(table, "Name");
			table.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
			{
				var button = e.OriginalSource as Button;
				var row = button == null ? null : button.DataContext as Row;
				if (row == null) return;
				if (Equals(button.ToolTip, "내려받기")) Save(row);
				else Shell.Open("page:" + row.PageId);
			}));
			word.TextChanged += (s, e) => Draw();
			var head = Theme.Stack(Theme.Heading("파일"), word, none);
			DockPanel.SetDock(head, Dock.Top);
			// 파일이 많아도 보이는 줄만 만들도록 화면 높이에 맞춘다
			Content = new Border { Background = Theme.Panel, Padding = new Thickness(32, 26, 32, 24), Child = new DockPanel { MaxWidth = 960, Children = { head, table } } };
			Refresh();
		}

		static DataTemplate LinkCell(string name, string tip)
		{
			return (DataTemplate)XamlReader.Parse("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Button Style='{DynamicResource Link}' ToolTip='" + tip + "' AutomationProperties.Name='{Binding " + name
				+ "}'><TextBlock Text='{Binding " + name + "}' TextTrimming='CharacterEllipsis'/></Button></DataTemplate>");
		}

		public override void Refresh()
		{
			rows = Read(() => Files.All()).Where(f => { var page = Shell.Index.Find(f.PageId); return page != null && !page.Frozen; })
				.Select(f => new Row { Id = f.Id, PageId = f.PageId, Name = f.Name, Page = Shell.Index.Path(f.PageId), Size = Theme.Size(f.SizeBytes), Date = Theme.Stamp(f.CreatedAt) }).ToList();
			Draw();
		}

		void Draw()
		{
			string text = word.Text.Trim().ToLowerInvariant();
			var found = rows.Where(r => (r.Name + " " + r.Page).ToLowerInvariant().Contains(text)).ToList();
			table.ItemsSource = found;
			table.Visibility = found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
			none.Visibility = found.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
			none.Text = rows.Count > 0 ? "검색 결과가 없습니다." : "아직 첨부한 파일이 없습니다.";
		}

		void Save(Row row)
		{
			string to = Dialogs.SaveFile(Shell, "다른 이름으로 저장", string.Concat(row.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)), "모든 파일|*.*");
			if (to == null) return;
			Shell.Try(() =>
			{
				string from = Read(() => Files.Content(Files.Get(row.Id)));
				try { File.Copy(from, to, true); }
				catch (IOException e) { throw ApiException.BadRequest("파일을 저장하지 못했습니다.\n" + e.Message); }
				catch (UnauthorizedAccessException e) { throw ApiException.BadRequest("파일을 저장하지 못했습니다.\n" + e.Message); }
				Shell.Toast(row.Name + " 파일을 저장했습니다.", null, null);
			});
		}
	}
}
