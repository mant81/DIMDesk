using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DIMDesk
{
	/// <summary>이 PC 에서만 쓰는 사용자별 화면 설정. 데이터 폴더의 json 파일 하나다. 같은 사용자의 창은 함께 쓴다</summary>
	class Settings
	{
		static readonly Dictionary<string, Settings> Known = new Dictionary<string, Settings>();
		readonly string file;
		readonly Dictionary<string, object> values;
		readonly HashSet<long> folds;
		bool dirty;

		public static Settings Of(long userId)
		{
			string file = System.IO.Path.Combine(Paths.Data, "view-" + userId + ".json");
			Settings settings;
			if (!Known.TryGetValue(file, out settings)) Known[file] = settings = new Settings(file);
			return settings;
		}

		Settings(string file)
		{
			this.file = file;
			try { values = Json.Parse(File.ReadAllText(file)) as Dictionary<string, object>; }
			// 없거나 깨졌으면 기본 모양으로 시작한다
			catch (IOException) { }
			catch (FormatException) { }
			catch (UnauthorizedAccessException) { }
			values = values ?? new Dictionary<string, object>();
			folds = new HashSet<long>(Json.Items(Get("folds")).OfType<long>());
		}

		/// <summary>string, long, double, bool, List, Dictionary. 없으면 null</summary>
		public object Get(string name) { return Json.Get(values, name); }

		public void Set(string name, object value)
		{
			values[name] = value;
			dirty = true;
		}

		public bool Folded(long id) { return folds.Contains(id); }

		public void Fold(long id, bool folded)
		{
			if (folded ? folds.Add(id) : folds.Remove(id)) Set("folds", folds.ToList());
		}

		public void Save()
		{
			if (!dirty) return;
			dirty = false;
			// 다음에 바뀔 때 다시 쓰므로 실패해도 화면을 막지 않는다
			try { File.WriteAllText(file, Json.Write(values), new UTF8Encoding(false)); }
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
		}
	}

	/// <summary>주 창</summary>
	class Shell : Window
	{
		class Tab
		{
			public string Key, Title, PanelTitle;
			public View View;
			public TabItem Item;
			public TextBlock Label;
			public UIElement Panel;
			/// <summary>마지막으로 읽었을 때의 변경 번호</summary>
			public int Seen;
		}

		class Tool
		{
			public string Command;
			public ToggleButton Button;
			public TextBlock Text;
		}

		public static readonly List<Shell> All = new List<Shell>();
		/// <summary>다른 탭에서 바꾼 뒤 돌아오면 다시 읽는 목록 화면</summary>
		static readonly HashSet<string> Lists = new HashSet<string> { "home", "recent", "favorites", "drafts", "tasks", "blog", "people", "person", "files", "notifications", "search", "archive", "trash", "space", "history" };
		const int RecentLimit = 50;
		static int changes;

		public readonly Session Session;
		public readonly Settings Settings;
		public readonly PageActions Actions;
		/// <summary>문서 트리의 자료. RefreshTree 를 부를 때마다 새로 만든다</summary>
		public PageIndex Index { get; private set; }
		/// <summary>관리자가 끈 기능의 이름</summary>
		public List<string> Disabled { get; private set; }
		public long Unread { get; private set; }

		Menu mainMenu;
		/// <summary>주 메뉴의 항목</summary>
		internal IEnumerable<MenuItem> Menus { get { return mainMenu.Items.OfType<MenuItem>(); } }

		readonly List<Tab> tabs = new List<Tab>();
		readonly List<Tool> tools = new List<Tool>();
		readonly List<MenuItem> commandItems = new List<MenuItem>();
		readonly TabControl strip = new TabControl { Style = Theme.Named("Tabs"), Background = Brushes.Transparent, BorderThickness = new Thickness() };
		readonly ContentControl host = new ContentControl { Focusable = false };
		readonly ContentControl panelHost = new ContentControl { Focusable = false };
		readonly TextBlock panelTitle = Theme.Label("", 14, true);
		readonly TextBlock status = Theme.Label(""), place = Theme.Label("", 13, false, Theme.Muted), unread = Theme.Label("");
		readonly ProgressBar meter = new ProgressBar { Width = 160, Height = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
		readonly Ellipse light = new Ellipse { Width = 10, Height = 10, Margin = new Thickness(14, 0, 8, 0), Fill = Theme.Success };
		readonly StackPanel toasts = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) };
		readonly ColumnDefinition left = new ColumnDefinition(), right = new ColumnDefinition();
		readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }, unreadTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
		TreePanel tree;
		Border treeBox, panelBox, toolbar;
		GridSplitter leftSplit, rightSplit;
		TextBox search;
		MenuItem windowMenu;
		Tab current;
		const double LeastLeft = 220, LeastCenter = 320, LeastRight = 260;
		double inner;
		bool arranging, panelHidden, treeStale, closing;

		public Shell(Session session, bool restore)
		{
			Session = session;
			Settings = Settings.Of(session.User.Id);
			Actions = new PageActions(this);
			Theme.Prepare(this);
			Title = "DIMDesk";
			MinWidth = 860;
			MinHeight = 480;
			using (var icon = Assets.Open("dimdesk.ico")) Icon = BitmapFrame.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
			Load();
			Content = Layout();
			Position(restore);
			tree.Draw();

			strip.SelectionChanged += Picked;
			PreviewKeyDown += Keys;
			// 화면이 쓰지 않은 Esc 만 오른쪽 패널을 닫는다
			KeyDown += (s, e) =>
			{
				if (e.Key != Key.Escape || current == null || current.Panel == null) return;
				ClosePanel();
				e.Handled = true;
			};
			tick.Tick += (s, e) => { using (Logs.Mute()) Tick(); };
			unreadTick.Tick += (s, e) => { if (!treeStale) using (Logs.Mute()) RefreshTree(); };
			Activated += (s, e) => treeStale = true;
			Session.Written += Changed;
			Session.Working += Work_;
			Closing += Leaving;
			Closed += Gone;
			All.Add(this);
			tick.Start();
			unreadTick.Start();
			try
			{
				if (restore) Reopen();
				if (tabs.Count == 0) Open("home");
			}
			catch
			{
				// 띄우지 못한 창이 목록에 남으면 프로그램이 창 없이 켜져 있게 된다
				tick.Stop();
				unreadTick.Stop();
				Session.Written -= Changed;
				Session.Working -= Work_;
				All.Remove(this);
				throw;
			}
			Status("준비됨");
		}

		// ---- 화면 배치 ----

		UIElement Layout()
		{
			var grid = new Grid();
			foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), new GridLength(30) }) grid.RowDefinitions.Add(new RowDefinition { Height = height });
			var menu = new Border { Background = Theme.Band, Padding = new Thickness(8, 2, 8, 5), Child = MakeMenu() };
			toolbar = new Border { Background = Theme.Band, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 1), Padding = new Thickness(10, 5, 10, 5), Child = MakeToolbar() };
			toolbar.Visibility = Equals(Settings.Get("toolbar"), false) ? Visibility.Collapsed : Visibility.Visible;
			var body = MakeBody();
			var bar = MakeStatus();
			Grid.SetRow(toolbar, 1);
			Grid.SetRow(body, 2);
			Grid.SetRow(bar, 3);
			grid.Children.Add(menu);
			grid.Children.Add(toolbar);
			grid.Children.Add(body);
			grid.Children.Add(bar);
			grid.SizeChanged += (s, e) => { inner = e.NewSize.Width; Fit(); };
			return grid;
		}

		static Border Box(UIElement child)
		{
			var box = new Border { Background = Theme.Panel, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Child = child };
			// 안의 내용이 둥근 모서리를 덮지 않게 자른다
			((FrameworkElement)child).SizeChanged += (s, e) => child.Clip = new RectangleGeometry(new Rect(e.NewSize), 6, 6);
			return box;
		}

		GridSplitter Splitter(int column, string name)
		{
			var split = new GridSplitter { Width = 7, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext, FocusVisualStyle = Theme.Named("Focus") };
			AutomationProperties.SetName(split, name);
			split.DragCompleted += (s, e) =>
			{
				KeepWidths();
				Fit();
			};
			Grid.SetColumn(split, column);
			return split;
		}

		UIElement MakeBody()
		{
			var grid = new Grid { Background = Theme.Window };
			var center = new ColumnDefinition { MinWidth = LeastCenter };
			foreach (var column in new[] { left, new ColumnDefinition { Width = GridLength.Auto }, center, new ColumnDefinition { Width = GridLength.Auto }, right }) grid.ColumnDefinitions.Add(column);
			grid.Margin = new Thickness(8, 8, 8, 6);

			tree = new TreePanel(this);
			treeBox = Box(tree);
			leftSplit = Splitter(1, "문서 트리 폭");
			rightSplit = Splitter(3, "오른쪽 패널 폭");

			var plus = Theme.IconButton("\uE710", "새 콘텐츠", null, 12);
			plus.Click += (s, e) => Actions.ChooseKind(plus, Place());
			plus.Margin = new Thickness(1, 1, 0, 1);
			AutomationProperties.SetName(strip, "열린 탭");
			strip.PreviewMouseWheel += (s, e) =>
			{
				var scroll = Theme.Inside<ScrollViewer>(strip);
				if (scroll != null) scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta);
			};
			var top = new DockPanel { LastChildFill = false, Height = 30 };
			// 탭이 많으면 ＋ 단추 자리를 남기고 탭 줄이 굴러간다
			top.SizeChanged += (s, e) => strip.MaxWidth = Math.Max(0, e.NewSize.Width - 36);
			top.Children.Add(strip);
			top.Children.Add(plus);
			var stage = new Grid();
			stage.Children.Add(host);
			stage.Children.Add(toasts);
			var page = Box(stage);
			page.CornerRadius = new CornerRadius(0, 7, 7, 7);
			var middle = new DockPanel();
			DockPanel.SetDock(top, Dock.Top);
			middle.Children.Add(top);
			middle.Children.Add(page);
			Grid.SetColumn(middle, 2);

			var close = Theme.IconButton("\uE711", "패널 닫기", ClosePanel, 11);
			close.Margin = new Thickness(0, 0, 6, 0);
			DockPanel.SetDock(close, Dock.Right);
			panelTitle.Margin = new Thickness(16, 0, 0, 0);
			var head = new DockPanel { Background = Theme.Header, Height = 40, Children = { close, panelTitle } };
			DockPanel.SetDock(head, Dock.Top);
			panelBox = Box(new DockPanel { Children = { head, panelHost } });
			Grid.SetColumn(panelBox, 4);

			grid.Children.Add(treeBox);
			grid.Children.Add(leftSplit);
			grid.Children.Add(middle);
			grid.Children.Add(rightSplit);
			grid.Children.Add(panelBox);
			ShowTree(!Equals(Settings.Get("tree"), false));
			DrawPanel();
			return grid;
		}

		UIElement MakeStatus()
		{
			Func<Border> rule = () => new Border { Width = 1, Background = Theme.Line, Margin = new Thickness(14, 7, 14, 7) };
			var user = Theme.Label(Session.User.Name + " (" + Session.LoginId + ")");
			var bell = Theme.Flat("알림", () => Open("notifications"));
			bell.Padding = new Thickness(8, 1, 8, 1);
			bell.MinHeight = 0;
			bell.Margin = new Thickness(0, 0, 8, 0);
			var glyph = Theme.Glyph("\uEA8F", 14, Theme.Accent);
			glyph.Margin = new Thickness(0, 0, 6, 0);
			bell.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { glyph, unread } };
			AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
			place.TextTrimming = TextTrimming.CharacterEllipsis;
			place.TextWrapping = TextWrapping.NoWrap;
			DockPanel.SetDock(bell, Dock.Right);
			return new Border
			{
				Background = Theme.Band, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0),
				Child = new DockPanel { Children = { bell, light, status, meter, rule(), user, rule(), place } }
			};
		}

		UIElement MakeToolbar()
		{
			var row = new StackPanel { Orientation = Orientation.Horizontal };
			Action rule = () => row.Children.Add(new Border { Width = 1, Background = Theme.Line, Margin = new Thickness(6, 5, 6, 5) });
			var create = AddTool(row, null, "새 문서", "\uE710", null);
			create.Button.Click += (s, e) =>
			{
				create.Button.IsChecked = false;
				Actions.ChooseKind(create.Button, Place());
			};
			AddTool(row, "save", "저장", "\uE74E", null);
			rule();
			AddTool(row, "history", "이력", "\uE81C", null);
			AddTool(row, "comments", "댓글", "\uE90A", null);
			AddTool(row, "attach", "첨부", "\uE723", null);
			AddTool(row, "table", "표", "\uE80A", null);
			AddTool(row, "template", "템플릿", "\uE8A5", null);
			AddTool(row, "share", "공유", "\uE72D", null);
			AddTool(row, "favorite", "즐겨찾기", "\uE734", null);
			AddTool(row, "print", "인쇄", "\uE749", null);
			rule();
			AddTool(row, "*tree", "문서 트리", "\uE8B7", () => ShowTree(treeBox.Visibility != Visibility.Visible));

			search = Theme.Input("검색", "문서 검색 (Ctrl+K)");
			search.Padding = new Thickness(30, 5, 7, 5);
			search.KeyDown += (s, e) =>
			{
				if (e.Key != Key.Enter) return;
				e.Handled = true;
				string word = search.Text.Trim();
				// 복사한 문서 링크를 넣으면 그 문서를 연다
				if (Regex.IsMatch(word, @"^/(pages|spaces)/\d+\z")) OpenLink(word);
				else Open("search?q=" + Uri.EscapeDataString(word));
			};
			var glass = Theme.Glyph("\uE721", 14, Theme.Muted);
			glass.HorizontalAlignment = HorizontalAlignment.Left;
			glass.Margin = new Thickness(10, 0, 0, 0);
			glass.IsHitTestVisible = false;
			var box = new Grid { Children = { search, glass } };
			var bar = new Grid();
			bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			bar.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 8 });
			bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400, GridUnitType.Star), MinWidth = 170, MaxWidth = 400 });
			Grid.SetColumn(box, 2);
			bar.Children.Add(row);
			bar.Children.Add(box);
			return bar;
		}

		Tool AddTool(Panel row, string command, string name, string glyph, Action click)
		{
			var text = Theme.Label(name);
			text.TextWrapping = TextWrapping.NoWrap;
			text.Margin = new Thickness(7, 0, 0, 0);
			var button = new ToggleButton { Style = Theme.Named("Tool"), ToolTip = name, Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { Theme.Glyph(glyph, 16, Theme.Accent), text } } };
			AutomationProperties.SetName(button, name);
			var tool = new Tool { Command = command, Button = button, Text = text };
			if (command != null) button.Click += (s, e) =>
			{
				if (click != null) click();
				else Run(command);
				ShowState();
			};
			row.Children.Add(button);
			tools.Add(tool);
			return tool;
		}

		/// <summary>창이 좁으면 도구 모음의 글자를 숨기고, 가운데가 LeastCenter 보다 좁아지지 않게 양쪽 패널을 줄인다</summary>
		void Fit()
		{
			if (inner == 0) return;
			double room = inner - 16 - 14 - LeastCenter;
			left.MaxWidth = Math.Max(LeastLeft, room - (panelBox.Visibility == Visibility.Visible ? LeastRight : 0));
			right.MaxWidth = Math.Max(LeastRight, room - Math.Min(left.Width.Value, left.MaxWidth));
			foreach (var tool in tools) tool.Text.Visibility = inner < 1180 ? Visibility.Collapsed : Visibility.Visible;
		}

		// ---- 메뉴 ----

		MenuItem Command(string text, string command, string gesture = null, string glyph = null)
		{
			var item = Theme.Item(text, () => Run(command), gesture, glyph);
			item.Tag = command;
			commandItems.Add(item);
			return item;
		}

		MenuItem Go(string[] place, string gesture = null) { return Theme.Item(place[1], () => Open(place[0]), gesture, place[2]); }

		static MenuItem Edit(string text, RoutedUICommand command, string gesture)
		{
			return new MenuItem { Header = text, Command = command, InputGestureText = gesture };
		}

		MenuItem Group(string text, params object[] items)
		{
			var top = Theme.Item(text, null);
			foreach (object item in items) top.Items.Add(item ?? new Separator());
			top.SubmenuOpened += (s, e) => { if (e.OriginalSource == top) ShowState(); };
			return top;
		}

		MenuItem Kinds(string text)
		{
			var item = Theme.Item(text, null, null, "\uE710");
			item.Items.Add(new MenuItem());
			item.SubmenuOpened += (s, e) =>
			{
				item.Items.Clear();
				foreach (var kind in Actions.KindItems(Place)) item.Items.Add(kind);
				if (Disabled.Contains(PageIndex.Blog)) return;
				var blog = Theme.Item("블로그 글", () => Actions.Add(Index.Root(Place().Id), PageIndex.Blog));
				blog.Icon = Theme.KindIcon(PageIndex.Blog);
				item.Items.Add(blog);
			};
			return item;
		}

		UIElement MakeMenu()
		{
			var menu = mainMenu = new Menu();
			AutomationProperties.SetName(menu, "주 메뉴");
			menu.Items.Add(Group("파일(_F)",
				Kinds("새 콘텐츠"), Theme.Item("새 팀스페이스...", Actions.NewSpace), null,
				Command("저장", "save", "Ctrl+S", "\uE74E"), null,
				Theme.Item("가져오기 · 문서 정리...", () => Open("manage:" + Index.Root(Place().Id).Id), null, "\uE8B5"),
				Command("HTML로 내보내기...", "export", null, "\uEDE1"), Command("하위 문서까지 내보내기...", "exportAll", null, "\uEDE1"),
				Theme.Item("공간 전체 내보내기...", () => Actions.Export(Index.Root(Place().Id), true)), null,
				Command("인쇄 · PDF 저장...", "print", "Ctrl+P", "\uE749"), null,
				Theme.Item("탭 닫기", () => { if (current != null) CloseTab(current.Key); }, "Ctrl+W"),
				Theme.Item("로그아웃", () => Program.Logout(this)), Theme.Item("끝내기", Program.Quit)));
			menu.Items.Add(Group("편집(_E)",
				Command("실행 취소", "undo", "Ctrl+Z", "\uE7A7"), Command("다시 실행", "redo", "Ctrl+Y", "\uE7A6"), null,
				Edit("잘라내기", ApplicationCommands.Cut, "Ctrl+X"), Edit("복사", ApplicationCommands.Copy, "Ctrl+C"), Edit("붙여넣기", ApplicationCommands.Paste, "Ctrl+V"), Edit("모두 선택", ApplicationCommands.SelectAll, "Ctrl+A"), null,
				Command("굵게", "bold", "Ctrl+B", "\uE8DD"), Command("기울임", "italic", "Ctrl+I", "\uE8DB"), Command("밑줄", "underline", "Ctrl+U", "\uE8DC"), null,
				Command("본문에서 찾기", "find", "Ctrl+F", "\uE721"), Theme.Item("문서 검색", FocusSearch, "Ctrl+K", "\uE721")));

			var showTree = Theme.Item("문서 트리", () => ShowTree(treeBox.Visibility != Visibility.Visible));
			var showPanel = Theme.Item("오른쪽 패널", () => { panelHidden = !panelHidden; DrawPanel(); });
			var showTools = Theme.Item("도구 모음", () =>
			{
				toolbar.Visibility = toolbar.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
				Settings.Set("toolbar", toolbar.Visibility == Visibility.Visible);
			});
			var view = Group("보기(_V)", TreePanel.Places.Select(p => (object)Go(p)).Concat(new object[]
			{
				Theme.Item("검색", () => Open("search"), null, "\uE721"), Go(TreePanel.Bottom[0]), Go(TreePanel.Bottom[1]), null,
				showTree, showPanel, showTools, Command("전체 너비", "width"), null, Theme.Item("새로고침", RefreshAll, "F5", "\uE72C")
			}).ToArray());
			view.SubmenuOpened += (s, e) =>
			{
				showTree.IsChecked = treeBox.Visibility == Visibility.Visible;
				showPanel.IsChecked = panelBox.Visibility == Visibility.Visible;
				showPanel.IsEnabled = current != null && current.Panel != null;
				showTools.IsChecked = toolbar.Visibility == Visibility.Visible;
			};
			menu.Items.Add(view);

			menu.Items.Add(Group("문서(_D)",
				Command("이력", "history", null, "\uE81C"), Command("댓글", "comments", null, "\uE90A"), Command("파일 첨부...", "attach", null, "\uE723"),
				Command("표 삽입...", "table", null, "\uE80A"), Command("템플릿 추가...", "template", null, "\uE8A5"), null,
				Command("공유 및 권한", "share", null, "\uE72D"), Command("즐겨찾기", "favorite", null, "\uE734"), Command("링크 복사", "link", null, "\uE71B"), null,
				Command("복사본 만들기", "copy", null, "\uE8C8"), Command("이동...", "move", null, "\uE8DE"), Command("위로 옮기기", "up", null, "\uE70E"), Command("아래로 옮기기", "down", null, "\uE70D"), null,
				Command("보관", "archive", null, "\uE7B8"), Command("휴지통으로 이동", "trash", null, "\uE74D")));

			var toolMenu = new List<object> { Go(TreePanel.Bottom[2]) };
			if (Session.User.Role == AppUser.Admin) toolMenu.Add(Go(TreePanel.Bottom[3]));
			toolMenu.Add(null);
			toolMenu.Add(Theme.Item("데이터 폴더 열기", () => Dialogs.Start("explorer.exe", "\"" + Paths.Data + "\""), null, "\uE8B7"));
			toolMenu.Add(Theme.Item("백업에서 복구...", () => Dialogs.Message(this,
				"복구는 한 번도 로그인하지 않은 빈 데이터 폴더에서만 할 수 있습니다. 쓰던 자료를 덮어쓰지 않습니다.\n\n새 PC에서는 로그인 창의 \"백업에서 복구\"를 누르거나 다음처럼 실행하세요.\nDIMDesk.exe --restore 백업.zip")));
			menu.Items.Add(Group("도구(_T)", toolMenu.ToArray()));

			windowMenu = Group("창(_W)", new object[] { null });
			windowMenu.SubmenuOpened += (s, e) => { if (e.OriginalSource == windowMenu) FillWindowMenu(); };
			menu.Items.Add(windowMenu);
			menu.Items.Add(Group("도움말(_H)", Theme.Item("단축키", ShowKeys, null, "\uE765"), Theme.Item("DIMDesk 정보", () => Dialogs.Message(this,
				"DIMDesk\n팀 문서를 페이지 트리로 관리합니다.\n\n데이터 폴더: " + Paths.Data), null, "\uE946")));
			return menu;
		}

		void ShowKeys()
		{
			Dialogs.Message(this, "Ctrl+N  새 페이지\nCtrl+S  저장\nCtrl+P  인쇄\nCtrl+K  문서 검색\nCtrl+F  본문에서 찾기\nCtrl+B, I, U  굵게, 기울임, 밑줄\nCtrl+Z, Y  실행 취소, 다시 실행\n"
				+ "Ctrl+Tab, Ctrl+Shift+Tab  다음 탭, 이전 탭\nCtrl+W  탭 닫기\nF5  새로고침\nEsc  오른쪽 패널 닫기");
		}

		void FillWindowMenu()
		{
			windowMenu.Items.Clear();
			windowMenu.Items.Add(Theme.Item("새 창", () => Program.Show(Session, false), null, "\uE78B"));
			windowMenu.Items.Add(Theme.Item("다른 계정으로 새 창...", () => Program.SignIn(false)));
			windowMenu.Items.Add(new Separator());
			windowMenu.Items.Add(Theme.Item("다음 탭", () => Step(1), "Ctrl+Tab"));
			windowMenu.Items.Add(Theme.Item("이전 탭", () => Step(-1), "Ctrl+Shift+Tab"));
			var others = Theme.Item("다른 탭 모두 닫기", () => { foreach (var tab in tabs.Where(t => t != current).ToList()) CloseTab(tab.Key); });
			others.IsEnabled = tabs.Count > 1;
			windowMenu.Items.Add(others);
			windowMenu.Items.Add(new Separator());
			foreach (var tab in tabs)
			{
				string key = tab.Key;
				var item = Theme.Item(tab.Title.Replace("_", "__"), () => Open(key));
				item.IsChecked = tab == current;
				windowMenu.Items.Add(item);
			}
		}

		// ---- 명령 ----

		/// <summary>지금 화면이 넣은 명령. 문서에 하는 공통 일은 화면이 넣지 않아도 된다</summary>
		Action Find(string command)
		{
			if (current == null || current.View == null) return null;
			Action action;
			if (current.View.Commands.TryGetValue(command, out action)) return action;
			var page = CurrentPage;
			if (page == null) return null;
			if (command == "exportAll") return () => Actions.Export(page, true);
			if (page.Space) return null;
			if (command == "export") return () => Actions.Export(page, false);
			if (command == "link") return () => Actions.CopyLink(page);
			if (!PageIndex.Writable(page)) return null;
			switch (command)
			{
				case "copy": return () => Actions.Copy(page);
				case "move": return () => Actions.Move(page);
				case "archive": return () => Actions.Archive(page);
				case "trash": return () => Actions.ToTrash(page);
				case "up": return page.Kind == PageIndex.Blog ? (Action)null : () => Actions.Reorder(page, -1);
				case "down": return page.Kind == PageIndex.Blog ? (Action)null : () => Actions.Reorder(page, 1);
			}
			return null;
		}

		/// <summary>지금 탭의 명령을 실행한다. 없으면 아무 일도 하지 않는다</summary>
		public void Run(string command)
		{
			Logs.Debug("Shell", "명령 " + command + " (" + (CurrentKey ?? "") + ")");
			var action = Find(command);
			if (action != null) Try(action);
			ShowState();
		}

		/// <summary>도구 모음과 메뉴를 지금 화면에 맞춘다</summary>
		void ShowState()
		{
			foreach (var tool in tools)
			{
				if (tool.Command == null) continue;
				bool tree_ = tool.Command == "*tree";
				tool.Button.IsEnabled = tree_ || Find(tool.Command) != null;
				tool.Button.IsChecked = tree_ ? treeBox.Visibility == Visibility.Visible : current != null && current.View != null && current.View.IsOn(tool.Command);
			}
			foreach (var item in commandItems)
			{
				item.IsEnabled = Find((string)item.Tag) != null;
				item.IsChecked = current != null && current.View != null && current.View.IsOn((string)item.Tag);
			}
		}

		void Keys(object sender, KeyEventArgs e)
		{
			// 한글 입력 중에는 원래 키가 따로 온다
			var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key == Key.System ? e.SystemKey : e.Key;
			var with = Keyboard.Modifiers;
			Action job = null;
			if (with == ModifierKeys.Control)
			{
				if (key == Key.S) job = () => Run("save");
				else if (key == Key.K) job = FocusSearch;
				else if (key == Key.W) job = () => { if (current != null) CloseTab(current.Key); };
				else if (key == Key.N) job = () => Actions.Add(Place(), "페이지");
				else if (key == Key.P) job = () => Run("print");
				else if (key == Key.F && Find("find") != null) job = () => Run("find");
				else if (key == Key.Tab) job = () => Step(1);
			}
			else if (with == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Tab) job = () => Step(-1);
			else if (with == ModifierKeys.None && key == Key.F5) job = RefreshAll;
			if (job == null) return;
			e.Handled = true;
			job();
		}

		void FocusSearch()
		{
			if (toolbar.Visibility != Visibility.Visible)
			{
				toolbar.Visibility = Visibility.Visible;
				Settings.Set("toolbar", true);
			}
			search.Focus();
			search.SelectAll();
		}

		// ---- 탭 ----

		/// <summary>지금 탭의 이름. 탭이 없으면 null</summary>
		public string CurrentKey { get { return current == null ? null : current.Key; } }

		/// <summary>지금 탭이 가리키는 문서나 공간. 없으면 null</summary>
		public Page CurrentPage
		{
			get
			{
				var m = Regex.Match(CurrentKey ?? "", @"^(page|space|history|manage):(\d+)\z");
				return m.Success ? Index.Find(long.Parse(m.Groups[2].Value)) : null;
			}
		}

		/// <summary>새 콘텐츠를 넣을 곳. 지금 문서, 트리에서 고른 곳, 개인 공간의 순서다</summary>
		public Page Place()
		{
			var page = CurrentPage ?? tree.Selected;
			while (page != null && (!PageIndex.Writable(page) || page.Kind == PageIndex.Blog)) page = page.ParentId == null ? null : Index.Find(page.ParentId.Value);
			return page ?? Index.Mine;
		}

		/// <summary>탭으로 연다. 이미 열려 있으면 그 탭으로 간다. "page:5?comment=12" 처럼 ? 뒤에 적은 값은 View.Arrive 로 넘긴다</summary>
		public void Open(string key)
		{
			Logs.Debug("Shell", "열기 " + key);
			int mark = key.IndexOf('?');
			string query = mark < 0 ? null : key.Substring(mark + 1);
			if (mark >= 0) key = key.Substring(0, mark);
			long id;
			var m = Regex.Match(key, @"^(page|space):(\d+)\z");
			if (m.Success && long.TryParse(m.Groups[2].Value, out id))
			{
				// 방금 만든 문서는 아직 트리에 없을 수 있다
				if (Index.Find(id) == null) RefreshTree();
				var page = Index.Find(id);
				if (page != null && page.Space) key = page == Index.Mine ? "home" : "space:" + id;
			}
			var tab = tabs.FirstOrDefault(t => t.Key == key);
			bool added = tab == null;
			if (added) tab = AddTab(key, "");
			if (!Enter(tab))
			{
				if (added) Remove(tab);
				return;
			}
			if (query != null) Try(() => tab.View.Arrive(query));
			ShowState();
		}

		/// <summary>본문의 링크를 연다. /pages/5 와 /spaces/3 은 탭으로, http 와 https 는 Windows 기본 프로그램으로 연다</summary>
		public void OpenLink(string url)
		{
			var m = Regex.Match(url ?? "", @"^/(page|space)s/(\d+)(?:\?(.*))?\z");
			if (m.Success)
			{
				Open(m.Groups[1].Value + ":" + m.Groups[2].Value + (m.Groups[3].Success ? "?" + m.Groups[3].Value : ""));
				return;
			}
			Uri uri;
			if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != "http" && uri.Scheme != "https") return;
			try { Dialogs.Start(uri.AbsoluteUri); }
			catch (System.ComponentModel.Win32Exception) { Dialogs.Message(this, "이 링크를 열 프로그램이 없습니다.\n" + url); }
		}

		Tab AddTab(string key, string title)
		{
			var tab = new Tab { Key = key, Title = title, Label = Theme.Label(title, 13) };
			tab.Label.ClearValue(TextBlock.ForegroundProperty);
			tab.Label.TextWrapping = TextWrapping.NoWrap;
			tab.Label.TextTrimming = TextTrimming.CharacterEllipsis;
			tab.Label.Margin = new Thickness(12, 0, 4, 0);
			var close = Theme.IconButton("\uE711", "탭 닫기", () => CloseTab(key), 9);
			close.Width = close.Height = 22;
			close.Margin = new Thickness(0, 0, 5, 0);
			close.Focusable = false;
			DockPanel.SetDock(close, Dock.Right);
			tab.Item = new TabItem { Style = Theme.Named("Tab"), Header = new DockPanel { Children = { close, tab.Label } } };
			// 고른 탭은 바탕이 파래서 글자색을 따라간다
			close.SetBinding(ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = tab.Item });
			tab.Item.MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTab(key); };
			tab.Item.PreviewMouseMove += (s, e) =>
			{
				if (e.LeftButton != MouseButtonState.Pressed || close.IsMouseOver || Mouse.Captured is ButtonBase) return;
				if (tab.Item.CaptureMouse()) tab.Item.Cursor = Cursors.SizeWE;
				Slide(tab, e.GetPosition(strip).X);
			};
			tab.Item.PreviewMouseLeftButtonUp += (s, e) =>
			{
				tab.Item.ReleaseMouseCapture();
				tab.Item.Cursor = null;
			};
			tabs.Add(tab);
			arranging = true;
			strip.Items.Add(tab.Item);
			arranging = false;
			return tab;
		}

		/// <summary>끌고 있는 탭이 옆 탭의 가운데를 넘으면 자리를 바꾼다</summary>
		void Slide(Tab tab, double x)
		{
			int from = tabs.IndexOf(tab), to = from;
			for (int i = 0; i < tabs.Count; i++)
			{
				if (i == from) continue;
				double middle = tabs[i].Item.TranslatePoint(new Point(tabs[i].Item.ActualWidth / 2, 0), strip).X;
				if (i < from && x < middle) { to = i; break; }
				if (i > from && x > middle) to = i;
			}
			if (to == from) return;
			// 끄는 탭을 빼면 마우스를 놓치므로 사이에 있는 탭을 반대쪽으로 옮긴다
			arranging = true;
			int step = to > from ? 1 : -1;
			for (int i = from; i != to; i += step)
			{
				var other = tabs[i + step];
				strip.Items.Remove(other.Item);
				strip.Items.Insert(i, other.Item);
				tabs.RemoveAt(i + step);
				tabs.Insert(i, other);
			}
			strip.SelectedItem = current == null ? null : current.Item;
			arranging = false;
			strip.UpdateLayout();
		}

		void Picked(object sender, SelectionChangedEventArgs e)
		{
			if (arranging || e.OriginalSource != strip) return;
			var tab = tabs.FirstOrDefault(t => t.Item == strip.SelectedItem);
			if (tab != null && tab != current) Logs.Debug("Shell", "탭 고르기 " + tab.Key);
			if (tab != null) Enter(tab);
		}

		/// <summary>지금 탭의 내용을 저장한다. 저장하지 못했으면 false</summary>
		public bool Leave()
		{
			if (current == null || current.View == null) return true;
			bool saved = false;
			try { Try(() => saved = current.View.Leave()); }
			// 디스크가 가득 찼을 때 등. 창을 닫는 중에 예외가 나가면 WPF 는 묻지 않고 닫는다
			catch (DbException e) { Dialogs.Message(this, "저장하지 못했습니다.\n" + e.Message); }
			return saved;
		}

		bool Enter(Tab tab)
		{
			if (tab != current)
			{
				if (!Leave())
				{
					Status("저장하지 못해 탭을 옮기지 않았습니다");
					Choose(current);
					return false;
				}
				if (tab.View == null)
				{
					int colon = tab.Key.IndexOf(':');
					string name = colon < 0 ? tab.Key : tab.Key.Substring(0, colon), argument = colon < 0 ? "" : tab.Key.Substring(colon + 1);
					View view = null;
					if (!Try(() =>
					{
						view = View.Make(this, name, argument);
						if (view == null) throw ApiException.NotFound("'" + name + "' 화면이 없습니다.");
					}))
					{
						Choose(current);
						return false;
					}
					tab.View = view;
					tab.Seen = changes;
				}
				current = tab;
				host.Content = tab.View;
				DrawPanel();
				if (tab.Key.StartsWith("page:")) Remember(long.Parse(tab.Key.Substring(5)));
				if (tab.Seen != changes && Lists.Contains(tab.Key.Split(':')[0])) Reload(tab);
			}
			Choose(tab);
			tab.Item.BringIntoView();
			tree.Select(tab.Key);
			ShowTitles();
			ShowState();
			return true;
		}

		void Choose(Tab tab)
		{
			arranging = true;
			strip.SelectedItem = tab == null ? null : tab.Item;
			arranging = false;
		}

		void Reload(Tab tab)
		{
			tab.Seen = changes;
			Try(tab.View.Refresh);
		}

		public void CloseTab(string key)
		{
			var tab = tabs.FirstOrDefault(t => t.Key == key);
			if (tab == null) return;
			Logs.Debug("Shell", "탭 닫기 " + key);
			// 다른 탭은 떠날 때 이미 저장했다
			if (tab == current && !Leave() && !Dialogs.Confirm(this, "저장하지 못한 내용이 있습니다. 그래도 닫을까요?")) return;
			Remove(tab);
			if (tabs.Count == 0) Open("home");
		}

		void Remove(Tab tab)
		{
			int at = tabs.IndexOf(tab);
			tabs.Remove(tab);
			arranging = true;
			strip.Items.Remove(tab.Item);
			arranging = false;
			if (tab != current) return;
			// 이미 저장했거나 없어진 문서라 다시 저장하지 않는다
			current = null;
			host.Content = null;
			DrawPanel();
			if (tabs.Count > 0) Enter(tabs[Math.Min(at, tabs.Count - 1)]);
		}

		/// <summary>지우거나 보관한 문서와 그 하위의 탭을 닫는다. 보고 있었으면 next 를 연다</summary>
		public void Forget(PageIndex before, long id, string next)
		{
			bool watching = false;
			foreach (var tab in tabs.ToList())
			{
				var m = Regex.Match(tab.Key, @"^(page|space|history|manage):(\d+)\z");
				if (!m.Success || !before.Chain(long.Parse(m.Groups[2].Value)).Any(p => p.Id == id)) continue;
				watching |= tab == current;
				if (tab == current)
				{
					current = null;
					host.Content = null;
				}
				Remove(tab);
			}
			if (watching || tabs.Count == 0) Open(next);
		}

		void Step(int step)
		{
			if (tabs.Count > 1) Enter(tabs[(tabs.IndexOf(current) + step + tabs.Count) % tabs.Count]);
		}

		/// <summary>최근 본 문서의 번호. 최근 것이 앞이다. 지금은 볼 수 없는 문서도 들어 있을 수 있다</summary>
		public List<long> Recent { get { return Json.Items(Settings.Get("recent")).OfType<long>().ToList(); } }

		void Remember(long id)
		{
			Settings.Set("recent", new[] { id }.Concat(Recent.Where(r => r != id)).Take(RecentLimit).Select(r => (object)r).ToList());
		}

		void ShowTitles()
		{
			foreach (var tab in tabs)
			{
				string title = tab.View == null ? tab.Title : tab.View.Title;
				if (string.IsNullOrEmpty(title)) title = "제목 없음";
				if (tab.Label.Text == title) continue;
				tab.Title = tab.Label.Text = title;
				tab.Item.ToolTip = title;
				AutomationProperties.SetName(tab.Item, title);
			}
			var page = CurrentPage;
			string path = page != null ? Index.Path(page.Id) : current == null ? "" : current.Title;
			if (place.Text != path) place.Text = path;
			string name = (current == null ? "" : current.Title + " - ") + "DIMDesk";
			if (Title != name) Title = name;
		}

		// ---- 오른쪽 패널 ----

		/// <summary>지금 탭의 오른쪽 패널을 연다. 탭을 옮기면 숨고 돌아오면 다시 보인다</summary>
		public void ShowPanel(string title, UIElement content)
		{
			if (current == null) return;
			Logs.Debug("Shell", "패널 " + title + " (" + current.Key + ")");
			current.PanelTitle = title;
			current.Panel = content;
			panelHidden = false;
			DrawPanel();
			ShowState();
		}

		public void ClosePanel()
		{
			if (current == null) return;
			current.Panel = null;
			current.PanelTitle = null;
			DrawPanel();
			ShowState();
		}

		/// <summary>지금 탭에 열린 패널의 제목. 없으면 null</summary>
		public string PanelTitle { get { return current == null ? null : current.PanelTitle; } }

		void DrawPanel()
		{
			KeepWidths();
			bool on = current != null && current.Panel != null && !panelHidden;
			panelHost.Content = on ? current.Panel : null;
			panelTitle.Text = on ? current.PanelTitle : "";
			AutomationProperties.SetName(panelBox, panelTitle.Text);
			Fold(right, panelBox, rightSplit, on, "rightWidth", 340, LeastRight);
		}

		public void ShowTree(bool on)
		{
			KeepWidths();
			Fold(left, treeBox, leftSplit, on, "leftWidth", 290, LeastLeft);
			Settings.Set("tree", on);
			ShowState();
		}

		void Fold(ColumnDefinition column, Border box, GridSplitter split, bool on, string name, double normal, double least)
		{
			box.Visibility = split.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
			column.MinWidth = on ? least : 0;
			column.Width = new GridLength(on ? Math.Max(least, Number(name, normal)) : 0);
			Fit();
		}

		double Number(string name, double normal)
		{
			object value = Settings.Get(name);
			return value is double || value is long ? Convert.ToDouble(value) : normal;
		}

		void KeepWidths()
		{
			// 창이 좁아 잠깐 줄어든 폭(ActualWidth)이 아니라 사용자가 정한 폭을 남긴다
			if (treeBox.Visibility == Visibility.Visible && left.Width.IsAbsolute) Settings.Set("leftWidth", Math.Round(left.Width.Value));
			if (panelBox.Visibility == Visibility.Visible && right.Width.IsAbsolute) Settings.Set("rightWidth", Math.Round(right.Width.Value));
		}

		// ---- 안내 ----

		/// <summary>아래에 잠깐 보이는 안내. actionLabel 이 null 이면 단추가 없다</summary>
		public void Toast(string text, string actionLabel, Action action)
		{
			var row = new StackPanel { Orientation = Orientation.Horizontal };
			var box = new Border { Background = Theme.Text, CornerRadius = new CornerRadius(7), Padding = new Thickness(16, 7, 8, 7), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, Child = row };
			var label = Theme.Label(text, 13, false, Brushes.White);
			label.MaxWidth = 460;
			label.Margin = new Thickness(0, 3, 10, 3);
			AutomationProperties.SetLiveSetting(label, AutomationLiveSetting.Polite);
			row.Children.Add(label);
			var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
			Action hide = () =>
			{
				timer.Stop();
				toasts.Children.Remove(box);
			};
			if (actionLabel != null)
			{
				var button = Theme.Button(actionLabel, () => { hide(); Try(action); });
				button.MinHeight = 26;
				button.Padding = new Thickness(10, 2, 10, 2);
				row.Children.Add(button);
			}
			timer.Tick += (s, e) => { if (!box.IsMouseOver && !box.IsKeyboardFocusWithin) hide(); };
			timer.Start();
			// 되돌리기는 마지막 일에만 맞으므로 하나만 보인다
			toasts.Children.Clear();
			toasts.Children.Add(box);
		}

		public void Status(string text)
		{
			status.Text = text;
			light.Fill = Theme.Success;
		}

		/// <summary>화면 스레드에서 오래 걸리는 일의 진행 상황. part 는 0~1, 끝나면 text 를 null 로 부른다</summary>
		public void Progress(string text, double part)
		{
			meter.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
			meter.Value = part;
			status.Text = text ?? "준비됨";
			light.Fill = text == null ? Theme.Success : Theme.Warning;
			// 화면 스레드가 일하는 중이라 지금 그려야 보인다
			if (text != null && !Dialogs.Quiet) Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Render, new Action(() => { }));
		}

		void Work_(string text)
		{
			status.Text = text ?? "준비됨";
			light.Fill = text == null ? Theme.Success : Theme.Warning;
		}

		/// <summary>ApiException 을 안내 창으로 보여 주고 false 를 돌려준다</summary>
		public bool Try(Action job)
		{
			try { job(); }
			catch (ApiException e)
			{
				// 사용자에게 보인 오류도 어디서 났는지 남겨야 고칠 수 있다
				Logs.Warn("Shell", "안내한 오류 " + e.Status + " (" + (CurrentKey ?? "") + ")\r\n" + e);
				Dialogs.Message(this, e.Message);
				return false;
			}
			return true;
		}

		/// <summary>쓰던 내용을 먼저 저장하고 자료를 바꾼 뒤 트리를 다시 읽는다. 하지 못했으면 false</summary>
		public bool Commit(Action job)
		{
			if (!Leave() || !Try(() => Session.Write(job))) return false;
			RefreshTree();
			return true;
		}

		// ---- 다시 읽기 ----

		void Load()
		{
			Session.Read(() =>
			{
				Index = new PageIndex(Pages.Tree(), Session.User.Id);
				Disabled = Extensions.Disabled();
				Unread = Notifications.Unread();
				return 0;
			});
			unread.Text = "알림 " + Unread;
		}

		/// <summary>트리, 알림 개수, 끈 기능을 다시 읽는다. 자료를 바꾸면 창이 스스로 부르므로 보통은 부르지 않아도 된다</summary>
		public void RefreshTree()
		{
			treeStale = false;
			try { Load(); }
			catch (ApiException e)
			{
				// 관리자가 이 계정을 중지했다
				if (e.Status == 401) Program.Expel(this, e.Message);
				else throw;
				return;
			}
			tree.Draw();
			ShowTitles();
		}

		/// <summary>지금 탭의 내용을 다시 읽는다. 제목만 바뀌었으면 부르지 않아도 된다</summary>
		public void RefreshTab()
		{
			if (current != null && current.View != null) Reload(current);
			ShowTitles();
			ShowState();
		}

		/// <summary>타임존을 바꾼 뒤 모든 창의 시각을 다시 그린다. 가려진 탭은 열 때 다시 읽는다</summary>
		public static void Redraw()
		{
			foreach (var shell in All.ToList())
			{
				shell.Changed();
				shell.RefreshTab();
			}
		}

		void RefreshAll()
		{
			if (!Leave()) return;
			RefreshTree();
			RefreshTab();
		}

		void Changed()
		{
			System.Threading.Interlocked.Increment(ref changes);
			treeStale = true;
		}

		void Tick()
		{
			if (closing) return;
			if (treeStale) RefreshTree();
			ShowTitles();
			ShowState();
			Settings.Save();
		}

		// ---- 창 ----

		[DllImport("dwmapi.dll")]
		static extern int DwmSetWindowAttribute(IntPtr window, int name, ref int value, int size);

		/// <summary>제목 표시줄을 메뉴와 같은 색으로 칠한다. Windows 11 에서만 된다</summary>
		public static void PaintCaption(Window window)
		{
			var color = ((SolidColorBrush)Theme.Band).Color;
			int value = color.R | color.G << 8 | color.B << 16;
			DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 35, ref value, 4);
		}

		/// <summary>지난 크기와 위치. 모니터가 바뀌어 보이지 않을 자리면 가운데에 연다</summary>
		void Position(bool restore)
		{
			var area = SystemParameters.WorkArea;
			Width = Math.Max(MinWidth, Math.Min(Number("width", 1360), SystemParameters.VirtualScreenWidth));
			Height = Math.Max(MinHeight, Math.Min(Number("height", 860), SystemParameters.VirtualScreenHeight));
			WindowStartupLocation = WindowStartupLocation.CenterScreen;
			if (Settings.Get("width") == null)
			{
				Width = Math.Min(Width, area.Width - 40);
				Height = Math.Min(Height, area.Height - 40);
			}
			if (!restore || Settings.Get("left") == null) return;
			double x = Number("left", 0), y = Number("top", 0);
			var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
			if (screen.Contains(new Point(x + 60, y + 10)) && screen.Contains(new Point(x + Width - 60, y + 40)))
			{
				WindowStartupLocation = WindowStartupLocation.Manual;
				Left = x;
				Top = y;
			}
			if (Equals(Settings.Get("maximized"), true)) WindowState = WindowState.Maximized;
		}

		void Reopen()
		{
			foreach (object saved in Json.Items(Settings.Get("tabs")))
			{
				string key = Json.Str(saved, "key");
				var m = Regex.Match(key, @"^(page|space|history|manage):(\d+)\z");
				// 그사이 지웠거나 볼 수 없게 된 문서는 열지 않는다
				if (key == "" || m.Success && Index.Find(long.Parse(m.Groups[2].Value)) == null || tabs.Any(t => t.Key == key)) continue;
				var tab = AddTab(key, "");
				tab.Title = tab.Label.Text = Json.Str(saved, "title");
				AutomationProperties.SetName(tab.Item, tab.Title);
			}
			if (tabs.Count == 0) return;
			string last = Json.Str(Settings.Get("tab"));
			var tab_ = tabs.FirstOrDefault(t => t.Key == last) ?? tabs[0];
			// 열지 못한 탭은 빼고 다음 탭을 연다
			while (tab_ != null && !Enter(tab_))
			{
				Remove(tab_);
				tab_ = tabs.FirstOrDefault();
			}
		}

		void Keep()
		{
			KeepWidths();
			var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
			// 한 번도 띄우지 않은 창은 위치가 없다
			if (!bounds.IsEmpty && !double.IsNaN(bounds.Left))
			{
				Settings.Set("left", bounds.Left);
				Settings.Set("top", bounds.Top);
				Settings.Set("width", bounds.Width);
				Settings.Set("height", bounds.Height);
			}
			Settings.Set("maximized", WindowState == WindowState.Maximized);
			Settings.Set("tabs", tabs.Select(t => (object)new Dictionary<string, object> { { "key", t.Key }, { "title", t.Title } }).ToList());
			Settings.Set("tab", CurrentKey ?? "");
			Settings.Save();
		}

		void Leaving(object sender, System.ComponentModel.CancelEventArgs e)
		{
			if (!Leave() && !Dialogs.Confirm(this, "저장하지 못한 내용이 있습니다. 그래도 닫을까요?"))
			{
				e.Cancel = true;
				return;
			}
			Keep();
			closing = true;
		}

		void Gone(object sender, EventArgs e)
		{
			tick.Stop();
			unreadTick.Stop();
			Session.Written -= Changed;
			Session.Working -= Work_;
			All.Remove(this);
			// 화면이 Unloaded 에서 정리하게 한다
			host.Content = null;
			Program.Closed();
		}

		/// <summary>처리하지 못한 오류가 났을 때 열린 문서를 초안으로 남긴다. 저장하지 못한 문서의 제목을 돌려준다</summary>
		public List<string> Rescue()
		{
			var lost = new List<string>();
			foreach (var tab in tabs.Where(t => t.View != null))
			{
				bool saved = false;
				// 한 화면이 실패해도 나머지는 남긴다
				try { saved = tab.View.Rescue(); }
				catch (Exception) { }
				if (!saved) lost.Add(tab.View.Title.Trim() == "" ? "제목 없음" : tab.View.Title);
			}
			return lost;
		}
	}
}
