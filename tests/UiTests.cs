using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace DIMDesk
{
	/// <summary>창을 띄우지 않고 실제 화면을 누르고 입력한다</summary>
	static class Ui
	{
		/// <summary>키 입력에는 창이 있어야 해서 창 대신 넘긴다</summary>
		class NoWindow : PresentationSource
		{
			public override Visual RootVisual { get; set; }
			public override bool IsDisposed { get { return false; } }
			protected override CompositionTarget GetCompositionTargetCore() { return null; }
		}

		public static void Lay(Shell shell) { Capture.Settle((FrameworkElement)shell.Content, 1400, 900); }

		/// <summary>안에 든 모든 요소. 목록의 줄은 그린 것에만, 본문의 글은 내용에만 있어 둘 다 찾는다</summary>
		public static List<object> Below(object root)
		{
			var found = new HashSet<object>();
			var left = new Stack<object>(new[] { root });
			while (left.Count > 0)
			{
				object at = left.Pop();
				if (!found.Add(at) || !(at is DependencyObject)) continue;
				foreach (object child in LogicalTreeHelper.GetChildren((DependencyObject)at)) left.Push(child);
				if (at is Visual) for (int i = 0; i < VisualTreeHelper.GetChildrenCount((Visual)at); i++) left.Push(VisualTreeHelper.GetChild((Visual)at, i));
			}
			return found.ToList();
		}

		public static T One<T>(Window window, string name) where T : DependencyObject
		{
			var found = Below(window.Content).OfType<T>().Where(e => AutomationProperties.GetName(e) == name).ToList();
			Assert.Equal(1, found.Count, name);
			return found[0];
		}

		public static bool Says(Window window, string text) { return Below(window.Content).OfType<TextBlock>().Any(t => t.Text.Contains(text)); }

		public static void Press(Window window, string name)
		{
			Dialogs.Click(One<Button>(window, name));
			if (window is Shell) Lay((Shell)window);
		}

		/// <summary>위쪽 도구 모음의 단추</summary>
		public static void Tool(Shell shell, string name)
		{
			var button = One<ToggleButton>(shell, name);
			Assert.True(button.IsEnabled, name + " 단추가 꺼져 있습니다");
			Dialogs.Click(button);
			Lay(shell);
		}

		/// <summary>주 메뉴의 항목</summary>
		public static void Menu(Shell shell, string text)
		{
			var item = shell.Menus.SelectMany(m => m.Items.OfType<MenuItem>()).Single(i => Equals(i.Header, text));
			Assert.True(item.IsEnabled, text + " 메뉴가 꺼져 있습니다");
			item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
			Lay(shell);
		}

		public static void Enter(UIElement box)
		{
			foreach (var step in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent })
			{
				var key = new KeyEventArgs(Keyboard.PrimaryDevice, new NoWindow(), 0, Key.Enter) { RoutedEvent = step };
				box.RaiseEvent(key);
				if (key.Handled) return;
			}
		}

		public static void Wait(Func<bool> done, string what)
		{
			var end = DateTime.UtcNow.AddSeconds(30);
			while (!done())
			{
				Assert.True(DateTime.UtcNow < end, "끝나지 않는 일: " + what);
				Capture.Pump();
				Thread.Sleep(10);
			}
		}

		/// <summary>지금 탭의 문서 화면</summary>
		public static PageView Page(Shell shell)
		{
			Lay(shell);
			return Below(shell.Content).OfType<PageView>().Single();
		}

		/// <summary>몇 번째 문단의 끝에 커서를 둔다</summary>
		public static void Caret(PageView view, int paragraph)
		{
			view.Editor.Caret(view.Editor.Box.Document.Blocks.SelectMany(Place.Paragraphs).ElementAt(paragraph).ContentEnd);
			Capture.Pump();
		}

		/// <summary>커서 자리에 한 글자씩 친다</summary>
		public static void Type(PageView view, string text)
		{
			var editor = view.Editor;
			foreach (char letter in text)
			{
				if (letter == '\n')
				{
					editor.Press(Key.Enter, ModifierKeys.None);
					Capture.Pump();
					continue;
				}
				if (editor.Type(letter.ToString())) continue;
				editor.Box.CaretPosition.InsertTextInRun(letter.ToString());
				var at = editor.Box.CaretPosition;
				editor.Caret(at.GetTextInRun(LogicalDirection.Forward).StartsWith(letter.ToString()) ? at.GetPositionAtOffset(1) : at);
				Capture.Pump();
			}
		}

		/// <summary>로그인 창에 입력해 주 창을 연다</summary>
		public static Shell SignIn(string loginId, string password)
		{
			Dialogs.Quiet = true;
			var login = new Login();
			Capture.Settle((FrameworkElement)login.Content, 380, double.NaN);
			One<TextBox>(login, "아이디").Text = loginId;
			One<PasswordBox>(login, "비밀번호").Password = password;
			Press(login, "로그인");
			Assert.True(login.Result != null, "로그인하지 못했습니다");
			Program.Show(login.Result, true);
			var shell = Shell.All.Last();
			Lay(shell);
			return shell;
		}

		/// <summary>도구 모음의 새 문서로 만들고 제목을 적는다</summary>
		public static PageView New(Shell shell, string kind, string title)
		{
			Dialogs.Expect("콘텐츠 추가", kind);
			Dialogs.Click(One<ToggleButton>(shell, "새 문서"));
			var view = Page(shell);
			Assert.Equal(kind, view.Page.Kind);
			One<TextBox>(shell, "페이지 제목").Text = title;
			return view;
		}
	}

	/// <summary>로그인부터 백업까지 사용자가 하는 순서대로</summary>
	class UiTests
	{
		static void With(Action<Shell> job)
		{
			var shell = Ui.SignIn("admin", "root");
			try
			{
				job(shell);
				Dialogs.Done();
			}
			finally { foreach (var each in Shell.All.ToList()) each.Close(); }
		}

		static long NewTeam(Shell shell, string name)
		{
			Dialogs.Expect("팀스페이스 추가", new[] { name });
			Ui.Menu(shell, "새 팀스페이스...");
			Assert.True(shell.CurrentKey.StartsWith("space:"), shell.CurrentKey);
			return shell.CurrentPage.Id;
		}

		[Test]
		public void LoginRefusesAndSignsIn()
		{
			Dialogs.Quiet = true;
			var stopped = Actor.Member(Actor.Admin(), "stopped", 0, null);
			Actor.Admin().Write(() => Users.Update(stopped.Id, null, false, null));
			var login = new Login();
			foreach (var pair in new[] { new[] { "admin", "틀림" }, new[] { "없는사람", "root" }, new[] { stopped.LoginId, "pass1234" } })
			{
				Ui.One<TextBox>(login, "아이디").Text = pair[0];
				Ui.One<PasswordBox>(login, "비밀번호").Password = pair[1];
				Ui.Press(login, "로그인");
				Assert.True(login.Result == null && Ui.Says(login, "아이디 또는 비밀번호가 다릅니다."), pair[0]);
				Assert.Equal("", Ui.One<PasswordBox>(login, "비밀번호").Password);
			}
			login.Close();
			With(shell => Assert.Equal("home", shell.CurrentKey));
		}

		[Test]
		public void SpaceCanBeSharedBeforeItHasPages()
		{
			var other = Actor.Member(Actor.Admin(), "guest", 0, null);
			With(shell =>
			{
				long team = NewTeam(shell, "빈 팀");
				Ui.Tool(shell, "공유");
				Assert.Equal(SharePanel.Name_, shell.PanelTitle);
				Ui.One<ComboBox>(shell, "사용자").SelectedValue = other.Id.ToString();
				Ui.Press(shell, "멤버 추가");
				Assert.Equal(Role.EDITOR, other.Get(team).Role);
				Assert.True(Ui.Says(shell, "guest (" + other.LoginId + ")"));
				shell.ClosePanel();
				Dialogs.Expect("메뉴", "공유 및 권한");
				Ui.Press(shell, "더보기");
				Assert.Equal(SharePanel.Name_, shell.PanelTitle);
			});
		}

		[Test]
		public void WritesFormatsAndKeepsHistory()
		{
			var admin = Actor.Admin();
			With(shell =>
			{
				NewTeam(shell, "개발팀");
				var view = Ui.New(shell, "페이지", "설계");
				long id = view.Id;
				Ui.Caret(view, 0);
				Ui.Type(view, "첫 문단\n굵은 글\n");
				Ui.Caret(view, 1);
				view.Editor.Box.Selection.Select(view.Editor.Box.CaretPosition.Paragraph.ContentStart, view.Editor.Box.CaretPosition.Paragraph.ContentEnd);
				shell.Run("bold");
				Assert.True(shell.Menus.SelectMany(m => m.Items.OfType<MenuItem>()).Single(i => Equals(i.Header, "굵게")).IsChecked);

				Ui.Caret(view, 2);
				Ui.Tool(shell, "표");
				Ui.Press(shell, "2행 2열 표 삽입");
				int first = view.Editor.Box.Document.Blocks.SelectMany(Place.Paragraphs).ToList().FindIndex(p => p.Parent is TableCell);
				Ui.Caret(view, first);
				Ui.Type(view, "단계");
				Ui.Caret(view, first + 2);
				Ui.Type(view, "기반");
				view.Editor.Tables.Act("rowBelow");
				Ui.Lay(shell);
				Ui.Caret(view, first + 4);
				Ui.Type(view, "화면");
				Ui.Tool(shell, "저장");
				string saved = admin.Get(id).Content;
				Assert.True(saved.StartsWith("<p>첫 문단</p><p><b>굵은 글</b></p>"), saved);
				Assert.Equal("단계||기반||화면|", string.Join("|", Regex.Matches(saved, "<t[dh][^>]*>(.*?)</t[dh]>").Cast<Match>().Select(m => m.Groups[1].Value.Replace("<br>", ""))), saved);
				Assert.Equal(1, admin.History(id).Count);
				Ui.Tool(shell, "저장");
				Assert.Equal(1, admin.History(id).Count, "바뀐 것이 없으면 만들지 않는다");

				Ui.Caret(view, 0);
				Ui.Type(view, " 고침");
				Ui.Tool(shell, "저장");
				Assert.Equal(2, admin.History(id).Count);
				Ui.Tool(shell, "이력");
				Assert.Equal("history:" + id, shell.CurrentKey);
				Ui.Press(shell, "비교");
				Assert.True(Ui.Says(shell, "변경: 본문"));
				Ui.One<ListBox>(shell, "저장 이력").SelectedIndex = 1;
				Ui.Lay(shell);
				Dialogs.Expect("v1(으)로 복원할까요?", true);
				Ui.Press(shell, "이 버전으로 복원");
				Assert.Equal("page:" + id, shell.CurrentKey);
				Assert.Equal(saved, admin.Get(id).Content);
				Assert.Equal(saved, Ui.Page(shell).Editor.Html);
				Assert.Equal(3, admin.History(id).Count);
			});
		}

		[Test]
		public void CommentsSearchTrashAndBackup()
		{
			var admin = Actor.Admin();
			With(shell =>
			{
				long team = NewTeam(shell, "협업팀");
				var other = Actor.Member(admin, "minji", team, Role.EDITOR);
				var view = Ui.New(shell, "페이지", "회의록");
				long id = view.Id;
				Ui.Caret(view, 0);
				Ui.Type(view, "다음 배포는 금요일");
				Ui.Tool(shell, "저장");

				Ui.Tool(shell, "댓글");
				var box = Ui.One<TextBox>(shell, "댓글");
				// 커서 앞의 이름으로 찾으므로 끝에서 한 글자를 지운다
				box.Text = "확인 @minx";
				box.CaretIndex = box.Text.Length;
				EditingCommands.Backspace.Execute(null, box);
				Ui.Press(shell, "minji (" + other.LoginId + ")");
				Ui.Press(shell, "등록");
				Assert.Equal("확인 @minji", admin.Read(() => Comments.List(id)).Single().Content.Trim());
				Assert.Equal(1, other.Notices().Count);
				Ui.One<Button>(shell, "댓글 1");
				Ui.Press(shell, "해결");
				Ui.One<Button>(shell, "다시 열기");
				shell.ClosePanel();

				var search = Ui.One<TextBox>(shell, "검색");
				search.Text = "금요일";
				Ui.Enter(search);
				Ui.Lay(shell);
				Assert.Equal("search", shell.CurrentKey);
				Assert.True(Ui.Says(shell, "1건"));
				// 바꾼 제목은 창이 0.5초마다 읽는 목록에서 온다
				Ui.Wait(() => Ui.Below(shell.Content).OfType<Button>().Any(b => AutomationProperties.GetName(b) == "회의록"), "검색 결과의 제목");
				Ui.Press(shell, "회의록");
				Assert.Equal("page:" + id, shell.CurrentKey);

				Ui.Menu(shell, "휴지통으로 이동");
				Assert.Equal("space:" + team, shell.CurrentKey);
				Assert.True(shell.Index.Find(id) == null);
				Assert.Equal(0, admin.Find("금요일").Count);
				shell.Open("trash");
				Ui.Lay(shell);
				Ui.Press(shell, "복원");
				Assert.Equal("page:" + id, shell.CurrentKey);
				Assert.Equal("<p>다음 배포는 금요일</p>", Ui.Page(shell).Editor.Html);

				shell.Open("admin");
				Ui.One<ListBox>(shell, "관리 항목").SelectedItem = "백업";
				Ui.Lay(shell);
				Ui.Press(shell, "지금 백업");
				Ui.Wait(() => Ui.Below(shell.Content).OfType<Button>().Any(b => AutomationProperties.GetName(b) == "검증"), "백업");
				Ui.Press(shell, "검증");
				Ui.Wait(() => Ui.Says(shell, "검증 통과"), "검증");
			});
		}

		[Test]
		public void UnsavedTextIsKeptOnThisPcAndComesBack()
		{
			var admin = Actor.Admin();
			With(shell =>
			{
				var view = Ui.New(shell, "페이지", "남길 글");
				Assert.True(view.Flush());
				long id = view.Id, me = shell.Session.User.Id;
				DateTime at;
				Assert.True(Unsaved.Load(me, id, out at) == null, "저장했으면 남기지 않는다");

				// 다른 창에서 보관해 저장이 거절된다. 그래도 탭을 떠날 수 있고 쓰던 내용은 파일에 남는다
				admin.Write(() => Pages.Archive(id, true));
				Ui.One<TextBox>(shell, "페이지 제목").Text = "남길 글 고침";
				Dialogs.Expect("보관한 문서입니다");
				Dialogs.Expect("이 PC 에 따로 남겼습니다");
				Assert.True(view.Leave(), "탭에 갇히지 않는다");
				Assert.Equal("남길 글 고침", Unsaved.Load(me, id, out at).Title);
				Assert.Equal("남길 글", admin.Get(id).Title);

				// 다시 저장할 수 있게 되면 저장하고 파일을 지운다
				admin.Write(() => Pages.Archive(id, false));
				Assert.True(view.Flush());
				Assert.Equal("남길 글 고침", admin.Get(id).Title);
				Assert.True(Unsaved.Load(me, id, out at) == null, "저장한 뒤에는 지운다");

				// 지난번에 남긴 내용은 문서를 다시 열 때 되살린다
				Assert.True(view.Leave());
				shell.CloseTab("page:" + id);
				Assert.True(Unsaved.Keep(me, id, new PageDraft { Title = "되살린 제목", Content = "<p>되살린 글</p>" }));
				Dialogs.Expect("되살릴까요", true);
				shell.Open("page:" + id);
				var again = Ui.Page(shell);
				Capture.Pump();
				Assert.Equal("되살린 제목", again.Title);
				Assert.True(again.Flush());
				Assert.Equal("<p>되살린 글</p>", admin.Get(id).Content);
				Assert.True(Unsaved.Load(me, id, out at) == null);
				Assert.True(admin.History(id).Any(v => v.Title == "남길 글 고침"), "덮인 내용은 이력에 있다");
			});
		}

		[Test]
		public void BoardWhiteboardAndDatabaseInTheRealPage()
		{
			var admin = Actor.Admin();
			With(shell =>
			{
				NewTeam(shell, "보드팀");
				var view = Ui.New(shell, "페이지", "프로젝트");
				Ui.Press(shell, "프로젝트 보드");
				Ui.Press(shell, "시작 전 항목 추가");
				Ui.One<TextBox>(shell, "이름").Text = "첫 작업";
				Ui.Press(shell, "저장");
				Assert.True(view.Flush());
				Assert.True(admin.Get(view.Id).Board.Contains("첫 작업"));
				Assert.True(Ui.Says(shell, "첫 작업"));
				Assert.True(view.Leave());

				shell.Open("space:" + shell.Index.Root(view.Id).Id);
				var wall = Ui.New(shell, "화이트보드", "아이디어");
				Ui.Press(shell, "＋ 메모");
				Ui.One<TextBox>(shell, "내용").Text = "빠른 검색";
				Ui.One<ComboBox>(shell, "결정").SelectedValue = "채택";
				Ui.One<TextBox>(shell, "결정 사유").Text = "자주 씀";
				Ui.Press(shell, "적용");
				// 저장한 메모라야 작업으로 만들 수 있다
				Ui.One<ComboBox>(shell, "프로젝트 보드가 들어갈 문서").SelectedValue = view.Id.ToString();
				Ui.Press(shell, "작업 만들기");
				Assert.Equal(2, Json.Items(Json.Parse(admin.Get(view.Id).Board)).Count);
				Assert.True(admin.Get(wall.Id).Board.Contains("빠른 검색"));

				shell.Open("space:" + shell.Index.Root(view.Id).Id);
				var data = Ui.New(shell, "데이터베이스", "이슈");
				Ui.Press(shell, "＋ 행");
				Ui.One<TextBox>(shell, "이름").Text = "로그인 오류";
				Assert.True(data.Flush());
				Assert.True(admin.Get(data.Id).Board.Contains("로그인 오류"));
				Assert.Equal(1, admin.Find("로그인 오류").Count);

				// 다른 창이 만든 작업이 열려 있던 문서에도 보인다
				shell.Open("page:" + view.Id);
				var again = Ui.Page(shell);
				again.Poll();
				Ui.Lay(shell);
				Assert.True(Ui.Says(shell, "빠른 검색"));
			});
		}

		[Test]
		public void TwoWindowsEditTheSamePage()
		{
			var admin = Actor.Admin();
			long team = admin.Write(() => Pages.CreateSpace("함께 쓰는 팀")).Id, id = admin.Page(team, "함께");
			admin.Put(id, "함께", "<p>하나</p><p>둘</p><p>셋</p>");
			var other = Actor.Member(admin, "editor", team, Role.EDITOR);
			With(shell =>
			{
				var second = Ui.SignIn(other.LoginId, "pass1234");
				shell.Open("page:" + id);
				second.Open("page:" + id);
				PageView mine = Ui.Page(shell), theirs = Ui.Page(second);
				Ui.Caret(mine, 0);
				Ui.Caret(theirs, 2);
				for (int i = 0; i < 5; i++)
				{
					Ui.Type(mine, "a");
					Ui.Type(theirs, "b");
					if (i % 2 == 0) Assert.True(mine.Flush());
					Assert.True(theirs.Flush());
					mine.Poll();
					theirs.Poll();
				}
				Assert.True(mine.Flush() && theirs.Flush());
				mine.Poll();
				theirs.Poll();
				const string both = "<p>하나aaaaa</p><p>둘</p><p>셋bbbbb</p>";
				Assert.Equal(both, admin.Get(id).Content);
				Assert.Equal(both, mine.Editor.Html);
				Assert.Equal(both, theirs.Editor.Html);
			});
		}

		[Test]
		public void ReopeningShowsTheSameWork()
		{
			long id = 0;
			With(shell =>
			{
				NewTeam(shell, "다시 여는 팀");
				var view = Ui.New(shell, "페이지", "남는 문서");
				id = view.Id;
				Ui.Caret(view, 0);
				Ui.Type(view, "저장 단추를 누르지 않고 닫는다");
			});
			Work.Close();
			Work.Open(Paths.Database);
			With(shell =>
			{
				Assert.Equal("page:" + id, shell.CurrentKey, "열어 둔 탭으로 돌아온다");
				Assert.Equal("<p>저장 단추를 누르지 않고 닫는다</p>", Ui.Page(shell).Editor.Html);
				Assert.Equal(Reason.Auto, Actor.Admin().History(id).Single().Reason);
			});
		}
	}

	/// <summary>창 없는 자식 프로세스로 확인하는 것</summary>
	class ProcessTests
	{
		public const string Child = "save-until-killed";

		static Process Start(string data, string arguments)
		{
			var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, arguments) { UseShellExecute = false, CreateNoWindow = true };
			info.EnvironmentVariables["DIMDESK_DATA"] = data;
			return Process.Start(info);
		}

		/// <summary>다른 데이터 폴더를 잠깐 연다</summary>
		static void In(string data, Action job)
		{
			string before = Paths.Data;
			Work.Close();
			Environment.SetEnvironmentVariable("DIMDESK_DATA", data);
			try
			{
				Work.Open(Paths.Database);
				job();
			}
			finally
			{
				Work.Close();
				Environment.SetEnvironmentVariable("DIMDESK_DATA", before);
				Work.Open(Paths.Database);
			}
		}

		[Test]
		public void WrongFirstLoginStillAllowsRestore()
		{
			Dialogs.Quiet = true;
			var admin = Actor.Admin();
			admin.Write(() => Users.Create("moved", "옮긴 사람", "pass1234"));
			string zip = Path.Combine(Paths.Backups, admin.As(() => Backups.Create(false)).Name);
			Func<Login, string, string, bool> enter = (login, id, password) =>
			{
				Ui.One<TextBox>(login, "아이디").Text = id;
				Ui.One<PasswordBox>(login, "비밀번호").Password = password;
				Ui.Press(login, "로그인");
				return login.Result != null;
			};
			In(Path.Combine(Paths.Data, "moved"), () =>
			{
				var login = new Login();
				foreach (var pair in new[] { new[] { "moved", "pass1234" }, new[] { "admin", "pass1234" }, new[] { "moved", "root" } })
				{
					Assert.False(enter(login, pair[0], pair[1]));
					Assert.True(Ui.Says(login, "아이디 또는 비밀번호가 다릅니다."));
				}
				Assert.Equal(0, Work.Read(() => Work.Db.Scalar<long>("select count(*) from app_user")));
				Dialogs.Expect("백업에서 복구", new[] { zip });
				Dialogs.Expect("복구했습니다");
				Ui.Press(login, "백업에서 복구...");
				Dialogs.Done();
				Assert.True(enter(login, "moved", "pass1234"));
			});
			// 복구하지 않으면 첫 계정으로 들어간다
			In(Path.Combine(Paths.Data, "fresh"), () =>
			{
				var login = new Login();
				Assert.False(enter(login, "admin", "틀림"));
				Assert.True(enter(login, "admin", "root"));
			});
		}

		/// <summary>자식 프로세스가 하는 일. 저장이 끝날 때마다 번호를 적고 꺼질 때까지 되풀이한다</summary>
		public static int SaveForever()
		{
			Work.Open(Paths.Database);
			Work.Write(() => Users.Prepare("root"));
			var shell = Ui.SignIn("admin", "root");
			var view = Ui.New(shell, "페이지", "강제 종료");
			for (int i = 1; ; i++)
			{
				view.Editor.Insert("<p>줄 " + i + ".</p>", false);
				if (i % 3 == 0) view.SaveNow();
				else if (!view.Flush()) return 1;
				File.AppendAllText(Path.Combine(Paths.Data, "saved.txt"), i + "\n");
			}
		}

		[Test]
		public void KillingTheProgramLosesNothingSaved()
		{
			for (int round = 0; round < 3; round++)
			{
				string data = Path.Combine(Paths.Data, "killed" + round), log = Path.Combine(data, "saved.txt");
				Directory.CreateDirectory(data);
				using (var child = Start(data, "--self-test " + Child))
				{
					try
					{
						Ui.Wait(() => child.HasExited || File.Exists(log) && new FileInfo(log).Length > 30 + round * 7, "자식 프로세스의 저장");
						Assert.False(child.HasExited, "자식 프로세스가 먼저 끝났습니다");
					}
					finally { if (!child.HasExited) child.Kill(); }
					child.WaitForExit();
				}
				// 마지막 줄은 적다가 끊겼을 수 있다
				string text = File.ReadAllText(log);
				int saved = text.Substring(0, text.LastIndexOf('\n')).Split('\n').Select(int.Parse).Last();
				In(data, () =>
				{
					Assert.Equal("ok", Work.Read(() => Work.Db.Scalar<string>("pragma integrity_check")));
					var admin = Actor.Admin();
					var page = admin.Find("강제 종료").Single();
					string content = admin.Get(page.Id).Content;
					for (int i = 1; i <= saved; i++) Assert.True(content.Contains("<p>줄 " + i + ".</p>"), "사라진 줄 " + i + " / " + saved);
					Assert.True(admin.History(page.Id).Count >= saved / 3, "사라진 버전");
				});
			}
		}

		[Test]
		public void RestoreOptionFillsAnEmptyFolder()
		{
			var admin = Actor.Admin();
			long id = admin.Page(admin.Home(), "옮길 문서");
			admin.Put(id, "옮길 문서", "<p>그대로</p>");
			string backup = Path.Combine(Paths.Backups, admin.As(() => Admin.Backup()).Name), data = Path.Combine(Paths.Data, "restored");
			foreach (int code in new[] { 0, 1 })
			{
				// 두 번째는 빈 DB 가 아니라서 거절한다
				using (var child = Start(data, "--restore \"" + backup + "\""))
				{
					if (!child.WaitForExit(60000))
					{
						child.Kill();
						throw new TestFailed("복구가 끝나지 않습니다");
					}
					Assert.Equal(code, child.ExitCode);
				}
			}
			In(data, () => Assert.Equal("<p>그대로</p>", Actor.Admin().Get(id).Content));
		}
	}
}
