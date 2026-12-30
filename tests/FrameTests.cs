using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace DIMDesk
{
	/// <summary>주 창, 트리, 대화 상자. 창을 띄우지 않고 명령을 직접 부른다</summary>
	class FrameTests
	{
		static void Throws(Action job)
		{
			try { job(); }
			catch (InvalidOperationException) { return; }
			throw new TestFailed("예외가 나야 합니다");
		}

		static Session Admin() { return Session.Login("admin", "root"); }

		static void With(Action<Shell> job)
		{
			Dialogs.Quiet = true;
			var shell = new Shell(Admin(), false);
			try
			{
				Capture.Settle((FrameworkElement)shell.Content, 1400, 900);
				job(shell);
				Dialogs.Done();
			}
			finally { shell.Close(); }
			Assert.False(Shell.All.Contains(shell), "닫힌 창이 목록에 남음");
			Assert.False(shell.IsVisible);
		}

		static long New(Shell shell, long parent, string title, string kind = "페이지")
		{
			long id = shell.Session.Write(() => { var p = Pages.Create(parent, title, kind); return p.Id; });
			shell.RefreshTree();
			return id;
		}

		static List<string> Below(Shell shell, long parent) { return shell.Index.Children(parent).Select(p => p.Title).ToList(); }

		[Test]
		public void LoginChecks()
		{
			Assert.Fails(401, () => Session.Login("admin", "x"));
			Assert.Fails(401, () => Session.Login("none", "root"));
			var admin = Admin();
			var user = admin.Write(() => Users.Create("stopped", "중지", "pass1234"));
			Session.Login("stopped", "pass1234");
			admin.Write(() => Users.Update(user.Id, null, false, null));
			Assert.Fails(401, () => Session.Login("stopped", "pass1234"));
		}

		[Test]
		public void UnplannedDialogsThrow()
		{
			With(shell =>
			{
				Throws(() => Dialogs.Confirm(shell, "정말?"));
				Throws(() => Dialogs.Message(shell, "안내"));
				Throws(() => Dialogs.Popup(new ContextMenu(), null));
				Throws(() => Dialogs.SaveFile(shell, "저장", "a", ""));
				Throws(() => Dialogs.Start("https://example.com/"));
				Dialogs.Expect("다른 문구", true);
				Throws(() => Dialogs.Confirm(shell, "정말?"));
				Throws(() => Dialogs.Done());
				Dialogs.Expect("정말", true); Assert.True(Dialogs.Confirm(shell, "정말?"));
				Dialogs.Expect("정말", false); Assert.False(Dialogs.Confirm(shell, "정말?"));
				Dialogs.Expect("이름", "가 "); Assert.Equal("가", Dialogs.Prompt(shell, "이름", "이름", "나"));
				Dialogs.Expect("이름", null); Assert.Equal(null, Dialogs.Prompt(shell, "이름", "이름", "나"));
				Dialogs.Expect("직접", (Action<Window>)(w => Dialogs.Finish(w, true)));
				Assert.True(Dialogs.Show(new Window { Title = "직접" }));
			});
		}

		[Test]
		public void TabsOpenSwitchAndClose()
		{
			With(shell =>
			{
				long a = New(shell, shell.Index.Mine.Id, "탭가"), b = New(shell, shell.Index.Mine.Id, "탭나");
				Assert.Equal("home", shell.CurrentKey);
				shell.Open("page:" + a); shell.Open("page:" + b); shell.Open("page:" + a + "?comment=3");
				Assert.Equal("page:" + a, shell.CurrentKey);
				Assert.Equal("댓글", shell.PanelTitle, "? 뒤에 적은 댓글이 열린다");
				Assert.Equal(new List<long> { a, b }, shell.Recent.Take(2).ToList());
				// 다른 창이 문서를 지운 뒤에 고쳤다
				Ui.Page(shell).Editor.Insert("<p>쓰던 글</p>", false);
				Actor.Admin().Write(() => Pages.MoveToTrash(a));
				Dialogs.Expect("없습니다"); Dialogs.Expect("이 PC 에 따로 남겼습니다"); shell.Open("home");
				Assert.Equal("home", shell.CurrentKey, "저장하지 못해도 탭에 갇히지 않는다");
				DateTime kept;
				Assert.True(Unsaved.Load(shell.Session.User.Id, a, out kept).Content.Contains("쓰던 글"), "쓰던 글은 이 PC 에 남는다");
				Actor.Admin().Write(() => Trash.Restore(a, null, null));
				shell.Open("page:" + a);
				shell.CloseTab("page:" + a);
				Assert.True(Unsaved.Load(shell.Session.User.Id, a, out kept) == null, "저장한 뒤에는 지운다");
				Assert.Equal("<p>쓰던 글</p>", Actor.Admin().Get(a).Content);
				Assert.NotEqual("page:" + a, shell.CurrentKey);
				Dialogs.Expect("화면이 없습니다"); shell.Open("nothing");
				Dialogs.Expect("없습니다"); shell.Open("page:99999");
				shell.Open("space:" + shell.Index.Mine.Id);
				Assert.Equal("home", shell.CurrentKey);
				shell.CloseTab("page:" + b); shell.CloseTab("home");
				Assert.Equal("home", shell.CurrentKey, "마지막 탭을 닫으면 홈");
				shell.OpenLink("/pages/" + b); Assert.Equal("page:" + b, shell.CurrentKey);
				shell.OpenLink("javascript:x"); shell.OpenLink("file:///c:/windows");
				Dialogs.Expect("https://example.com/"); shell.OpenLink("https://example.com/");
			});
		}

		[Test]
		public void PanelAndCommandsFollowTheTab()
		{
			With(shell =>
			{
				long a = New(shell, shell.Index.Mine.Id, "패널");
				shell.Open("page:" + a);
				shell.Run("comments"); Assert.Equal("댓글", shell.PanelTitle);
				shell.Open("home"); Assert.Equal(null, shell.PanelTitle);
				shell.Run("comments"); Assert.Equal(null, shell.PanelTitle);
				shell.Open("page:" + a); Assert.Equal("댓글", shell.PanelTitle);
				shell.ClosePanel(); Assert.Equal(null, shell.PanelTitle);
				shell.Run("link"); Assert.Equal("/pages/" + a, Dialogs.Copied);
			});
		}

		[Test]
		public void TreeActions()
		{
			With(shell =>
			{
				Dialogs.Expect("팀스페이스 추가", new[] { "트리팀" });
				shell.Actions.NewSpace();
				long team = long.Parse(shell.CurrentKey.Split(':')[1]);
				long a = New(shell, team, "가"), b = New(shell, team, "나"), c = New(shell, team, "다");
				var act = shell.Actions;
				Func<long, Page> p = id => shell.Index.Find(id);
				act.Drop(p(c), p(a), "before"); Assert.Equal(new List<string> { "다", "가", "나" }, Below(shell, team));
				act.Drop(p(c), p(b), "after"); Assert.Equal(new List<string> { "가", "나", "다" }, Below(shell, team));
				act.Reorder(p(b), -1); Assert.Equal(new List<string> { "나", "가", "다" }, Below(shell, team));
				Dialogs.Expect("페이지 이동", a); act.Drop(p(b), p(a), "into");
				Assert.Equal(new List<string> { "나" }, Below(shell, a));
				Dialogs.Expect("현재 위치 또는 하위"); act.Drop(p(a), p(b), "into");
				Dialogs.Expect("메뉴 콘텐츠 추가", "폴더"); act.ChooseKind(null, p(a));
				Assert.Equal(2, Below(shell, a).Count);
				Dialogs.Expect("메뉴 다", "복사본 만들기"); Dialogs.Popup(act.Menu(p(c)), null);
				Assert.Equal(3, Below(shell, team).Count);
				shell.Open("page:" + b);
				act.ToTrash(p(a));
				Assert.Equal("space:" + team, shell.CurrentKey, "하위를 보고 있었으면 상위로");
				Assert.True(p(b) == null);
				Dialogs.Expect("이름 바꾸기", "새이름"); act.RenameSpace(p(team)); Assert.Equal("새이름", p(team).Title);
				Dialogs.Expect("보관할까요", true); act.Archive(p(c)); Assert.False(Below(shell, team).Contains("다"));
				Dialogs.Expect("휴지통으로 옮길까요", true); act.RemoveSpace(p(team)); Assert.True(p(team) == null);
			});
		}

		[Test]
		public void ViewStateIsRemembered()
		{
			Dialogs.Quiet = true;
			long id = 0;
			With(shell => { id = New(shell, shell.Index.Mine.Id, "기억"); shell.Open("page:" + id); shell.Run("comments"); Capture.Settle((FrameworkElement)shell.Content, 860, 600); shell.ShowTree(false); });
			var settings = Settings.Of(Admin().User.Id);
			Assert.Equal(290.0, settings.Get("leftWidth"), "좁은 창에서 줄어든 폭이 아니라 정한 폭을 기억한다");
			var again = new Shell(Admin(), true);
			try { Assert.Equal("page:" + id, again.CurrentKey); }
			finally { again.ShowTree(true); again.Close(); }
			Assert.True(File.Exists(Path.Combine(Paths.Data, "view-" + Admin().User.Id + ".json")));
			var user = Admin(); user.Write(() => Pages.MoveToTrash(id));
			again = new Shell(user, true);
			try { Assert.Equal("home", again.CurrentKey); } finally { again.Close(); }
		}

		[Test]
		public void RescueReachesEveryTab()
		{
			With(shell =>
			{
				long a = New(shell, shell.Index.Mine.Id, "구조1"), b = New(shell, shell.Index.Mine.Id, "구조2");
				var admin = Actor.Admin();
				shell.Open("page:" + a); var first = Ui.Page(shell);
				shell.Open("page:" + b); var second = Ui.Page(shell);
				first.Editor.Insert("<p>첫째 글</p>", false);
				second.Editor.Insert("<p>둘째 글</p>", false);
				// 하나를 저장하지 못해도 나머지는 남긴다
				admin.Write(() => Pages.MoveToTrash(a));
				shell.Rescue();
				Assert.Equal("<p>둘째 글</p>", admin.Get(b).Content);
				admin.Write(() => Trash.Restore(a, null, null));
				shell.Rescue();
				Assert.Equal("<p>첫째 글</p>", admin.Get(a).Content);
			});
		}

		/// <summary>DB 가 가득 찬 것처럼 만든다. 저장이 실패하면 그 연결을 버리므로 실패 한 번에만 듣는다</summary>
		static void Full()
		{
			Work.Use(() => Work.Db.Execute("vacuum"));
			Work.Read(() => Work.Db.Scalar<long>("pragma max_page_count=" + Work.Db.Scalar<long>("pragma page_count")));
		}

		[Test]
		public void FullDiskKeepsTheWindowAndTheText()
		{
			With(shell =>
			{
				long id = New(shell, shell.Index.Mine.Id, "가득"); string key = "page:" + id, text = "<p>" + new string('나', 60000) + "</p>";
				shell.Open(key); var view = Ui.Page(shell);
				view.Editor.Insert(text, false);
				Full(); Dialogs.Expect("저장하지 못했습니다"); shell.Open("home");
				Assert.Equal(key, shell.CurrentKey, "저장하지 못하면 탭에 남는다");
				Full(); Dialogs.Expect("저장하지 못했습니다"); Dialogs.Expect("그래도 닫을까요?", false); shell.CloseTab(key);
				Assert.Equal(key, shell.CurrentKey);
				Full(); Dialogs.Expect("저장하지 못했습니다"); Dialogs.Expect("그래도 닫을까요?", false); shell.Close();
				Dialogs.Done();
				Assert.True(Shell.All.Contains(shell), "닫지 않겠다고 했는데 닫혔습니다");
				Full(); Dialogs.Expect("다음 문서는 저장하지 못했습니다. 창을 닫기 전에 내용을 복사해 두세요.\n- 가득\n\n이유: 원인"); Program.Fail(new Exception("원인"));
				Assert.Equal(text, view.Editor.Html);
				Assert.Equal("", Actor.Admin().Get(id).Content ?? "");
			});
			// 자리가 생긴 뒤 닫으면 저장된다
			Assert.Equal(60007, Actor.Admin().Read(() => Pages.Tree()).Where(p => p.Title == "가득").Select(p => Actor.Admin().Get(p.Id).Content.Length).Single());
		}

		[Test]
		public void ErrorMessageNamesWhatWasNotSaved()
		{
			With(shell =>
			{
				var admin = Actor.Admin();
				long a = New(shell, shell.Index.Mine.Id, "보관됨"), b = New(shell, shell.Index.Mine.Id, "멀쩡함");
				shell.Open("page:" + a); var first = Ui.Page(shell);
				shell.Open("page:" + b); var second = Ui.Page(shell);
				first.Editor.Insert("<p>잃을 글</p>", false);
				second.Editor.Insert("<p>남을 글</p>", false);
				admin.Write(() => Pages.Archive(a, true));
				Dialogs.Expect("오류가 났습니다.\n\n다음 문서는 저장하지 못했습니다. 창을 닫기 전에 내용을 복사해 두세요.\n- 보관됨\n\n이유"); Program.Fail(new Exception("원인"));
				Assert.Equal("<p>남을 글</p>", admin.Get(b).Content);
				admin.Write(() => Pages.Archive(a, false));
				Dialogs.Expect("열려 있던 문서는 초안으로 저장했습니다"); Program.Fail(new Exception("원인"));
				Assert.Equal("<p>잃을 글</p>", admin.Get(a).Content);
			});
			// 열린 창이 없으면 문서 이야기를 하지 않는다
			Dialogs.Expect("오류가 났습니다.\n\n이유: 원인"); Program.Fail(new Exception("원인"));
			Dialogs.Done();
		}

		[Test]
		public void StoppedAccountIsSentToLogin()
		{
			Dialogs.Quiet = true;
			var admin = Admin();
			var user = admin.Write(() => Users.Create("gone", "나감", "pass1234"));
			var shell = new Shell(Session.Login("gone", "pass1234"), false);
			admin.Write(() => Users.Update(user.Id, null, false, null));
			Dialogs.Expect("사용할 수 없는 계정"); Dialogs.Expect("로그인", false);
			shell.RefreshTree();
			Dialogs.Done();
			Assert.False(Shell.All.Contains(shell));
		}

		[Test]
		public void BackgroundReportsToTheScreen()
		{
			With(shell =>
			{
				int result = 0; var told = new List<string>();
				shell.Session.Working += told.Add;
				shell.Session.Background("일하는 중", () => { System.Threading.Thread.Sleep(50); return shell.Session.Read(() => (int)Users.Current().Id); }, r => result = r);
				var end = DateTime.Now.AddSeconds(5);
				while (result == 0 && DateTime.Now < end) { Capture.Pump(); System.Threading.Thread.Sleep(10); }
				Assert.Equal((int)shell.Session.User.Id, result);
				Assert.Equal(new List<string> { "일하는 중", null }, told);
			});
		}
	}
}
