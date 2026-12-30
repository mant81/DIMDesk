using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DIMDesk
{
	/// <summary>읽을 수 있는 문서와 공간의 목록. 본문은 없다. 휴지통에 있는 것은 빠진다</summary>
	class PageIndex
	{
		public const string Blog = "블로그";

		public readonly List<Page> All;
		/// <summary>내 개인 공간</summary>
		public readonly Page Mine;
		readonly Dictionary<long, Page> byId;
		readonly ILookup<long, Page> byParent;

		public PageIndex(List<Page> pages, long userId)
		{
			All = pages;
			byId = pages.ToDictionary(p => p.Id);
			byParent = pages.Where(p => p.ParentId != null).ToLookup(p => p.ParentId.Value);
			Mine = pages.FirstOrDefault(p => p.Space && p.OwnerId == userId);
		}

		/// <summary>없으면 null</summary>
		public Page Find(long id)
		{
			Page page;
			return byId.TryGetValue(id, out page) ? page : null;
		}

		public static string Name(Page page) { return string.IsNullOrEmpty(page.Title) ? "제목 없음" : page.Title; }

		/// <summary>공간부터 이 문서까지</summary>
		public List<Page> Chain(long id)
		{
			var chain = new List<Page>();
			for (var page = Find(id); page != null; page = page.ParentId == null ? null : Find(page.ParentId.Value)) chain.Insert(0, page);
			return chain;
		}

		public string Path(long id) { return string.Join("  /  ", Chain(id).Select(Name)); }

		/// <summary>문서가 들어 있는 공간. 없으면 null</summary>
		public Page Root(long id) { return Chain(id).FirstOrDefault(); }

		/// <summary>트리에 보일 하위 문서. 블로그 글과 보관한 문서는 빠진다</summary>
		public List<Page> Children(long id) { return byParent[id].Where(p => !p.Frozen && p.Kind != Blog).ToList(); }

		/// <summary>보관한 것과 블로그 글까지 모든 하위 문서의 수</summary>
		public int CountBelow(long id) { return byParent[id].Sum(p => 1 + CountBelow(p.Id)); }

		public List<Page> Teams { get { return All.Where(p => p.Space && p != Mine).ToList(); } }

		public static bool Writable(Page page) { return page.CanEdit() && !page.Frozen; }

		/// <summary>콘텐츠를 넣을 수 있는 곳</summary>
		public List<Page> Holders { get { return All.Where(p => Writable(p) && p.Kind != Blog).ToList(); } }

		/// <summary>공간과 보관한 문서를 뺀 문서</summary>
		public List<Page> Documents { get { return All.Where(p => !p.Space && !p.Frozen).ToList(); } }
	}

	/// <summary>트리와 메뉴에서 문서에 하는 일. 문서 화면의 같은 명령도 이것을 부른다</summary>
	class PageActions
	{
		public static readonly string[] Kinds = { "라이브 문서", "페이지", "화이트보드", "데이터베이스", "스마트 링크", "폴더" };
		readonly Shell shell;

		public PageActions(Shell shell) { this.shell = shell; }

		PageIndex Index { get { return shell.Index; } }

		static string KeyOf(Page page) { return (page.Space ? "space:" : "page:") + page.Id; }

		public void Open(Page page) { shell.Open(KeyOf(page)); }

		/// <summary>열고 그 탭에 왔는지 알려 준다. 쓰던 문서를 저장하지 못하면 탭이 바뀌지 않는다</summary>
		bool Show(Page page)
		{
			Open(page);
			return shell.CurrentKey == KeyOf(page) || page.Space && shell.CurrentKey == "home";
		}

		public void Add(Page parent, string kind)
		{
			if (parent == null || !PageIndex.Writable(parent))
			{
				Dialogs.Message(shell, "편집 권한이 없습니다.");
				return;
			}
			Page page = null;
			if (!shell.Commit(() => page = Pages.Create(parent.Id, "", kind))) return;
			shell.Settings.Fold(parent.Id, false);
			shell.Open("page:" + page.Id + "?new");
		}

		/// <summary>콘텐츠 종류 메뉴. 관리자가 끈 기능은 빠진다</summary>
		public IEnumerable<MenuItem> KindItems(Func<Page> parent)
		{
			foreach (string kind in Kinds.Where(k => !shell.Disabled.Contains(k)))
			{
				string chosen = kind;
				var item = Theme.Item(kind, () => Add(parent(), chosen), kind == "페이지" ? "Ctrl+N" : null);
				item.Icon = Theme.KindIcon(kind);
				yield return item;
			}
		}

		/// <summary>at 아래에 콘텐츠 종류 메뉴를 연다</summary>
		public void ChooseKind(UIElement at, Page parent)
		{
			var menu = new ContextMenu();
			AutomationProperties.SetName(menu, "콘텐츠 추가");
			foreach (var item in KindItems(() => parent)) menu.Items.Add(item);
			Dialogs.Popup(menu, at);
		}

		public void NewSpace()
		{
			Page space = null;
			var name = new Field("팀 이름");
			if (!shell.Leave()) return;
			if (!Dialogs.Form(shell, "팀스페이스 추가", "만들기", null, () => space = shell.Session.Write(() => Pages.CreateSpace(name.Value)), name)) return;
			shell.RefreshTree();
			Open(space);
		}

		public void RenameSpace(Page space)
		{
			string next = Dialogs.Prompt(shell, "이름 바꾸기", "팀스페이스 이름", space.Title);
			if (!string.IsNullOrEmpty(next) && next != space.Title) shell.Commit(() => Pages.RenameSpace(space.Id, next));
		}

		public void RemoveSpace(Page space)
		{
			if (!Dialogs.Confirm(shell, PageIndex.Name(space) + " 팀스페이스와 페이지 " + Index.CountBelow(space.Id) + "개를 휴지통으로 옮길까요?")) return;
			var before = Index;
			if (!shell.Commit(() => Pages.DeleteSpace(space.Id))) return;
			shell.Forget(before, space.Id, "home");
			Undo("팀스페이스를 휴지통으로 옮겼습니다.", () => Trash.Restore(space.Id, null, null));
		}

		void Undo(string text, Action job) { shell.Toast(text, "되돌리기", () => shell.Commit(job)); }

		/// <summary>지우거나 보관한 뒤 갈 곳</summary>
		string Above(Page page)
		{
			var parent = page.ParentId == null ? null : Index.Find(page.ParentId.Value);
			return page.Kind == PageIndex.Blog ? "blog" : parent == null || parent == Index.Mine ? "home" : KeyOf(parent);
		}

		public void ToTrash(Page page)
		{
			var before = Index;
			string next = Above(page);
			if (!shell.Commit(() => Pages.MoveToTrash(page.Id))) return;
			shell.Forget(before, page.Id, next);
			Undo(PageIndex.Name(page) + " 문서를 휴지통으로 옮겼습니다.", () => Trash.Restore(page.Id, null, null));
		}

		public void Archive(Page page)
		{
			if (!Dialogs.Confirm(shell, PageIndex.Name(page) + " 문서를 하위 문서와 함께 보관할까요?\n목록과 검색에서 빠지고 고칠 수 없습니다. 보관함에서 되돌릴 수 있습니다.")) return;
			var before = Index;
			string next = Above(page);
			if (!shell.Commit(() => Pages.Archive(page.Id, true))) return;
			shell.Forget(before, page.Id, next);
			Undo(PageIndex.Name(page) + " 문서를 보관했습니다.", () => Pages.Archive(page.Id, false));
		}

		public void Copy(Page page)
		{
			Page copy = null;
			if (shell.Commit(() => copy = PageCopy.Copy(page.Id))) Open(copy);
		}

		public void CopyLink(Page page)
		{
			string url = (page.Space ? "/spaces/" : "/pages/") + page.Id;
			if (!Dialogs.Copy(url))
			{
				Dialogs.Prompt(shell, "링크 복사", "링크를 복사하세요.", url);
				return;
			}
			shell.Toast("링크를 복사했습니다. 권한이 있는 사람만 열 수 있습니다.", null, null);
		}

		/// <summary>같은 상위 안에서 한 칸 위나 아래로</summary>
		public void Reorder(Page page, int step)
		{
			var list = Index.Children(page.ParentId.Value);
			int now = list.FindIndex(p => p.Id == page.Id), at = now + step;
			if (now >= 0 && at >= 0 && at < list.Count) Place(page, list[at], step < 0);
		}

		void Place(Page page, Page target, bool before)
		{
			shell.Commit(() => Pages.Move(page.Id, target.ParentId.Value, before ? target.Id : (long?)null, before ? (long?)null : target.Id));
		}

		/// <summary>끌어 놓은 결과. zone 은 before, after, into</summary>
		public void Drop(Page page, Page target, string zone)
		{
			// 트리의 행은 지난 색인의 Page 를 들고 있을 수 있어 번호로 비교한다
			if (page.Id == target.Id) return;
			if (zone == "into")
			{
				Move(page, target);
				return;
			}
			var parent = Index.Find(target.ParentId.Value);
			if (parent == null || !PageIndex.Writable(parent) || Index.Chain(target.Id).Any(p => p.Id == page.Id)) return;
			// 같은 상위 안에서는 순서만 바뀐다. 상위가 달라지면 권한 변화를 확인한 뒤 옮긴다
			if (page.ParentId == target.ParentId) Place(page, target, zone == "before");
			else Move(page, parent, zone == "before" ? target.Id : (long?)null, zone == "after" ? target.Id : (long?)null);
		}

		/// <summary>새 위치를 골라 옮긴다. 끌어 놓았으면 target 이 미리 골라진다</summary>
		public void Move(Page page, Page target = null, long? beforeId = null, long? afterId = null)
		{
			var allowed = Index.Holders.Where(p => p.Id != page.ParentId && !Index.Chain(p.Id).Any(c => c.Id == page.Id) && (page.Kind != PageIndex.Blog || p.Space)).ToList();
			if (allowed.Count == 0 || target != null && !allowed.Any(p => p.Id == target.Id))
			{
				Dialogs.Message(shell, "현재 위치 또는 하위 페이지로 이동할 수 없습니다.");
				return;
			}
			var chosen = Dialogs.PickPage(shell, "페이지 이동 - " + PageIndex.Name(page), "이동", allowed, target == null ? (long?)null : target.Id, to => MoveNote(page, to));
			if (chosen == null) return;
			bool same = target != null && chosen.Id == target.Id;
			if (shell.Commit(() => Pages.Move(page.Id, chosen.Id, same ? beforeId : null, same ? afterId : null))) Open(page);
		}

		internal string MoveNote(Page page, Page to)
		{
			var root = Index.Root(to.Id);
			string access = Index.Root(page.Id) == root ? "새 상위 페이지 권한을 상속합니다."
				: root == Index.Mine ? "나만 접근할 수 있게 됩니다." : PageIndex.Name(root) + " 멤버에게 공개됩니다. 기존 접근 권한이 변경됩니다.";
			return "하위 페이지 " + Index.CountBelow(page.Id) + "개 포함\n" + access;
		}

		/// <summary>HTML ZIP 으로 저장한다. 공간도 된다</summary>
		public void Export(Page page, bool children)
		{
			if (!shell.Leave()) return;
			string name = string.Concat(PageIndex.Name(page).Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Cut(100);
			string path = Dialogs.SaveFile(shell, children ? "하위 문서까지 내보내기" : "HTML로 내보내기", name + ".zip", "ZIP 파일|*.zip");
			if (path == null) return;
			shell.Session.Background("내보내는 중", () => shell.Session.Read(() =>
			{
				var bundle = Exporter.Collect(page.Id, children);
				// 중간에 실패하면 깨진 파일을 남기지 않게 다 만든 뒤 옮긴다
				string part = path + ".part";
				try
				{
					using (var file = System.IO.File.Create(part)) Exporter.Write(bundle, file);
					System.IO.File.Copy(part, path, true);
				}
				finally { System.IO.File.Delete(part); }
				return bundle.Excluded;
			}), excluded => shell.Toast(excluded == 0 ? "내보냈습니다." : "내보냈습니다. 제한한 문서 " + excluded + "개는 넣지 않았습니다.", "폴더 열기",
				() => Dialogs.Start("explorer.exe", "/select,\"" + path + "\"")));
		}

		/// <summary>더보기 메뉴</summary>
		public ContextMenu Menu(Page page)
		{
			var menu = new ContextMenu();
			AutomationProperties.SetName(menu, PageIndex.Name(page) + " 메뉴");
			Action<bool, string, string, Action> line = (show, text, glyph, job) => { if (show) menu.Items.Add(Theme.Item(text, job, null, glyph)); };
			Action rule = () => { if (menu.Items.Count > 0 && !(menu.Items[menu.Items.Count - 1] is Separator)) menu.Items.Add(new Separator()); };
			bool edit = PageIndex.Writable(page), doc = !page.Space, blog = page.Kind == PageIndex.Blog;
			if (edit && !blog)
			{
				var add = Theme.Item("콘텐츠 추가", null, null, "\uE710");
				foreach (var item in KindItems(() => page)) add.Items.Add(item);
				menu.Items.Add(add);
			}
			line(true, "공유 및 권한", "\uE72D", () => { if (Show(page)) shell.Run("share"); });
			line(doc && edit, "템플릿 추가", "\uE8A5", () => { if (Show(page)) shell.Run("template"); });
			line(doc, "링크 복사", "\uE71B", () => CopyLink(page));
			rule();
			if (doc && edit)
			{
				var list = Index.Children(page.ParentId.Value);
				int at = list.FindIndex(p => p.Id == page.Id);
				line(true, "복사본 만들기", "\uE8C8", () => Copy(page));
				line(!blog && at > 0, "위로 옮기기", "\uE70E", () => Reorder(page, -1));
				line(!blog && at >= 0 && at < list.Count - 1, "아래로 옮기기", "\uE70D", () => Reorder(page, 1));
				line(true, "이동", "\uE8DE", () => Move(page));
				rule();
			}
			line(doc, "인쇄 · PDF 저장", "\uE749", () => { if (Show(page)) shell.Run("print"); });
			line(doc, "HTML로 내보내기", "\uEDE1", () => Export(page, false));
			line(doc, "하위 문서까지 내보내기", "\uEDE1", () => Export(page, true));
			line(page.Space, "문서 정리 · 가져오기 · 내보내기", "\uE8B7", () => shell.Open("manage:" + page.Id));
			rule();
			line(doc && edit, "보관", "\uE7B8", () => Archive(page));
			line(doc && edit, "휴지통으로 이동", "\uE74D", () => ToTrash(page));
			bool owner = page.Space && (Index.Mine == null || page.Id != Index.Mine.Id) && page.Role == Role.MANAGER;
			line(owner, "이름 바꾸기", "\uE70F", () => RenameSpace(page));
			line(owner, "휴지통으로 이동", "\uE74D", () => RemoveSpace(page));
			if (menu.Items[menu.Items.Count - 1] is Separator) menu.Items.RemoveAt(menu.Items.Count - 1);
			return menu;
		}
	}

	/// <summary>왼쪽 패널. 바로 가기, 개인 페이지, 팀스페이스</summary>
	class TreePanel : DockPanel
	{
		/// <summary>화면 이름, 메뉴 이름, 그림</summary>
		public static readonly string[][] Places =
		{
			new[] { "home", "홈", "\uE80F" }, new[] { "recent", "최근", "\uE823" }, new[] { "favorites", "즐겨찾기", "\uE734" },
			new[] { "drafts", "내 초안", "\uE70F" }, new[] { "tasks", "내 작업", "\uE9D5" }, new[] { "blog", "블로그", "\uE8A1" },
			new[] { "people", "사람", "\uE716" }, new[] { "files", "파일", "\uE723" }, new[] { "notifications", "알림", "\uEA8F" }
		};
		public static readonly string[][] Bottom =
		{
			new[] { "archive", "보관함", "\uE7B8" }, new[] { "trash", "휴지통", "\uE74D" }, new[] { "settings", "설정", "\uE713" }, new[] { "admin", "관리", "\uE7EF" }
		};
		const string DragFormat = "DIMDesk.Page";
		// 접힘을 문서 번호로 기억하므로 구역에는 겹치지 않는 번호를 준다
		const long PlacesId = -1, PersonalId = -2, TeamsId = -3;

		readonly Shell shell;
		readonly TreeView tree = new TreeView { BorderThickness = new Thickness(), Background = Brushes.Transparent, Padding = new Thickness(5, 4, 5, 8) };
		readonly Dictionary<string, TreeViewItem> rows = new Dictionary<string, TreeViewItem>();
		string drawn;
		Point pressed;
		TreeViewItem dragging;
		Border marked;

		public TreePanel(Shell shell)
		{
			this.shell = shell;
			var head = new DockPanel { Background = Theme.Header, Height = 40 };
			var close = Theme.IconButton("\uE711", "문서 트리 닫기", () => shell.ShowTree(false), 11);
			close.Margin = new Thickness(0, 0, 6, 0);
			DockPanel.SetDock(close, Dock.Right);
			var title = Theme.Label("문서", 14, true);
			title.Margin = new Thickness(16, 0, 0, 0);
			head.Children.Add(close);
			head.Children.Add(title);

			var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
			var add = Theme.IconButton("\uE710", "콘텐츠 추가", null, 15);
			add.Click += (s, e) => shell.Actions.ChooseKind(add, shell.Place());
			tools.Children.Add(add);
			tools.Children.Add(Theme.IconButton("\uE902", "팀스페이스 추가", () => shell.Actions.NewSpace(), 15));
			tools.Children.Add(new Border { Width = 1, Background = Theme.Line, Margin = new Thickness(5, 5, 5, 5) });
			tools.Children.Add(Theme.IconButton("\uE8DE", "고른 문서 이동", () => WithSelected(p => shell.Actions.Move(p)), 15));
			tools.Children.Add(Theme.IconButton("\uE74D", "고른 문서를 휴지통으로 이동", () => WithSelected(shell.Actions.ToTrash), 15));
			var toolBox = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = tools };

			var bottom = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(6) };
			foreach (var place in Bottom)
			{
				if (place[0] == "admin" && shell.Session.User.Role != AppUser.Admin) continue;
				string key = place[0];
				var row = new StackPanel { Orientation = Orientation.Horizontal };
				var glyph = Theme.Glyph(place[2], 14, Theme.Accent);
				glyph.Margin = new Thickness(0, 0, 8, 0);
				row.Children.Add(glyph);
				row.Children.Add(Theme.Label(place[1]));
				var button = Theme.Flat(place[1], () => shell.Open(key));
				button.Content = row;
				button.HorizontalContentAlignment = HorizontalAlignment.Left;
				bottom.Children.Add(button);
			}
			var bottomBox = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = bottom };

			DockPanel.SetDock(head, Dock.Top);
			DockPanel.SetDock(toolBox, Dock.Top);
			DockPanel.SetDock(bottomBox, Dock.Bottom);
			Children.Add(head);
			Children.Add(toolBox);
			Children.Add(bottomBox);
			Children.Add(tree);

			AutomationProperties.SetName(tree, "문서 트리");
			ScrollViewer.SetHorizontalScrollBarVisibility(tree, ScrollBarVisibility.Disabled);
			tree.AllowDrop = true;
			tree.PreviewMouseLeftButtonDown += Press;
			tree.PreviewMouseMove += Drag;
			tree.MouseLeftButtonUp += Click;
			tree.PreviewKeyDown += Key_;
			tree.DragOver += Over;
			tree.DragLeave += (s, e) => Mark(null, null);
			tree.Drop += Drop_;
			tree.ContextMenuOpening += Context;
		}

		void WithSelected(Action<Page> job)
		{
			var page = Selected;
			if (page != null && !page.Space && PageIndex.Writable(page)) job(page);
			else Dialogs.Message(shell, "고칠 수 있는 문서를 먼저 고르세요.");
		}

		/// <summary>고른 문서나 공간. 없으면 null</summary>
		public Page Selected { get { return PageOf(tree.SelectedItem as TreeViewItem); } }

		static Page PageOf(TreeViewItem row) { return row == null ? null : row.Tag as Page; }

		/// <summary>바뀐 것이 있을 때만 다시 그린다</summary>
		public void Draw()
		{
			var index = shell.Index;
			var text = new StringBuilder();
			text.Append(shell.Unread).Append(string.Join(",", shell.Disabled));
			foreach (var p in index.All) text.Append('\n').Append(p.Id).Append('|').Append(p.ParentId).Append('|').Append(p.Kind).Append('|').Append(p.Frozen).Append(p.Role).Append('|').Append(p.Title);
			if (drawn == text.ToString()) return;
			drawn = text.ToString();
			bool focused = tree.IsKeyboardFocusWithin;
			rows.Clear();
			tree.Items.Clear();
			var places = SectionRow("바로 가기", PlacesId, null, null);
			foreach (var place in Places) places.Items.Add(PlaceRow(place));
			var personal = SectionRow("개인 페이지", PersonalId, "개인 콘텐츠 추가", at => shell.Actions.ChooseKind(at, index.Mine));
			if (index.Mine != null) foreach (var page in index.Children(index.Mine.Id)) personal.Items.Add(PageRow(page, 1));
			var teams = SectionRow("팀스페이스", TeamsId, "팀스페이스 추가", at => shell.Actions.NewSpace());
			foreach (var space in index.Teams) teams.Items.Add(PageRow(space, 1));
			tree.Items.Add(places);
			tree.Items.Add(personal);
			tree.Items.Add(teams);
			Select(shell.CurrentKey);
			if (focused && tree.SelectedItem != null) ((TreeViewItem)tree.SelectedItem).Focus();
		}

		TreeViewItem Row(object tag, string name, long id, int depth, FrameworkElement icon, TextBlock label)
		{
			label.TextTrimming = TextTrimming.CharacterEllipsis;
			label.TextWrapping = TextWrapping.NoWrap;
			label.VerticalAlignment = VerticalAlignment.Center;
			var line = new DockPanel { LastChildFill = true, Background = Brushes.Transparent };
			if (icon != null)
			{
				icon.Margin = new Thickness(0, 0, 8, 0);
				icon.MinWidth = 16;
				line.Children.Add(icon);
			}
			line.Children.Add(label);
			var row = new TreeViewItem
			{
				Style = Theme.Named("Tree"), Tag = tag, Padding = new Thickness(depth * 18, 0, 0, 0), IsExpanded = !shell.Settings.Folded(id),
				// 놓을 자리를 위아래 선으로 보인다
				Header = new Border { BorderThickness = new Thickness(0, 2, 0, 2), BorderBrush = Brushes.Transparent, Child = line }
			};
			AutomationProperties.SetName(row, name);
			row.Expanded += (s, e) => { if (e.OriginalSource == row) shell.Settings.Fold(id, false); };
			row.Collapsed += (s, e) => { if (e.OriginalSource == row) shell.Settings.Fold(id, true); };
			return row;
		}

		static DockPanel LineOf(TreeViewItem row) { return (DockPanel)((Border)row.Header).Child; }

		static void AddButton(TreeViewItem row, string glyph, string name, Action<UIElement> click)
		{
			Button button = null;
			button = Theme.IconButton(glyph, name, () => click(button), 12);
			button.Width = button.Height = 24;
			button.Focusable = false;
			DockPanel.SetDock(button, Dock.Right);
			LineOf(row).Children.Insert(0, button);
		}

		TreeViewItem SectionRow(string name, long id, string addName, Action<UIElement> add)
		{
			var row = Row(id, name, id, 0, null, Theme.Label(name, 12, true, Theme.Muted));
			if (add != null) AddButton(row, "\uE710", addName, add);
			return row;
		}

		TreeViewItem PlaceRow(string[] place)
		{
			string name = place[1];
			var row = Row(place[0], name, 0, 1, Theme.Glyph(place[2], 14, Theme.Accent), Theme.Label(name));
			if (place[0] == "notifications" && shell.Unread > 0)
			{
				var count = new Border { Background = Theme.Accent, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Child = Theme.Label(shell.Unread.ToString(), 11, true, Brushes.White) };
				DockPanel.SetDock(count, Dock.Right);
				LineOf(row).Children.Insert(0, count);
				AutomationProperties.SetName(row, name + " " + shell.Unread);
			}
			rows[place[0]] = row;
			return row;
		}

		TreeViewItem PageRow(Page page, int depth)
		{
			string name = PageIndex.Name(page);
			var row = Row(page, name, page.Id, depth, page.Space ? Theme.Initial(name, 19) : Theme.KindIcon(page.Kind), Theme.Label(name, 13, page.Space));
			// 문서가 많아도 가볍게 그리려고 단추는 가리킬 때 만든다
			bool made = false;
			var line = LineOf(row);
			line.MouseEnter += (s, e) =>
			{
				if (!made)
				{
					AddButton(row, "\uE712", "더보기", at => Dialogs.Popup(shell.Actions.Menu(page), at));
					if (PageIndex.Writable(page)) AddButton(row, "\uE710", name + " 아래 콘텐츠 추가", at => shell.Actions.ChooseKind(at, page));
					made = true;
				}
				foreach (var button in line.Children.OfType<Button>()) button.Visibility = Visibility.Visible;
			};
			line.MouseLeave += (s, e) => { foreach (var button in line.Children.OfType<Button>()) button.Visibility = Visibility.Collapsed; };
			foreach (var child in shell.Index.Children(page.Id)) row.Items.Add(PageRow(child, depth + 1));
			rows[(page.Space ? "space:" : "page:") + page.Id] = row;
			return row;
		}

		/// <summary>열린 탭의 줄을 고르고 상위를 펼친다</summary>
		public void Select(string key)
		{
			TreeViewItem row;
			if (key == null || !rows.TryGetValue(key, out row))
			{
				var old = tree.SelectedItem as TreeViewItem;
				if (old != null) old.IsSelected = false;
				return;
			}
			for (var up = row.Parent as TreeViewItem; up != null; up = up.Parent as TreeViewItem) up.IsExpanded = true;
			if (row.IsSelected) return;
			row.IsSelected = true;
			row.BringIntoView();
		}

		// ---- 마우스와 키보드 ----

		static T Up<T>(object from, Func<T, bool> stop) where T : DependencyObject
		{
			for (var at = from as DependencyObject; at != null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
			{
				if (at is T) return (T)at;
				if (at is TreeView) return null;
			}
			return null;
		}

		static TreeViewItem RowAt(RoutedEventArgs e)
		{
			// 펼침 단추와 줄 안의 단추는 줄을 누른 것이 아니다
			return Up<System.Windows.Controls.Primitives.ButtonBase>(e.OriginalSource, null) != null ? null : Up<TreeViewItem>(e.OriginalSource, null);
		}

		void Press(object sender, MouseButtonEventArgs e)
		{
			pressed = e.GetPosition(tree);
			dragging = RowAt(e);
		}

		void Click(object sender, MouseButtonEventArgs e)
		{
			var row = RowAt(e);
			if (row != null && row == dragging) Open(row);
			dragging = null;
		}

		void Open(TreeViewItem row)
		{
			if (row.Tag is long) row.IsExpanded = !row.IsExpanded;
			else if (row.Tag is string) shell.Open((string)row.Tag);
			else shell.Actions.Open((Page)row.Tag);
		}

		void Key_(object sender, KeyEventArgs e)
		{
			var row = tree.SelectedItem as TreeViewItem;
			if (row == null || e.Key != Key.Enter) return;
			Open(row);
			e.Handled = true;
		}

		void Context(object sender, ContextMenuEventArgs e)
		{
			e.Handled = true;
			var row = e.CursorLeft < 0 ? tree.SelectedItem as TreeViewItem : Up<TreeViewItem>(e.OriginalSource, null);
			var page = PageOf(row);
			if (page == null) return;
			Dialogs.Popup(shell.Actions.Menu(page), e.CursorLeft < 0 ? (UIElement)row.Header : null);
		}

		void Drag(object sender, MouseEventArgs e)
		{
			var page = PageOf(dragging);
			if (e.LeftButton != MouseButtonState.Pressed || page == null || page.Space || !PageIndex.Writable(page)) return;
			var moved = e.GetPosition(tree) - pressed;
			if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
			dragging = null;
			DragDrop.DoDragDrop(tree, new DataObject(DragFormat, page), DragDropEffects.Move);
			Mark(null, null);
		}

		/// <summary>줄의 위아래 가장자리에 놓으면 순서를 바꾸고, 가운데에 놓으면 하위로 넣는다</summary>
		static string Zone(TreeViewItem row, DragEventArgs e)
		{
			var header = (Border)row.Header;
			double y = e.GetPosition(header).Y / header.ActualHeight;
			var page = row.Tag as Page;
			return page == null || page.Space ? "into" : y < .28 ? "before" : y > .72 ? "after" : "into";
		}

		static bool Accepts(TreeViewItem row) { return row != null && (row.Tag is Page || row.Tag is long && (long)row.Tag == PersonalId); }

		void Over(object sender, DragEventArgs e)
		{
			e.Handled = true;
			var row = Up<TreeViewItem>(e.OriginalSource, null);
			bool ok = e.Data.GetDataPresent(DragFormat) && Accepts(row);
			e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
			Mark(ok ? (Border)row.Header : null, ok ? Zone(row, e) : null);
			// 끌고 있을 때 가장자리에 가면 목록을 굴린다
			var scroll = (ScrollViewer)tree.Template.FindName("_tv_scrollviewer_", tree);
			double y = e.GetPosition(tree).Y;
			if (scroll != null && y < 24) scroll.LineUp();
			else if (scroll != null && y > tree.ActualHeight - 24) scroll.LineDown();
		}

		void Drop_(object sender, DragEventArgs e)
		{
			e.Handled = true;
			Mark(null, null);
			var row = Up<TreeViewItem>(e.OriginalSource, null);
			if (!e.Data.GetDataPresent(DragFormat) || !Accepts(row)) return;
			// 끄는 사이에 트리가 다시 그려졌을 수 있어 번호로 찾는다
			var page = shell.Index.Find(((Page)e.Data.GetData(DragFormat)).Id);
			var target = row.Tag as Page ?? shell.Index.Mine;
			string zone = Zone(row, e);
			// 끌어 놓기가 끝난 뒤에 창을 띄운다
			if (page != null && target != null) Dispatcher.BeginInvoke(new Action(() => shell.Actions.Drop(page, target, zone)));
		}

		internal void Mark(Border header, string zone)
		{
			if (marked != null)
			{
				marked.BorderBrush = marked.Background = Brushes.Transparent;
				marked.BorderThickness = new Thickness(0, 2, 0, 2);
				marked.Padding = new Thickness();
			}
			marked = header;
			if (header == null) return;
			if (zone == "into")
			{
				header.Background = Theme.Soft;
				return;
			}
			header.BorderBrush = Theme.Accent;
			// 줄 높이가 바뀌지 않게 없앤 쪽을 여백으로 채운다
			header.BorderThickness = zone == "before" ? new Thickness(0, 2, 0, 0) : new Thickness(0, 0, 0, 2);
			header.Padding = zone == "before" ? new Thickness(0, 0, 0, 2) : new Thickness(0, 2, 0, 0);
		}
	}
}
