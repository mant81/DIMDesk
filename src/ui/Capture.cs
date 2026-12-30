using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DIMDesk
{
	/// <summary>--capture 폴더. 예시 자료로 모든 화면을 그려 PNG 로 저장한다. 창은 만들기만 하고 띄우지 않는다</summary>
	static class Capture
	{
		const double Width = 1440, Height = 900;
		static readonly List<string> failed = new List<string>();
		static string folder;

		/// <summary>그리지 못한 화면이 있으면 1. 이유는 errors.txt 에 쓴다</summary>
		public static int Run(string to)
		{
			folder = Path.GetFullPath(to);
			Directory.CreateDirectory(folder);
			string root = Paths.Data, data = Path.Combine(root, "capture-" + Guid.NewGuid().ToString("N"));
			Environment.SetEnvironmentVariable("DIMDESK_DATA", data);
			try
			{
				Program.MakeApp();
				Work.Open(Paths.Database);
				Try("login", () => Save("login", new Login(), 380, 1));
				var session = Sample.Make();
				var shell = new Shell(session, false);
				try { Shoot(shell); }
				finally { shell.Close(); }
			}
			finally
			{
				Work.Close();
				Environment.SetEnvironmentVariable("DIMDESK_DATA", root);
				try { Directory.Delete(data, true); }
				// 백신이 잠깐 잡고 있을 수 있다
				catch (IOException) { }
				catch (UnauthorizedAccessException) { }
			}
			string errors = Path.Combine(folder, "errors.txt");
			File.Delete(errors);
			if (failed.Count > 0) File.WriteAllText(errors, string.Join("\r\n\r\n", failed), Encoding.UTF8);
			return failed.Count > 0 ? 1 : 0;
		}

		static void Shoot(Shell shell)
		{
			foreach (string name in View.Names.OrderBy(n => n, StringComparer.Ordinal))
			{
				foreach (var key in Sample.Keys(name))
				{
					string file = name + key.Value;
					Try(file, () =>
					{
						shell.Open(key.Key);
						if (shell.CurrentKey != key.Key.Split('?')[0]) throw new InvalidOperationException("열린 탭은 " + shell.CurrentKey);
						Save(file, shell, 0, 1);
					});
				}
			}
			foreach (string command in new[] { "comments", "share", "template" })
			{
				Try("panel-" + command, () =>
				{
					shell.Open("page:" + Sample.Plan);
					shell.ClosePanel();
					shell.Run(command);
					if (shell.PanelTitle == null) throw new InvalidOperationException("패널이 열리지 않았습니다.");
					Save("panel-" + command, shell, 0, 1);
				});
			}
			shell.ClosePanel();
			Try("narrow", () =>
			{
				shell.Run("comments");
				Png((FrameworkElement)shell.Content, 860, 600, 1, Path.Combine(folder, "narrow.png"));
				shell.ClosePanel();
			});
			Try("panel-space", () =>
			{
				shell.Open("space:" + Sample.Team);
				shell.Run("share");
				Save("panel-space", shell, 0, 1);
				shell.Open("page:" + Sample.Plan);
			});
			Try("scale-200", () => Save("scale-200", shell, 0, 2));

			var page = shell.Index.Find(Sample.Plan);
			var space = shell.Index.Find(Sample.Team);
			Try("menu-page", () => Save("menu-page", shell.Actions.Menu(page), 0, 1));
			Try("menu-space", () => Save("menu-space", shell.Actions.Menu(space), 0, 1));
			foreach (var top in shell.Menus)
			{
				string file = "menu-" + Regex.Match((string)top.Header, @"^[^(]+").Value;
				Try(file, () =>
				{
					top.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, top));
					var list = new ContextMenu();
					foreach (var item in top.Items.Cast<object>().ToList())
					{
						top.Items.Remove(item);
						list.Items.Add(item);
					}
					Save(file, list, 0, 1);
					foreach (var item in list.Items.Cast<object>().ToList())
					{
						list.Items.Remove(item);
						top.Items.Add(item);
					}
				});
			}
			Try("dialog-confirm", () => Save("dialog-confirm", Dialogs.ConfirmWindow(null, "설계 문서를 하위 문서와 함께 보관할까요?\n목록과 검색에서 빠지고 고칠 수 없습니다. 보관함에서 되돌릴 수 있습니다."), 440, 1));
			Try("dialog-form", () =>
			{
				Action<object> fill;
				var fields = new[]
				{
					new Field("이름", "김민지"), new Field("비밀번호") { Secret = true }, new Field("역할", "EDITOR") { Choices = new List<KeyValuePair<string, string>> { Theme.Option("VIEWER", "뷰어"), Theme.Option("EDITOR", "편집자") } },
					new Field("설명") { Multi = true, Hint = "여러 줄을 쓸 수 있습니다" }, new Field("사용", "true") { Check = true }
				};
				Save("dialog-form", Dialogs.FormWindow(null, "사용자", "저장", "비워 두면 비밀번호를 바꾸지 않습니다.", null, fields, out fill), 520, 1);
			});
			Try("dialog-pick", () =>
			{
				Func<Page> read;
				Action<object> fill;
				Save("dialog-pick", Dialogs.PickWindow(shell, "페이지 이동", "이동", shell.Index.Holders, null, to => shell.Actions.MoveNote(page, to), out read, out fill), 560, 1);
			});
		}

		static void Try(string name, Action job)
		{
			// 한 화면이 실패해도 나머지는 그린다
			try { job(); }
			catch (Exception e) { failed.Add(name + "\r\n" + e); }
		}

		static void Save(string name, Window window, double width, double scale)
		{
			// 대화 상자는 높이가 내용에 맞는다
			Save(name, (FrameworkElement)window.Content, width == 0 ? Width : width, width == 0 ? Height : double.NaN, scale);
		}

		static void Save(string name, ContextMenu menu, double width, double scale) { Save(name, menu, double.NaN, double.NaN, scale); }

		static void Save(string name, FrameworkElement content, double width, double height, double scale)
		{
			Png(content, width, height, scale, Path.Combine(folder, name + ".png"));
		}

		/// <summary>창에 붙지 않은 요소를 배치한다. NaN 이면 내용에 맞춘다. 창이 없으면 오지 않는 Loaded 는 화면에 대신 보낸다</summary>
		public static Size Settle(FrameworkElement content, double width, double height)
		{
			var size = Arrange(content, width, height);
			foreach (var view in Below<UserControl>(content).ToList())
			{
				if (view.Tag == Settled) continue;
				view.Tag = Settled;
				view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
			}
			Pump();
			return Arrange(content, width, height);
		}

		static readonly object Settled = new object();

		static Size Arrange(FrameworkElement content, double width, double height)
		{
			content.Measure(new Size(double.IsNaN(width) ? double.PositiveInfinity : width, double.IsNaN(height) ? double.PositiveInfinity : height));
			var size = new Size(double.IsNaN(width) ? content.DesiredSize.Width : width, double.IsNaN(height) ? content.DesiredSize.Height : height);
			content.Arrange(new Rect(size));
			content.UpdateLayout();
			return size;
		}

		static IEnumerable<T> Below<T>(DependencyObject root) where T : DependencyObject
		{
			for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
			{
				var child = VisualTreeHelper.GetChild(root, i);
				if (child is T) yield return (T)child;
				foreach (var inner in Below<T>(child)) yield return inner;
			}
		}

		/// <summary>밀린 일을 모두 한다</summary>
		public static void Pump()
		{
			var frame = new DispatcherFrame();
			Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
			Dispatcher.PushFrame(frame);
		}

		/// <summary>창을 띄우지 않고 그려 저장한다. scale 은 화면 배율이다</summary>
		public static void Png(FrameworkElement content, double width, double height, double scale, string file)
		{
			// 배율에 맞춰 글자 폭을 다시 잰다
			VisualTreeHelper.SetRootDpi(content, new DpiScale(scale, scale));
			var size = Settle(content, width, height);
			var image = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
			var back = new DrawingVisual();
			using (var draw = back.RenderOpen()) draw.DrawRectangle(Theme.Panel, null, new Rect(size));
			image.Render(back);
			image.Render(content);
			var png = new PngBitmapEncoder();
			png.Frames.Add(BitmapFrame.Create(image));
			using (var stream = File.Create(file)) png.Save(stream);
		}
	}

	/// <summary>화면 그리기에 쓰는 예시 자료</summary>
	static class Sample
	{
		public static long Team, Plan;
		static long live, board, data, link, folder, blog, person;

		static object Item(params object[] pairs)
		{
			var item = new Dictionary<string, object>();
			for (int i = 0; i < pairs.Length; i += 2) item[(string)pairs[i]] = pairs[i + 1] is int ? (long)(int)pairs[i + 1] : pairs[i + 1];
			return item;
		}

		static List<object> List(params object[] items) { return items.ToList(); }

		static long Add(long parent, string title, string kind, string content, object value)
		{
			var page = Pages.Create(parent, title, kind);
			Pages.SaveDraft(page.Id, title, content, value, page.Revision);
			Versions.Save(page.Id, Reason.Save, null);
			return page.Id;
		}

		/// <summary>빈 DB 를 채우고 관리자로 로그인한다</summary>
		public static Session Make()
		{
			Work.Write(() => Users.Prepare(Users.FirstPassword));
			var admin = Session.Login(Users.FirstLogin, Users.FirstPassword);
			admin.Write(() =>
			{
				var minji = Users.Create("minji", "김민지", "pass1234");
				var doyun = Users.Create("doyun", "이도윤", "pass1234");
				person = minji.Id;
				Team = Pages.CreateSpace("개발팀").Id;
				Members.Set(Team, minji.Id, Role.EDITOR);
				Members.Set(Team, doyun.Id, Role.VIEWER);
				long home = Pages.Tree().First(p => p.Space && p.OwnerId != null).Id;
				Add(home, "읽을거리", "페이지", "<p>이번 달에 읽을 글을 모읍니다.</p>", null);

				Plan = Add(Team, "설계", "페이지", "<div data-macro=\"toc\"></div><h2>목표</h2><p>문서를 <b>한곳</b>에 모으고 <i>빠르게</i> 찾습니다. <a href=\"https://example.com/\">참고</a></p>"
					+ "<h2>할 일</h2><ul class=\"check\"><li data-done=\"1\">요구사항 정리 @관리자</li><li>화면 확인 @관리자 2027-01-05</li></ul>"
					+ "<h2>일정</h2><table><tbody><tr><th>단계</th><th>담당</th><th>기한</th></tr><tr><td>기반</td><td>김민지</td><td>2027-01-05</td></tr><tr><td>화면</td><td>이도윤</td><td>2027-01-12</td></tr></tbody></table><pre>build.ps1 -Test</pre>",
					List(Item("title", "트리 끌어 옮기기", "status", 0, "owner", "관리자", "date", "2027-01-05"), Item("title", "표 붙여넣기", "status", 1, "owner", "김민지", "date", ""), Item("title", "백업 확인", "status", 2, "owner", "", "date", "")));
				Pages.Label(Plan, new List<string> { "설계", "2027" });
				Pages.Favorite(Plan, true);
				Add(Plan, "API 명세", "페이지", "<p>주고받는 값을 적습니다.</p>", null);
				Add(Plan, "테스트 계획", "페이지", "<p>확인할 것을 적습니다.</p>", null);
				live = Add(Team, "주간 회의", "라이브 문서", "<h2>안건</h2><ul><li>진행 상황</li><li>다음 주 계획</li></ul>", null);
				board = Add(Team, "아이디어 모음", "화이트보드", "", Item("type", "whiteboard", "notes", List(
					Item("id", "n1", "text", "검색을 빠르게", "x", 40, "y", 30, "tone", "sand", "effect", "높음", "effort", "작음", "decision", "채택", "reason", "가장 자주 쓰는 기능"),
					Item("id", "n2", "text", "표에서 바로 합계", "x", 260, "y", 80, "tone", "sand", "effect", "높음", "effort", "큼"),
					Item("id", "n3", "text", "새 아이콘", "x", 120, "y", 210, "tone", "sand"))));
				data = Add(Team, "이슈 목록", "데이터베이스", "", Item("type", "database",
					"columns", List(Item("id", "name", "name", "이름", "type", "text"), Item("id", "status", "name", "상태", "type", "select", "options", List("할 일", "진행 중", "완료")), Item("id", "due", "name", "기한", "type", "date"), Item("id", "done", "name", "확인", "type", "check")),
					"rows", List(Item("id", "r1", "values", Item("name", "로그인 오류", "status", "진행 중", "due", "2027-01-05", "done", false)), Item("id", "r2", "values", Item("name", "글자 잘림", "status", "완료", "due", "", "done", true)))));
				link = Add(Team, "참고 사이트", "스마트 링크", "", Item("type", "link", "url", "https://example.com/", "name", "예시"));
				folder = Add(Team, "자료실", "폴더", "", null);
				Add(folder, "양식", "페이지", "<p>자주 쓰는 양식</p>", null);
				blog = Add(Team, "첫 배포", "블로그", "<p>새 버전을 배포했습니다.</p>", null);

				long old = Add(Team, "지난 회의", "페이지", "<p>지난 회의록</p>", null);
				Pages.MoveToTrash(old);
				long done = Add(Team, "2025년 계획", "페이지", "<p>끝난 계획</p>", null);
				Pages.Archive(done, true);
				Files.Upload(Plan, "화면 정의서.txt", new MemoryStream(Encoding.UTF8.GetBytes("화면 정의서")));
				var draft = Pages.Get(live);
				Pages.SaveDraft(live, draft.Title, draft.Content + "<p>아직 저장하지 않은 줄</p>", null, draft.Revision);
			});
			var other = Session.Login("minji", "pass1234");
			other.Write(() =>
			{
				Comments.Add(Plan, null, "일정을 한 주 늦추면 어떨까요?", "문서를 한곳에 모으고", new List<long> { admin.User.Id });
				var page = Pages.Get(Plan);
				Pages.SaveDraft(Plan, page.Title, page.Content + "<p>김민지가 고친 줄</p>", page.Board == null ? null : Json.Parse(page.Board), page.Revision);
				Versions.Save(Plan, Reason.Save, "의견 반영");
			});
			return admin;
		}

		/// <summary>화면 이름마다 열 탭과 파일 이름에 붙일 글자</summary>
		public static Dictionary<string, string> Keys(string view)
		{
			switch (view)
			{
				case "page": return new Dictionary<string, string> { { "page:" + Plan, "" }, { "page:" + live, "-live" }, { "page:" + board, "-whiteboard" }, { "page:" + data, "-database" }, { "page:" + link, "-link" }, { "page:" + folder, "-folder" }, { "page:" + blog, "-blog" } };
				case "history": return new Dictionary<string, string> { { "history:" + Plan, "" } };
				case "space": case "manage": return new Dictionary<string, string> { { view + ":" + Team, "" } };
				case "person": return new Dictionary<string, string> { { "person:" + person, "" } };
				case "search": return new Dictionary<string, string> { { "search?q=" + Uri.EscapeDataString("설계"), "" } };
				default: return new Dictionary<string, string> { { view, "" } };
			}
		}
	}
}
