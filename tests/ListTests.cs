using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DIMDesk
{
	/// <summary>종류별 편집기와 목록 화면. 창을 띄우지 않고 단추와 명령을 직접 부른다</summary>
	class ListTests
	{
		static int count;

		static void With(Action<Shell> job)
		{
			Dialogs.Quiet = true;
			var shell = new Shell(Session.Login("admin", "root"), false);
			try
			{
				Capture.Settle((FrameworkElement)shell.Content, 1400, 900);
				job(shell);
				Dialogs.Done();
			}
			finally { shell.Close(); }
		}

		static Page New(Shell shell, long parent, string title, string kind = "페이지", string content = "", string board = null)
		{
			var made = shell.Session.Write(() =>
			{
				var page = Pages.Create(parent, title, kind);
				return content == "" && board == null ? page : Pages.SaveDraft(page.Id, title, content, board == null ? null : Json.Parse(board), page.Revision);
			});
			shell.RefreshTree();
			return made;
		}

		static long Team(Shell shell)
		{
			long id = shell.Session.Write(() => Pages.CreateSpace("팀" + ++count)).Id;
			shell.RefreshTree();
			return id;
		}

		/// <summary>문서 화면 대신 편집기를 들고 있다. 바뀔 때마다 초안으로 저장한다</summary>
		class Host
		{
			public readonly Shell Shell;
			public readonly KindEditor Editor;
			public Page Page;
			public int Changes;
			public string Named;

			public Host(Shell shell, Page page, string kind = null, bool readOnly = false)
			{
				Shell = shell;
				Page = page;
				Editor = KindEditor.Make(shell, kind ?? page.Kind);
				Editor.Naming = name => Named = name;
				Editor.Changed += () =>
				{
					Changes++;
					Page = shell.Session.Write(() => Pages.SaveDraft(Page.Id, Page.Title, Page.Content, Editor.Board, Pages.Get(Page.Id).Revision));
				};
				Editor.Load(page, page.Board == null ? null : Json.Parse(page.Board), readOnly);
				Settle();
			}

			public void Settle()
			{
				Capture.Settle(Editor, 1000, 900);
				Capture.Settle((FrameworkElement)Shell.Content, 1400, 900);
			}

			public object Saved { get { return Page.Board == null ? null : Json.Parse(Page.Board); } }

			/// <summary>다른 창에서 고친 내용이 온다</summary>
			public void Remote(string board)
			{
				Editor.Load(Page, Json.Parse(board), false);
				Settle();
			}

			public void Click(string name)
			{
				ListTests.Click(Editor, name);
				Settle();
			}

			/// <summary>오른쪽 패널의 단추</summary>
			public void Panel(string name)
			{
				ListTests.Click(PanelOf(Shell), name);
				Settle();
			}

			public T Input<T>(string name) where T : FrameworkElement { return Find<T>(PanelOf(Shell), name); }
		}

		static IEnumerable<DependencyObject> Below(DependencyObject root)
		{
			for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
			{
				var child = VisualTreeHelper.GetChild(root, i);
				yield return child;
				foreach (var inner in Below(child)) yield return inner;
			}
		}

		static List<T> All<T>(DependencyObject root, string name) where T : FrameworkElement { return Below(root).OfType<T>().Where(e => AutomationProperties.GetName(e) == name).ToList(); }

		static T Find<T>(DependencyObject root, string name) where T : FrameworkElement
		{
			var found = All<T>(root, name);
			if (found.Count == 0) throw new TestFailed(name + " 이(가) 없습니다. 있는 것: " + string.Join(", ", Below(root).OfType<T>().Select(e => AutomationProperties.GetName(e))));
			return found[0];
		}

		static DependencyObject PanelOf(Shell shell) { return Find<Border>((DependencyObject)shell.Content, shell.PanelTitle); }

		static void Click(DependencyObject root, string name) { Dialogs.Click(Find<ButtonBase>(root, name)); }

		static List<string> Words(DependencyObject root) { return Below(root).OfType<TextBlock>().Select(t => t.Text).ToList(); }

		static FrameworkElement Screen(Shell shell, string key)
		{
			shell.Open(key);
			Assert.Equal(key.Split('?')[0], shell.CurrentKey);
			return Shown(shell);
		}

		/// <summary>지금 탭의 화면을 배치해 돌려준다</summary>
		static FrameworkElement Shown(Shell shell)
		{
			Capture.Settle((FrameworkElement)shell.Content, 1400, 900);
			return Below((DependencyObject)shell.Content).OfType<View>().First();
		}

		static bool Says(DependencyObject root, string text) { return Words(root).Any(w => w.Contains(text)); }

		// ---- 프로젝트 보드 ----

		[Test]
		public void TaskBoardEditsMovesAndRemoves()
		{
			With(shell =>
			{
				var page = New(shell, shell.Index.Mine.Id, "보드", "페이지", "", "[{\"title\":\"가\",\"status\":0,\"owner\":\"\",\"date\":\"\",\"source\":\"9:n1\"},{\"title\":\"나\",\"status\":1,\"owner\":\"김\",\"date\":\"2027-01-05\"}]");
				var host = new Host(shell, page, "board");
				Assert.True(Says(host.Editor, "담당자 미정　·　기한 미정"));
				Assert.Equal(0, host.Changes, "열기만 해서는 바뀌지 않는다");

				host.Click("완료 항목 추가");
				Dialogs.Expect("이름을 입력하세요");
				host.Panel("저장");
				host.Input<TextBox>("이름").Text = " 다 ";
				host.Input<TextBox>("기한").Text = "2027-2-3";
				host.Input<ComboBox>("담당자").Text = "이";
				host.Panel("저장");
				Assert.Equal(null, shell.PanelTitle);
				Assert.Equal("{\"title\":\"다\",\"status\":2,\"owner\":\"이\",\"date\":\"2027-02-03\"}", Json.Write(Json.Items(host.Saved)[2]));

				// 고치는 사이 다른 사람이 순서와 담당자를 바꿨다. 내가 고친 칸만 바뀐다
				host.Click("가");
				host.Input<TextBox>("이름").Text = "가2";
				host.Remote("[{\"title\":\"나\",\"status\":1,\"owner\":\"김\",\"date\":\"2027-01-05\"},{\"title\":\"가\",\"status\":0,\"owner\":\"박\",\"date\":\"\",\"source\":\"9:n1\"}]");
				host.Panel("저장");
				Assert.Equal("[{\"title\":\"나\",\"status\":1,\"owner\":\"김\",\"date\":\"2027-01-05\"},{\"title\":\"가2\",\"status\":0,\"owner\":\"박\",\"date\":\"\",\"source\":\"9:n1\"}]", host.Page.Board);

				host.Click("나");
				host.Remote("[{\"title\":\"가2\",\"status\":0,\"owner\":\"박\",\"date\":\"\",\"source\":\"9:n1\"}]");
				Dialogs.Expect("다른 사람이 이 항목을 삭제했습니다.");
				host.Panel("저장");
				Assert.Equal(1, Json.Items(host.Editor.Board).Count);

				var board = (TaskBoard)host.Editor;
				board.Move(new Dictionary<string, object>(), 2);
				host.Click("목록");
				Assert.True(Says(host.Editor, "시작 전"));
				host.Click("가2");
				host.Input<ComboBox>("상태").SelectedValue = "2";
				host.Panel("저장");
				Assert.Equal(2, Json.Int(Json.Items(host.Saved)[0], "status"));

				Dialogs.Expect("보드와 항목 1개를 삭제할까요?", false);
				host.Click("보드 삭제");
				Assert.True(host.Editor.Board != null);
				Dialogs.Expect("보드와 항목 1개를 삭제할까요?", true);
				host.Click("보드 삭제");
				Assert.Equal(null, host.Page.Board);
				var kept = shell.Session.Read(() => Versions.Latest(page.Id));
				Assert.Equal(Reason.BeforeDelete, kept.Reason);
				Assert.True(kept.Board.Contains("가2"));
			});
		}

		[Test]
		public void ReadersCannotChangeBoards()
		{
			With(shell =>
			{
				string tasks = "[{\"title\":\"가\",\"status\":0,\"owner\":\"\",\"date\":\"\"}]", notes = "{\"type\":\"whiteboard\",\"notes\":[{\"id\":\"a\",\"text\":\"메모\",\"x\":10,\"y\":10}]}";
				var host = new Host(shell, New(shell, shell.Index.Mine.Id, "읽기1", "페이지", "", tasks), "board", true);
				Assert.Equal(0, All<ButtonBase>(host.Editor, "보드 삭제").Count + All<ButtonBase>(host.Editor, "＋ 항목 추가").Count + All<ButtonBase>(host.Editor, "시작 전 항목 추가").Count);
				Assert.False(Find<Button>(host.Editor, "가").IsHitTestVisible);
				var wall = new Host(shell, New(shell, shell.Index.Mine.Id, "읽기2", "화이트보드", "", notes), null, true);
				Assert.Equal(0, All<ButtonBase>(wall.Editor, "＋ 메모").Count);
				wall.Click("메모");
				Assert.False(wall.Input<ButtonBase>("적용").IsEnabled);
				var data = new Host(shell, New(shell, shell.Index.Mine.Id, "읽기3", "데이터베이스", "", "{\"type\":\"database\",\"columns\":[{\"id\":\"n\",\"name\":\"이름\",\"type\":\"text\"}],\"rows\":[{\"id\":\"r\",\"values\":{\"n\":\"값\"}}]}"), null, true);
				Assert.Equal(0, All<ButtonBase>(data.Editor, "행 삭제").Count + All<ButtonBase>(data.Editor, "＋ 행").Count);
				Assert.False(Find<TextBox>(data.Editor, "이름").IsEnabled);
				var link = new Host(shell, New(shell, shell.Index.Mine.Id, "읽기4", "스마트 링크"), null, true);
				Assert.True(Says(link.Editor, "아직 주소를 넣지 않았습니다."));
			});
		}

		// ---- 화이트보드 ----

		static object Note(Host host, int at) { return Json.Items(Json.Get(host.Saved, "notes"))[at]; }

		[Test]
		public void WhiteboardPlacesClassifiesAndDecides()
		{
			With(shell =>
			{
				var host = new Host(shell, New(shell, shell.Index.Mine.Id, "벽", "화이트보드"));
				var wall = (WhiteboardEditor)host.Editor;
				Assert.Equal(null, host.Editor.Board, "열기만 해서는 자리를 만들지 않는다");
				host.Click("＋ 메모");
				Assert.Equal("메모", shell.PanelTitle);
				Assert.Equal(24, Json.Int(Note(host, 0), "x"));
				host.Input<TextBox>("내용").Text = "첫 줄\r\n둘째 줄";
				host.Input<ComboBox>("결정").SelectedValue = "채택";
				Dialogs.Expect("채택 또는 보류 사유를 입력하세요.");
				host.Panel("적용");
				host.Input<TextBox>("결정 사유").Text = "필요함";
				host.Input<ComboBox>("사용자 효과").SelectedValue = "높음";
				host.Input<ComboBox>("구현 노력").SelectedValue = "작음";
				host.Panel("적용");
				Assert.Equal("첫 줄\n둘째 줄", Json.Str(Note(host, 0), "text"));
				var log = Json.Items(Json.Get(Note(host, 0), "log"));
				Assert.Equal(1, log.Count);
				Assert.Equal("관리자", Json.Str(log[0], "by"));
				Assert.Equal("높음", Json.Str(log[0], "effect"));
				Assert.True(Says(PanelOf(shell), "채택 · 필요함\n효과 높음 / 노력 작음"));

				Func<object> live = () => Items(wall)[0];
				Assert.True(wall.Press(live(), Key.Right, false));
				Assert.True(wall.Press(live(), Key.Down, true));
				Assert.Equal(new List<int> { 36, 84 }, new List<int> { Json.Int(Note(host, 0), "x"), Json.Int(Note(host, 0), "y") });
				wall.Place(live(), -50, 9000);
				Assert.Equal(new List<int> { 0, 4000 }, new List<int> { Json.Int(Note(host, 0), "x"), Json.Int(Note(host, 0), "y") });
				Assert.False(wall.Press(live(), Key.A, false));

				host.Click("우선순위");
				Assert.True(Says(host.Editor, "우선 검토 · 효과 높음 / 노력 작음"));
				wall.Press(live(), Key.Right, false);
				Assert.Equal("큼", Json.Str(Note(host, 0), "effort"));
				Assert.Equal(true, Json.Get(Note(host, 0), "review"));
				host.Settle();
				Assert.True(Says(host.Editor, "채택 · 재검토 · 효과 높음 · 노력 큼"));
				string name = "첫 줄\n둘째 줄, 채택 · 재검토 · 효과 높음 · 노력 큼";
				host.Click(name);
				host.Panel("적용");
				Assert.Equal(null, Json.Get(Note(host, 0), "review"));
				Assert.Equal(2, Json.Items(Json.Get(Note(host, 0), "log")).Count);
				// 결정은 그대로 두고 평가만 바꾸면 다시 검토한다
				host.Input<ComboBox>("구현 노력").SelectedValue = "작음";
				host.Panel("적용");
				Assert.Equal(true, Json.Get(Note(host, 0), "review"));

				Dialogs.Expect("메모를 삭제할까요?", true);
				host.Panel("삭제");
				Assert.Equal(0, Json.Items(Json.Get(host.Saved, "notes")).Count);
			});
		}

		/// <summary>편집기가 들고 있는 메모. Board 는 사본이라 따로 꺼낸다</summary>
		static List<object> Items(BoardEditor editor)
		{
			var data = typeof(BoardEditor).GetField("Data", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(editor);
			return Json.Items(Json.Get(data, "notes") ?? Json.Get(data, "rows"));
		}

		[Test]
		public void WhiteboardWarnsAboutOthersAndMakesTaskOnce()
		{
			With(shell =>
			{
				long team = Team(shell);
				const string before = "{\"type\":\"whiteboard\",\"notes\":[{\"id\":\"a\",\"text\":\"검색\",\"x\":10,\"y\":10,\"tone\":\"peach\",\"effect\":\"높음\",\"effort\":\"작음\",\"decision\":\"채택\",\"reason\":\"좋음\",\"log\":[]}]}";
				var plain = New(shell, team, "본문만");
				var target = New(shell, team, "계획", "페이지", "", "[]");
				var host = new Host(shell, New(shell, team, "벽", "화이트보드", "", before));
				const string card = "검색, 채택 · 효과 높음 · 노력 작음";
				host.Click(card);
				host.Remote(before.Replace("검색", "빠른 검색").Replace("\"x\":10", "\"x\":70"));
				host.Input<TextBox>("내용").Text = "내 검색";
				Dialogs.Expect("그 사이 다른 사람이 이 메모를 고쳤습니다.\n빠른 검색");
				host.Panel("적용");
				host.Panel("적용");
				Assert.Equal("내 검색", Json.Str(Note(host, 0), "text"));
				Assert.Equal(70, Json.Int(Note(host, 0), "x"));

				var pick = host.Input<ComboBox>("프로젝트 보드가 들어갈 문서");
				var order = pick.Items.Cast<KeyValuePair<string, string>>().Select(o => o.Key).ToList();
				Assert.True(order.IndexOf(target.Id.ToString()) < order.IndexOf(plain.Id.ToString()), "보드가 있는 문서가 앞에 온다");
				pick.SelectedValue = target.Id.ToString();
				host.Input<TextBox>("담당자").Text = "김민지";
				host.Panel("작업 만들기");
				var tasks = Json.Items(Json.Parse(shell.Session.Read(() => Pages.Get(target.Id)).Board));
				Assert.Equal(1, tasks.Count);
				Assert.Equal(host.Page.Id + ":a", Json.Str(tasks[0], "source"));
				Assert.True(Says(PanelOf(shell), "연결한 작업이 있는 문서"));
				Assert.Equal(0, All<ButtonBase>(PanelOf(shell), "작업 만들기").Count);

				host.Click("내 검색, 채택 · 효과 높음 · 노력 작음");
				host.Remote("{\"type\":\"whiteboard\",\"notes\":[]}");
				Dialogs.Expect("다른 사람이 이 메모를 삭제했습니다.");
				host.Panel("적용");
				// 옮기는 사이 지워진 메모는 되살리지 않는다
				((WhiteboardEditor)host.Editor).Place(Json.Parse(before), 5, 5);
				Assert.Equal(0, Json.Items(Json.Get(host.Editor.Board, "notes")).Count);
			});
		}

		// ---- 데이터베이스 ----

		const string Sheet = "{\"type\":\"database\",\"columns\":[{\"id\":\"n\",\"name\":\"이름\",\"type\":\"text\"},{\"id\":\"c\",\"name\":\"수\",\"type\":\"number\"},{\"id\":\"s\",\"name\":\"상태\",\"type\":\"select\",\"options\":[\"할 일\",\"끝\"]},{\"id\":\"d\",\"name\":\"날\",\"type\":\"date\"},{\"id\":\"k\",\"name\":\"확인\",\"type\":\"check\"}],"
			+ "\"rows\":[{\"id\":\"1\",\"values\":{\"n\":\"10번\",\"c\":\"9\",\"s\":\"끝\"}},{\"id\":\"2\",\"values\":{\"n\":\"2번\",\"c\":\"10\",\"s\":\"할 일\",\"k\":true}},{\"id\":\"3\",\"values\":{\"n\":\"\",\"s\":\"없앤 값\"}}]}";

		static List<string> Column(Host host, string name) { return All<TextBox>(host.Editor, name).Select(b => b.Text).ToList(); }

		[Test]
		public void DatabaseEditsFiltersAndSorts()
		{
			With(shell =>
			{
				var host = new Host(shell, New(shell, shell.Index.Mine.Id, "표", "데이터베이스", "", Sheet));
				Assert.Equal(new List<string> { "10번", "2번", "" }, Column(host, "이름"));
				Assert.Equal("없앤 값", All<ComboBox>(host.Editor, "상태")[2].SelectedValue);
				Assert.Equal(0, host.Changes, "그리기만 해서는 바뀌지 않는다");

				Action<string> sort = key => { Find<ComboBox>(host.Editor, "정렬").SelectedValue = key; host.Settle(); };
				sort("n|"); Assert.Equal(new List<string> { "2번", "10번", "" }, Column(host, "이름"));
				sort("n|desc"); Assert.Equal(new List<string> { "10번", "2번", "" }, Column(host, "이름"), "빈 값은 늘 뒤");
				sort("c|"); Assert.Equal(new List<string> { "9", "10", "" }, Column(host, "수"));
				sort("s|"); Assert.Equal(new List<string> { "", "2번", "10번" }, Column(host, "이름"));
				sort("|");
				Find<TextBox>(host.Editor, "거르기").Text = "예"; host.Settle();
				Assert.Equal(new List<string> { "2번" }, Column(host, "이름"));
				Find<TextBox>(host.Editor, "거르기").Text = "ㅋ"; host.Settle();
				Assert.True(Says(host.Editor, "조건에 맞는 행이 없습니다."));
				Find<TextBox>(host.Editor, "거르기").Text = ""; host.Settle();

				Action<string, int, string> type = (name, at, text) => All<TextBox>(host.Editor, name)[at].Text = text;
				Func<int, string, object> value = (row, column) => Json.Get(Json.Get(Json.Items(Json.Get(host.Saved, "rows"))[row], "values"), column);
				type("이름", 2, "셋"); Assert.Equal("셋", value(2, "n"));
				type("수", 2, "-1.5"); Assert.Equal("-1.5", value(2, "c"));
				type("수", 2, "abc"); Assert.Equal("-1.5", value(2, "c"));
				type("날", 0, "2027-1-9"); Assert.Equal("2027-01-09", value(0, "d"));
				type("날", 0, "2027-13-9"); Assert.Equal("2027-01-09", value(0, "d"));
				All<ComboBox>(host.Editor, "상태")[0].SelectedValue = "할 일"; Assert.Equal("할 일", value(0, "s"));
				var check = All<CheckBox>(host.Editor, "확인")[0];
				check.IsChecked = true; Dialogs.Click(check); Assert.Equal(true, value(0, "k"));

				// 값만 바뀌었으면 쓰던 칸을 그대로 둔다
				var box = All<TextBox>(host.Editor, "이름")[0];
				host.Remote(host.Page.Board.Replace("2번", "이번"));
				Assert.True(ReferenceEquals(box, All<TextBox>(host.Editor, "이름")[0]), "칸을 새로 만들었습니다");
				Assert.Equal("이번", Column(host, "이름")[1]);

				host.Click("＋ 행");
				Assert.Equal(4, Json.Items(Json.Get(host.Saved, "rows")).Count);
				Dialogs.Expect("이 행을 삭제할까요?", true);
				Dialogs.Click(All<ButtonBase>(host.Editor, "행 삭제")[0]); host.Settle();
				Assert.Equal(new List<string> { "이번", "셋", "" }, Column(host, "이름"));
			});
		}

		[Test]
		public void DatabaseColumnsAndBoardView()
		{
			With(shell =>
			{
				var host = new Host(shell, New(shell, shell.Index.Mine.Id, "새 표", "데이터베이스"));
				Assert.Equal(null, host.Editor.Board);
				Assert.True(Says(host.Editor, "아직 행이 없습니다."));
				Func<string> names = () => string.Join(",", Json.Items(Json.Get(host.Saved, "columns")).Select(c => Json.Str(c, "name")));
				host.Click("＋ 열");
				Dialogs.Expect("열 이름을 입력하세요.");
				host.Panel("적용");
				host.Input<TextBox>("열 이름").Text = "등급";
				host.Input<ComboBox>("종류").SelectedValue = "select";
				host.Input<TextBox>("선택 항목").Text = "상\r\n 하 \r\n\r\n상";
				host.Panel("적용");
				Assert.Equal("이름,상태,담당자,기한,등급", names());
				Assert.Equal(new List<string> { "상", "하" }, Json.Items(Json.Get(Json.Items(Json.Get(host.Saved, "columns"))[4], "options")));
				host.Click("등급");
				host.Panel("← 왼쪽");
				Assert.Equal("이름,상태,담당자,등급,기한", names());
				Dialogs.Expect("등급 열과 값을 삭제할까요?", true);
				host.Panel("열 삭제");
				Assert.Equal("이름,상태,담당자,기한", names());

				host.Click("보드");
				host.Click("진행 중 항목 추가");
				Assert.Equal("행", shell.PanelTitle);
				host.Input<TextBox>("이름").Text = "카드";
				host.Settle();
				Assert.True(Says(host.Editor, "카드"), "행을 고치면 보드도 바뀐다");
				object row = Items((BoardEditor)host.Editor)[0];
				Assert.Equal("진행 중", Json.Str(Json.Get(row, "values"), "status"));
				((DatabaseEditor)host.Editor).Move(row, "status", "완료");
				Assert.Equal("완료", host.Input<ComboBox>("상태").SelectedValue);
				host.Settle();
				host.Click("표");
				Assert.Equal(new List<string> { "카드" }, Column(host, "이름"));
			});
		}

		[Test]
		public void LargeDatabaseMakesOnlyVisibleRows()
		{
			With(shell =>
			{
				string rows = string.Join(",", Enumerable.Range(0, 2000).Select(i => "{\"id\":\"r" + i + "\",\"values\":{\"n\":\"행 " + i + "\",\"c\":\"" + i + "\"}}"));
				var host = new Host(shell, New(shell, shell.Index.Mine.Id, "큰 표", "데이터베이스", "", Sheet.Substring(0, Sheet.IndexOf("\"rows\"")) + "\"rows\":[" + rows + "]}"));
				int made = Column(host, "이름").Count;
				Assert.True(made > 5 && made < 100, "만든 줄 " + made);
				host.Click("＋ 행");
				Assert.Equal("", Column(host, "이름").Last(), "새 행이 보인다");
			});
		}

		// ---- 스마트 링크와 폴더 ----

		[Test]
		public void SmartLinkAndFolder()
		{
			With(shell =>
			{
				Assert.Equal("https://example.com/", LinkEditor.Read(" example.com "));
				Assert.Equal("/pages/3", LinkEditor.Read("/pages/3"));
				foreach (string bad in new[] { "javascript:alert(1)", "file:///c:/x", "localhost:80", "http://", "" }) Assert.Equal(null, LinkEditor.Read(bad), bad);
				long mine = shell.Index.Mine.Id;
				var folder = New(shell, mine, "자료", "폴더");
				var files = new Host(shell, folder);
				Assert.True(Says(files.Editor, "폴더가 비어 있습니다."));
				var child = New(shell, folder.Id, "안쪽");
				files.Editor.Load(folder, null, false);
				Dialogs.Expect("메뉴 콘텐츠 추가", null);
				files.Click("＋ 콘텐츠 추가");

				var host = new Host(shell, New(shell, mine, "", "스마트 링크"));
				Dialogs.Expect("http, https 주소 또는 DIMPage 문서 주소를 입력하세요.");
				host.Click("저장");
				Find<TextBox>(host.Editor, "주소").Text = "/pages/" + child.Id;
				host.Click("저장");
				Assert.Equal("안쪽", host.Named);
				Assert.Equal("{\"type\":\"link\",\"url\":\"/pages/" + child.Id + "\",\"name\":\"\"}", host.Page.Board);
				Assert.True(Says(host.Editor, "자료  /  안쪽"));
				host.Click("수정");
				Find<TextBox>(host.Editor, "주소").Text = "http://example.com/a b";
				host.Click("저장");
				Dialogs.Expect("실행 http://example.com/a%20b");
				host.Click("열기");
				host.Remote("{\"type\":\"link\",\"url\":\"/pages/999999\",\"name\":\"\"}");
				Assert.True(Says(host.Editor, "삭제됐거나 볼 권한이 없습니다"));
				Assert.Equal(0, All<ButtonBase>(host.Editor, "열기").Count);
				var old = new Host(shell, New(shell, mine, "옛 링크", "스마트 링크", "<p>https://old.example/</p>"));
				Assert.Equal("https://old.example/", Find<TextBox>(old.Editor, "주소").Text);
			});
		}

		// ---- 목록 화면 ----

		[Test]
		public void HomeRecentFavoritesAndSpace()
		{
			With(shell =>
			{
				long team = Team(shell);
				var ids = Enumerable.Range(1, 5).Select(i => New(shell, team, "문서" + i).Id).ToList();
				foreach (long id in ids) shell.Open("page:" + id);
				var home = Screen(shell, "home");
				Assert.Equal(0, All<ButtonBase>(home, "문서1").Count, "홈에는 최근 네 개만");
				Assert.Equal(1, All<ButtonBase>(home, "문서5").Count);
				Assert.Equal(1, All<ButtonBase>(Screen(shell, "recent"), "문서1").Count);
				var stars = Screen(shell, "favorites");
				shell.Session.Write(() => Pages.Favorite(ids[0], true));
				shell.RefreshTree();
				Below(stars).OfType<ListScreen>().Concat(new[] { (ListScreen)stars }).First().Watch();
				Click(Shown(shell), "문서1");
				Assert.Equal("page:" + ids[0], shell.CurrentKey);

				var space = Screen(shell, "space:" + team);
				Click(space, "이 공간 구독");
				Assert.True(shell.Session.Read(() => Social.Get(team)).Watching);
				Click(Shown(shell), "구독 중");
				Assert.False(shell.Session.Read(() => Social.Get(team)).Watching);
				Dialogs.Expect("메뉴 콘텐츠 추가", "폴더");
				Click(Shown(shell), "＋ 콘텐츠 추가");
				Assert.Equal(6, shell.Index.Children(team).Count);
				Dialogs.Expect("공간이 없습니다."); shell.Open("space:999999");
			});
		}

		[Test]
		public void SearchFiltersAndRemembersQuery()
		{
			With(shell =>
			{
				long team = Team(shell);
				var body = New(shell, team, "다른 글", "페이지", "<p>찾을말 여기</p>");
				var title = New(shell, shell.Index.Mine.Id, "찾을말 제목");
				shell.Session.Write(() => Pages.Label(body.Id, new List<string> { "표시" }));
				shell.RefreshTree();
				var view = Screen(shell, "search?q=" + Uri.EscapeDataString("찾을말"));
				Assert.True(Says(view, "2건"));
				var order = Below(view).OfType<Button>().Select(b => AutomationProperties.GetName(b)).Where(n => n == "다른 글" || n == "찾을말 제목").ToList();
				Assert.Equal(new List<string> { "찾을말 제목", "다른 글" }, order, "제목이 맞는 것이 먼저");
				Find<ComboBox>(view, "라벨").SelectedValue = "표시";
				Assert.True(Says(Shown(shell), "1건"));
				Click(Shown(shell), "필터 초기화");
				Assert.True(Says(Shown(shell), shell.Index.Documents.Count + "건"));
				view = Screen(shell, "search?label=" + Uri.EscapeDataString("표시"));
				Assert.Equal("", Find<TextBox>(view, "검색어").Text);
				Assert.True(Says(view, "1건"));
				Find<ComboBox>(view, "공간").SelectedValue = shell.Index.Mine.Id.ToString();
				Assert.True(Says(Shown(shell), "검색 결과가 없습니다."));
			});
		}

		[Test]
		public void DraftsDiscardAndTrash()
		{
			With(shell =>
			{
				long mine = shell.Index.Mine.Id;
				var saved = New(shell, mine, "저장한 글", "페이지", "<p>처음</p>");
				shell.Session.Write(() => { Versions.Save(saved.Id, Reason.Save, null); var p = Pages.Get(saved.Id); Pages.SaveDraft(p.Id, p.Title, "<p>고침</p>", null, p.Revision); });
				var fresh = New(shell, mine, "새 글", "페이지", "<p>아직</p>");
				var view = Screen(shell, "drafts");
				Assert.True(Says(view, "v1 뒤에 고침"));
				Dialogs.Expect("저장한 글 초안을 버리고 v1(으)로 되돌릴까요? 버린 내용은 복구할 수 없습니다.", true);
				Click(view, "폐기");
				Assert.Equal("<p>처음</p>", shell.Session.Read(() => Pages.Get(saved.Id)).Content);
				Dialogs.Expect("새 글 문서는 저장한 버전이 없습니다. 휴지통으로 옮길까요?", true);
				Click(Shown(shell), "휴지통으로");
				Assert.True(shell.Index.Find(fresh.Id) == null);
				Assert.False(Says(Shown(shell), "새 글"));
			});
		}

		[Test]
		public void TasksCompleteInTheDocument()
		{
			With(shell =>
			{
				var page = New(shell, shell.Index.Mine.Id, "일", "페이지", "<ul class=\"check\"><li>늦은 일 @관리자 2020-01-01</li></ul>", "[{\"title\":\"보드 일\",\"status\":0,\"owner\":\"admin\",\"date\":\"\"}]");
				var view = Screen(shell, "tasks");
				Assert.True(Says(view, "늦은 일") && Says(view, "보드 일"));
				var box = All<CheckBox>(view, "완료")[0];
				box.IsChecked = true; Dialogs.Click(box);
				Assert.True(shell.Session.Read(() => Pages.Get(page.Id)).Content.Contains("data-done=\"1\""));
				view = Shown(shell);
				Assert.False(Says(view, "늦은 일"));
				// 목록을 본 뒤 문서가 바뀌면 이유를 알리고 다시 읽는다
				shell.Session.Write(() => { var p = Pages.Get(page.Id); Pages.SaveDraft(p.Id, p.Title, p.Content, null, p.Revision); });
				box = All<CheckBox>(view, "완료")[0];
				box.IsChecked = true;
				Dialogs.Expect("그 사이 문서가 바뀌었습니다.");
				Dialogs.Click(box);
				Assert.True(Says(Shown(shell), "남은 작업이 없습니다."));
			});
		}

		[Test]
		public void BlogWritesIntoASpace()
		{
			With(shell =>
			{
				long team = Team(shell);
				var post = New(shell, team, "소식", PageIndex.Blog, "<p>새 소식입니다</p>");
				var view = Screen(shell, "blog");
				Assert.True(Says(view, "새 소식입니다"));
				Find<ComboBox>(view, "공간").SelectedValue = team.ToString();
				Click(view, "글 쓰기");
				Shown(shell);
				var place = Find<ComboBox>(PanelOf(shell), "올릴 공간");
				Assert.Equal(team.ToString(), place.SelectedValue);
				place.SelectedValue = shell.Index.Mine.Id.ToString();
				Assert.True(Says(PanelOf(shell), "개인 공간의 글은 나만 볼 수 있습니다."));
				Click(PanelOf(shell), "쓰기");
				Assert.True(shell.CurrentKey.StartsWith("page:"));
				Assert.Equal(PageIndex.Blog, shell.CurrentPage.Kind);
			});
		}

		[Test]
		public void PeopleFollowAndNotifications()
		{
			With(shell =>
			{
				long team = Team(shell);
				var page = New(shell, team, "함께");
				var other = shell.Session.Write(() => { var u = Users.Create("friend", "친구", "pass1234"); Members.Set(team, u.Id, Role.EDITOR); return u; });
				var friend = Session.Login("friend", "pass1234");
				friend.Write(() => { Comments.Add(page.Id, null, "안녕", "", new List<long> { shell.Session.User.Id }); });
				var view = Screen(shell, "people");
				Assert.True(Says(view, "사람을 팔로우하면"));
				Click(view, "친구 팔로우");
				view = Shown(shell);
				Assert.True(Says(view, "친구 · 함께"));
				Click(view, "친구 (friend)");
				Assert.Equal("person:" + other.Id, shell.CurrentKey);
				Click(Shown(shell), "팔로우 해제");
				Assert.True(Says(Shown(shell), "댓글을 남김"));
				Dialogs.Expect("사용자가 없습니다."); shell.Open("person:999999");

				view = Screen(shell, "notifications");
				Assert.True(Says(view, "친구님이 나를 멘션했습니다") && Says(view, "안녕"));
				Click(view, "읽지 않음, 친구님이 나를 멘션했습니다");
				Assert.Equal("page:" + page.Id, shell.CurrentKey);
				Assert.Equal(0L, shell.Unread);
			});
		}

		[Test]
		public void FilesFilterOpenAndDownload()
		{
			With(shell =>
			{
				var page = New(shell, shell.Index.Mine.Id, "첨부 있음");
				shell.Session.Write(() => { Files.Upload(page.Id, "자료.txt", Actor.Stream("내용")); Files.Upload(page.Id, "그림.png", Actor.Stream("x")); });
				var view = Screen(shell, "files");
				Find<TextBox>(view, "파일 검색").Text = "자료";
				view = Shown(shell);
				Assert.Equal(0, All<ButtonBase>(view, "그림.png").Count);
				string to = Path.Combine(Paths.Data, "받음.txt");
				Dialogs.Expect("다른 이름으로 저장", to);
				Click(view, "자료.txt");
				Assert.Equal("내용", File.ReadAllText(to));
				Click(view, shell.Index.Path(page.Id));
				Assert.Equal("page:" + page.Id, shell.CurrentKey);
			});
		}

		[Test]
		public void ArchiveAndTrashRestore()
		{
			With(shell =>
			{
				shell.Session.Write(() => { Trash.Empty(); });
				long team = Team(shell);
				var parent = New(shell, team, "상위");
				var child = New(shell, parent.Id, "하위");
				shell.Session.Write(() => { Pages.Archive(parent.Id, true); });
				shell.RefreshTree();
				var view = Screen(shell, "archive");
				Assert.True(Says(view, "하위 문서 1개"));
				Click(view, "보관 해제");
				Assert.False(shell.Index.Find(child.Id).Frozen);

				// 같은 제목이 생겼으면 새 제목을 받는다. 또 겹치면 창을 닫지 않는다
				shell.Session.Write(() => { Pages.MoveToTrash(child.Id); });
				New(shell, parent.Id, "하위");
				view = Screen(shell, "trash");
				Dialogs.Expect("복원", (Action<Window>)(w =>
				{
					var boxes = Logical(w).OfType<Control>().ToList();
					var ok = boxes.OfType<Button>().First(b => AutomationProperties.GetName(b) == "복원");
					Dialogs.Click(ok);
					Assert.True(Logical(w).OfType<TextBlock>().Any(t => t.Text.Contains("같은 제목의 페이지가 있습니다.")));
					boxes.OfType<TextBox>().First().Text = "하위 2";
					Dialogs.Click(ok);
				}));
				Click(view, "복원");
				Assert.Equal("page:" + child.Id, shell.CurrentKey);
				Assert.Equal("하위 2", shell.Index.Find(child.Id).Title);

				// 상위가 휴지통에 있으면 복원할 곳을 고른다
				shell.Session.Write(() => { Pages.MoveToTrash(child.Id); Pages.MoveToTrash(parent.Id); });
				shell.RefreshTree();
				view = Screen(shell, "trash");
				var row = Below(view).OfType<Border>().First(b => b.Child is DockPanel && Words(b).Contains("하위 2"));
				Dialogs.Expect("복원", new[] { shell.Index.Mine.Id.ToString(), "하위 3" });
				Click(row, "복원");
				Assert.Equal(shell.Index.Mine.Id, shell.Index.Find(child.Id).ParentId);

				view = Screen(shell, "trash");
				Dialogs.Expect("페이지 2개와 이력, 댓글, 첨부를 영구 삭제할까요?", true);
				Click(view, "휴지통 비우기");
				Assert.True(Says(Shown(shell), "비어 있습니다."));
			});
		}

		static IEnumerable<object> Logical(DependencyObject root)
		{
			foreach (object child in LogicalTreeHelper.GetChildren(root))
			{
				yield return child;
				if (child is DependencyObject) foreach (object inner in Logical((DependencyObject)child)) yield return inner;
			}
		}
	}
}
