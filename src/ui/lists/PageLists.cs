using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DIMDesk
{
	/// <summary>홈: 최근 페이지와 즐겨찾기</summary>
	[View("home")]
	class HomeView : ListScreen
	{
		readonly StackPanel recent = new StackPanel(), starred = new StackPanel();

		public HomeView(Shell shell, string argument) : base(shell, "홈")
		{
			Content = Theme.Sheet(Theme.Stack(Theme.Heading("홈"), Theme.Section("최근 페이지"), recent, Theme.Section("즐겨찾기"), starred));
			Refresh();
		}

		public override void Refresh()
		{
			Links(recent, RecentView.Pages(Shell).Take(4).ToList());
			Links(starred, FavoritesView.Pages(Shell));
		}
	}

	/// <summary>최근 본 페이지</summary>
	[View("recent")]
	class RecentView : ListScreen
	{
		readonly StackPanel list = new StackPanel();

		public RecentView(Shell shell, string argument) : base(shell, "최근")
		{
			Content = Theme.Sheet(Theme.Stack(Theme.Heading("최근"), list));
			Refresh();
		}

		internal static List<Page> Pages(Shell shell) { return shell.Recent.Select(shell.Index.Find).Where(p => p != null).ToList(); }

		public override void Refresh() { Links(list, Pages(Shell)); }
	}

	/// <summary>즐겨찾기</summary>
	[View("favorites")]
	class FavoritesView : ListScreen
	{
		readonly StackPanel list = new StackPanel();

		public FavoritesView(Shell shell, string argument) : base(shell, "즐겨찾기")
		{
			Content = Theme.Sheet(Theme.Stack(Theme.Heading("즐겨찾기"), list));
			Refresh();
		}

		internal static List<Page> Pages(Shell shell) { return shell.Index.Documents.Where(p => p.Favorite).ToList(); }

		public override void Refresh() { Links(list, Pages(Shell)); }
	}

	/// <summary>팀스페이스 첫 화면</summary>
	[View("space")]
	class SpaceView : ListScreen
	{
		readonly long id;
		readonly StackPanel box = new StackPanel();

		public SpaceView(Shell shell, string argument) : base(shell, "")
		{
			long.TryParse(argument, out id);
			if (Space == null) throw ApiException.NotFound("공간이 없습니다.");
			Content = Theme.Sheet(box);
			Refresh();
		}

		Page Space { get { return Shell.Index.Find(id); } }

		public override string Title { get { return Space == null ? "제목 없음" : PageIndex.Name(Space); } }

		public override IDictionary<string, Action> Commands { get { return new Dictionary<string, Action> { { "share", () => new SharePanel(Shell, this, id) } }; } }

		public override bool IsOn(string command) { return command == "share" && Shell.PanelTitle == SharePanel.Name_; }

		public override void Refresh()
		{
			box.Children.Clear();
			var space = Space;
			if (space == null)
			{
				box.Children.Add(Theme.Empty("공간이 없습니다."));
				return;
			}
			bool watching = Read(() => Social.Get(id)).Watching;
			Button add = null, more = null;
			if (PageIndex.Writable(space)) add = Theme.Primary("＋ 콘텐츠 추가", () => Shell.Actions.ChooseKind(add, Space));
			var watch = Theme.Button(watching ? "구독 중" : "이 공간 구독", () =>
			{
				if (Shell.Try(() => Shell.Session.Write(() => Social.Watch(id, !watching)))) Refresh();
			});
			more = Theme.IconButton("\uE712", "더보기", () => Dialogs.Popup(Shell.Actions.Menu(Space), more));
			var list = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
			Links(list, Shell.Index.Children(id));
			box.Children.Add(Theme.Heading(PageIndex.Name(space)));
			box.Children.Add(Theme.Row(new UIElement[] { add, watch, more }.Where(b => b != null).ToArray()));
			box.Children.Add(list);
		}
	}

	/// <summary>보관함: 직접 보관한 문서. 함께 보관된 하위 문서 수를 보여 준다</summary>
	[View("archive")]
	class ArchiveView : ListScreen
	{
		readonly StackPanel list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };

		public ArchiveView(Shell shell, string argument) : base(shell, "보관함")
		{
			Content = Theme.Sheet(Theme.Stack(Theme.Heading("보관함"), Theme.Note("보관한 문서는 목록과 검색에 나오지 않고 고칠 수 없습니다. 내용과 이력은 그대로 있습니다."), list));
			Refresh();
		}

		public override void Refresh()
		{
			Fill(list, Shell.Index.All.Where(p => p.Archived).ToList(), p =>
			{
				int count = Shell.Index.CountBelow(p.Id);
				var restore = p.Role == Role.VIEWER ? null : Theme.Button("보관 해제", () => { if (Shell.Commit(() => Pages.Archive(p.Id, false))) Refresh(); });
				return Line(Theme.Stack(Kit.Link(PageIndex.Name(p), () => Shell.Actions.Open(p)), Theme.Note(Shell.Index.Path(p.Id) + (count > 0 ? "　·　하위 문서 " + count + "개" : ""))), restore);
			}, "비어 있습니다.");
		}
	}

	/// <summary>휴지통: 복원, 영구 삭제, 비우기</summary>
	[View("trash")]
	class TrashView : ListScreen
	{
		readonly StackPanel list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
		readonly Button empty;
		/// <summary>휴지통에 있는 것까지 모든 문서</summary>
		PageIndex all;
		List<Page> deleted;

		public TrashView(Shell shell, string argument) : base(shell, "휴지통")
		{
			empty = Theme.Button("휴지통 비우기", () => Erase(deleted.Where(p => p.Role == Role.MANAGER).ToList(), () => Trash.Empty()));
			empty.HorizontalAlignment = HorizontalAlignment.Left;
			Content = Theme.Sheet(Theme.Stack(Theme.Heading("휴지통"), empty, list));
			Refresh();
		}

		public override void Refresh()
		{
			Read(() =>
			{
				all = new PageIndex(Pages.All(), Shell.Session.User.Id);
				deleted = Trash.List();
				return 0;
			});
			empty.Visibility = deleted.Any(p => p.Role == Role.MANAGER) ? Visibility.Visible : Visibility.Collapsed;
			Fill(list, deleted, p => Line(Theme.Stack(Theme.Label((p.Space ? "팀스페이스 · " : "") + PageIndex.Name(p), 14), Theme.Note(all.Path(p.Id))),
				Theme.Button("복원", () => Restore(p)),
				// 이력까지 사라지므로 영구 삭제는 공간 관리자만 한다
				p.Role == Role.MANAGER ? Kit.Danger("영구 삭제", () => Erase(new List<Page> { p }, () => Trash.Purge(p.Id))) : null), "비어 있습니다.");
		}

		void Erase(List<Page> pages, Action job)
		{
			// 함께 지워지는 하위 페이지까지 센다
			int count = all.All.Count(p => all.Chain(p.Id).Any(c => pages.Any(d => d.Id == c.Id)));
			if (Dialogs.Confirm(Shell, "페이지 " + count + "개와 이력, 댓글, 첨부를 영구 삭제할까요?\n되돌릴 수 없습니다.") && Shell.Commit(job)) Refresh();
		}

		void Restore(Page page)
		{
			long? parentId = null;
			string title = null;
			Action send = () =>
			{
				if (!Shell.Commit(() => Trash.Restore(page.Id, parentId, title))) return;
				Refresh();
				Shell.Actions.Open(Shell.Index.Find(page.Id));
			};
			if (page.Space)
			{
				send();
				return;
			}
			bool lost = Shell.Index.Find(page.ParentId.Value) == null;
			bool same = !page.Title.Blank() && all.All.Any(p => p.ParentId == page.ParentId && !p.Deleted && p.Title.Trim().Same(page.Title.Trim()));
			if (!lost && !same)
			{
				send();
				return;
			}
			var name = new Field("새 제목", page.Title);
			var place = new Field("복원할 위치") { Choices = Shell.Index.Holders.Where(p => page.Kind != PageIndex.Blog || p.Space).Select(p => Theme.Option(p.Id, Shell.Index.Path(p.Id))).ToList() };
			string reason = lost ? "원래 있던 상위 페이지가 휴지통에 있습니다. 복원할 위치를 고르세요." : "같은 위치에 같은 제목의 페이지가 있습니다. 새 제목을 입력하세요.";
			// 창 안에서 되살려, 제목이 또 겹치면 이유를 보고 고칠 수 있게 한다
			bool done = Dialogs.Form(Shell, "복원", "복원", reason, () => Shell.Session.Write(() => { Trash.Restore(page.Id, lost ? long.Parse(place.Value) : (long?)null, name.Value.Trim()); }), lost ? new[] { place, name } : new[] { name });
			if (!done) return;
			Shell.RefreshTree();
			Refresh();
			Shell.Actions.Open(Shell.Index.Find(page.Id));
		}
	}

	/// <summary>제목, 본문, 보드, 첨부 이름, 라벨 검색. 공간, 작성자, 라벨로 좁힌다</summary>
	[View("search")]
	class SearchView : ListScreen
	{
		readonly TextBox word = Theme.Input("검색어", "제목 또는 본문 검색");
		readonly ComboBox space, author, label;
		readonly TextBlock count = Theme.Note("");
		readonly StackPanel results = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
		readonly Button reset;
		readonly DispatcherTimer wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
		List<Page> found;
		string asked;
		bool filling;

		public SearchView(Shell shell, string argument) : base(shell, "검색")
		{
			var none = new[] { Theme.Option("", "") };
			Action<string> changed = value => { if (!filling) Show(); };
			space = Theme.Select("공간", none, null, changed);
			author = Theme.Select("작성자", none, null, changed);
			label = Theme.Select("라벨", none, null, changed);
			reset = Theme.Button("필터 초기화", () => { Arrive(""); word.Focus(); });
			// 글자마다 모든 본문을 뒤지지 않게 잠깐 기다린다
			wait.Tick += (s, e) => { wait.Stop(); Show(); };
			word.TextChanged += (s, e) =>
			{
				if (filling) return;
				wait.Stop();
				wait.Start();
			};
			var filters = Theme.Row(space, author, label, reset);
			filters.Margin = new Thickness(0, 10, 0, 4);
			Content = Theme.Sheet(Theme.Stack(Theme.Heading("검색"), word, filters, count, results));
			Refresh();
			Kit.Focus(word);
		}

		static string AuthorKey(Page page) { return page.AuthorId == null ? "none" : page.AuthorId.ToString(); }

		static IEnumerable<KeyValuePair<string, string>> Sorted(string all, IEnumerable<KeyValuePair<string, string>> options)
		{
			return new[] { Theme.Option("", all) }.Concat(options.GroupBy(o => o.Key).Select(g => g.First()).OrderBy(o => o.Value, StringComparer.CurrentCulture));
		}

		void FillFilters(string spaceId, string authorId, string labelName)
		{
			var pages = Shell.Index.Documents;
			filling = true;
			Choices(space, Sorted("모든 공간", pages.Select(p => Shell.Index.Root(p.Id)).Select(p => Theme.Option(p.Id, PageIndex.Name(p)))), spaceId);
			Choices(author, Sorted("모든 작성자", pages.Select(p => Theme.Option(AuthorKey(p), p.Author ?? "미상"))), authorId);
			Choices(label, Sorted("모든 라벨", pages.SelectMany(p => p.Labels).Select(l => Theme.Option(l, l))), labelName);
			filling = false;
		}

		public override void Refresh()
		{
			asked = null;
			FillFilters(Theme.Chosen(space), Theme.Chosen(author), Theme.Chosen(label));
			Show();
		}

		/// <summary>"q=설계&amp;label=회의" 처럼 q, space, author, label 을 받는다. 없는 것은 비운다</summary>
		public override void Arrive(string query)
		{
			var given = query.Split('&').Select(p => p.Split(new[] { '=' }, 2)).Where(p => p.Length == 2).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1]));
			Func<string, string> value = name => { string text; return given.TryGetValue(name, out text) ? text : ""; };
			filling = true;
			word.Text = value("q");
			filling = false;
			FillFilters(value("space"), value("author"), value("label"));
			Show();
			Kit.Focus(word);
		}

		void Show()
		{
			wait.Stop();
			string text = word.Text.Trim(), spaceId = Theme.Chosen(space), authorId = Theme.Chosen(author), labelName = Theme.Chosen(label);
			if (asked != text)
			{
				found = text == "" ? Shell.Index.Documents : Read(() => Pages.Search(text, null, null, null));
				asked = text;
			}
			// 방금 다른 곳에서 지운 문서는 뺀다
			var list = found.Select(p => Shell.Index.Find(p.Id)).Where(p => p != null && !p.Frozen && (spaceId == "" || Shell.Index.Root(p.Id).Id.ToString() == spaceId) && (authorId == "" || AuthorKey(p) == authorId)
				&& (labelName == "" || p.Labels.Contains(labelName))).ToList();
			count.Text = list.Count + "건";
			reset.Visibility = word.Text != "" || spaceId != "" || authorId != "" || labelName != "" ? Visibility.Visible : Visibility.Collapsed;
			if (list.Count > 0) Links(results, list);
			else Fill(results, list, null, "검색 결과가 없습니다.");
		}
	}
}
