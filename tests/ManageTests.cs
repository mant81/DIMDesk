using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace DIMDesk
{
	/// <summary>이력, 문서 정리, 설정, 관리 화면. 창을 띄우지 않고 단추를 직접 누른다</summary>
	class ManageTests
	{
		static void With(string loginId, string password, Action<Shell> job)
		{
			Dialogs.Quiet = true;
			var shell = new Shell(Session.Login(loginId, password), false);
			try
			{
				job(shell);
				Dialogs.Done();
			}
			finally { shell.Close(); }
		}

		static void With(Action<Shell> job) { With("admin", "root", job); }

		static IEnumerable<object> Below(object root)
		{
			yield return root;
			var element = root as DependencyObject;
			if (element == null) yield break;
			foreach (object child in LogicalTreeHelper.GetChildren(element)) foreach (object inner in Below(child)) yield return inner;
		}

		static List<T> All<T>(Shell shell, string name) where T : DependencyObject
		{
			return Below(shell.Content).OfType<T>().Where(c => AutomationProperties.GetName(c) == name).ToList();
		}

		static T One<T>(Shell shell, string name) where T : DependencyObject
		{
			var found = All<T>(shell, name);
			Assert.Equal(1, found.Count, name);
			return found[0];
		}

		static bool Shown(Shell shell, string text) { return Below(shell.Content).OfType<TextBlock>().Any(t => t.Text.Contains(text)); }

		static void Press(Shell shell, string name) { Dialogs.Click(One<Button>(shell, name)); }

		static void Tick(Shell shell, string name, bool on)
		{
			var box = One<CheckBox>(shell, name);
			box.IsChecked = on;
			box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
		}

		/// <summary>뒤에서 하는 일이 끝날 때까지 기다린다</summary>
		static void Wait(Func<bool> done)
		{
			var end = DateTime.Now.AddSeconds(20);
			while (!done())
			{
				Assert.True(DateTime.Now < end, "끝나지 않는 일");
				Capture.Pump();
				System.Threading.Thread.Sleep(10);
			}
		}

		static long Space(string name) { return Actor.Admin().Write(() => Pages.CreateSpace(name)).Id; }

		/// <summary>한 줄을 가진 공통 단추 가운데 이 글자가 든 줄의 것</summary>
		static Button InLine(Shell shell, string text, string name)
		{
			var line = Below(shell.Content).OfType<Border>().Last(b => b.Child is DockPanel && Below(b).OfType<TextBlock>().Any(t => t.Text.Contains(text)) && Below(b).OfType<Button>().Any(x => AutomationProperties.GetName(x) == name));
			return Below(line).OfType<Button>().First(x => AutomationProperties.GetName(x) == name);
		}

		[Test]
		public void HistoryShowsComparesRestoresAndErases()
		{
			var admin = Actor.Admin();
			long id = admin.Page(Space("이력팀"), "이력 문서");
			admin.Put(id, "이력 문서", "<p>같은 줄</p><p>처음</p>", "[{\"title\":\"일\",\"status\":1,\"owner\":\"\",\"date\":\"\"}]");
			var file = admin.Upload(id, "a.txt", "첨부 내용");
			admin.Save(id, "첫 저장");
			admin.Put(id, "바뀐 제목", "<p>같은 줄</p><p>다음</p>");
			admin.Save(id);
			admin.Put(id, "바뀐 제목", "<p>같은 줄</p><p>셋째</p>");
			admin.Save(id);
			With(shell =>
			{
				string key = "history:" + id;
				shell.Open(key);
				Assert.Equal(key, shell.CurrentKey);
				var list = One<ListBox>(shell, "저장 이력");
				Assert.Equal(3, list.Items.Count);
				Assert.Equal(0, list.SelectedIndex);
				Assert.Equal(0, All<Button>(shell, "이 버전 삭제").Count, "최신 버전은 지울 수 없다");

				shell.Open(key + "?v=1");
				Assert.Equal(2, list.SelectedIndex);
				Assert.True(Shown(shell, "진행 중") && Shown(shell, "첫 저장"));
				string saved = Path.Combine(Paths.Data, "saved.txt");
				Dialogs.Expect("첨부 저장", saved);
				Dialogs.Click(InLine(shell, "a.txt", "저장..."));
				Assert.Equal("첨부 내용", File.ReadAllText(saved));

				shell.Open(key + "?from=1&to=2");
				Assert.True(Shown(shell, "변경: 제목, 본문, 보드"));
				One<ComboBox>(shell, "비교할 이전 버전").SelectedValue = "3";
				Dialogs.Expect("같은 버전을 선택했습니다.");
				Press(shell, "비교");
				One<ComboBox>(shell, "비교할 이전 버전").SelectedValue = "2";
				Press(shell, "비교");
				Assert.True(Below(shell.Content).OfType<TextBlock>().Any(t => t.Text == "변경: 본문"));

				list.SelectedIndex = 1;
				Dialogs.Expect("v2 버전을 삭제할까요?", false);
				Press(shell, "이 버전 삭제");
				Assert.Equal(3, list.Items.Count);
				Dialogs.Expect("v2 버전을 삭제할까요?", true);
				Press(shell, "이 버전 삭제");
				Assert.Equal(new List<int> { 3, 1 }, admin.History(id).Select(v => v.VersionNo).ToList());
				Assert.Equal(2, list.Items.Count);

				shell.Open(key + "?v=1");
				Dialogs.Expect("v1(으)로 복원할까요?", true);
				Press(shell, "이 버전으로 복원");
				Assert.Equal("page:" + id, shell.CurrentKey);
				Assert.Equal("이력 문서", admin.Get(id).Title);
				shell.Open(key);
				Assert.True(Shown(shell, "복원 (v1)"));
				Dialogs.Expect("버전이 없습니다.");
				shell.Open(key + "?v=99");
			});
		}

		[Test]
		public void HistoryFillsMacrosPicturesAndMarks()
		{
			var admin = Actor.Admin();
			long space = Space("매크로팀"), other = admin.Page(space, "삽입할 문서"), hidden = admin.Page(admin.Home(), "숨은 문서"), id = admin.Page(space, "매크로 문서");
			// 뷰어는 저장한 버전의 제목만 본다
			admin.Save(admin.Page(id, "하위 하나"));
			admin.Put(other, "삽입할 문서", "<p>안쪽 글</p>");
			admin.Save(other);
			var png = admin.Write(() => Files.Upload(id, "점.png", new MemoryStream(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="))));
			string macros = "<div data-macro=\"toc\"></div><h2>첫 제목</h2><div data-macro=\"children\"></div><div data-macro=\"include\" data-page=\"" + other + "\"></div><div data-macro=\"include\" data-page=\"" + hidden + "\"></div><p><img src=\"/api/files/" + png.Id + "\"></p>";
			string table = "<table data-number=\"1\"><tbody><tr><td>가</td></tr><tr><td>나</td></tr></tbody></table>";
			admin.Put(id, "매크로 문서", macros + "<ul class=\"check\"><li data-done=\"0\">할 일</li><li>그대로</li></ul>" + table);
			admin.Save(id);
			admin.Put(id, "매크로 문서", macros + "<ul class=\"check\"><li data-done=\"1\">할 일</li><li>그대로</li></ul>" + table.Replace("<tr><td>나", "<tr><td>끼움</td></tr><tr><td>나"));
			admin.Save(id);
			var viewer = Actor.Member(admin, "macro", space, Role.VIEWER);
			With(viewer.LoginId, "pass1234", shell =>
			{
				shell.Open("history:" + id);
				Assert.True(Shown(shell, "첫 제목"), "목차");
				One<Button>(shell, "하위 하나");
				One<Button>(shell, "삽입할 문서");
				Assert.True(Shown(shell, "볼 권한이 없습니다"));
				Assert.True(Below(shell.Content).OfType<Run>().Any(r => r.Text == "안쪽 글"));
				Assert.Equal(1, Below(shell.Content).OfType<Image>().Count(i => i.Source is System.Windows.Media.Imaging.BitmapImage));

				shell.Open("history:" + id + "?from=1&to=2");
				Func<TextElement, string> text = e => new TextRange(e.ContentStart, e.ContentEnd).Text.Trim();
				var marked = Below(shell.Content).OfType<TextElement>().Where(e => (e is Block || e is ListItem || e is TableCell) && e.Background == Theme.Yellow).ToList();
				Assert.Equal(3, marked.Count, string.Join(" | ", marked.Select(text)));
				Assert.True(marked.Take(2).All(m => text(m).Contains("할 일")) && text(marked[2]).Contains("끼움"), "행 번호가 밀린 줄은 칠하지 않는다");
			});
		}

		[Test]
		public void ReadersCannotRestoreOrClean()
		{
			var admin = Actor.Admin();
			long space = Space("읽기팀"), id = admin.Page(space, "읽는 문서");
			admin.Save(id);
			var viewer = Actor.Member(admin, "viewer", space, Role.VIEWER);
			With(viewer.LoginId, "pass1234", shell =>
			{
				shell.Open("history:" + id);
				Assert.Equal(0, All<Button>(shell, "이 버전으로 복원").Count);
				shell.Open("manage:" + space);
				Assert.False(One<ListBox>(shell, "문서").Items.Cast<ListBoxItem>().Any(i => i.IsEnabled));
				Assert.Equal(Visibility.Collapsed, ((UIElement)One<Button>(shell, "이동").Parent).Visibility);
				Assert.Equal(Visibility.Collapsed, ((UIElement)One<Button>(shell, "가져오기...").Parent).Visibility);
				shell.Open("admin");
				Assert.True(Shown(shell, "시스템 관리자만 볼 수 있습니다."));
				shell.Open("settings");
				Assert.Equal(0, All<Button>(shell, "사용자 추가").Count);
				Dialogs.Expect("없습니다");
				shell.Open("manage:999999");
			});
		}

		[Test]
		public void CompareMarksOnlyWhatDiffers()
		{
			var marked = new List<string>();
			Func<string, string[], List<DiffLine>> side = (name, signs) => signs.Select((s, i) => new DiffLine(s, () => marked.Add(name + i))).ToList();
			DiffLine.Mark(side("a", new[] { "가", "나", "나" }), side("b", new[] { "나", "가", "다" }));
			Assert.Equal(new List<string> { "a2", "b2" }, marked);
		}

		[Test]
		public void ManageMovesArchivesAndTrashes()
		{
			var admin = Actor.Admin();
			long space = Space("정리팀"), a = admin.Page(space, "가"), child = admin.Page(a, "가의 하위"), b = admin.Page(space, "나"), c = admin.Page(space, "다");
			admin.Page(space, "글", "블로그");
			With(shell =>
			{
				shell.Open("page:" + c);
				shell.Open("manage:" + space);
				var list = One<ListBox>(shell, "문서");
				Func<List<string>> names = () => list.Items.Cast<ListBoxItem>().Select(i => AutomationProperties.GetName(i)).ToList();
				Assert.Equal(new List<string> { "가", "가의 하위", "나", "다", "글" }, names());
				Assert.False(One<Button>(shell, "이동").IsEnabled);
				Tick(shell, "모두", true);
				Assert.Equal(5, list.SelectedItems.Count);
				Tick(shell, "모두", false);

				Action<long> pick = id => list.Items.Cast<ListBoxItem>().First(i => (long)i.Tag == id).IsSelected = true;
				pick(a);
				pick(child);
				pick(b);
				Dialogs.Expect("선택한 문서 이동", b);
				Press(shell, "이동");
				Wait(() => Shown(shell, "성공"));
				Assert.True(Shown(shell, "성공 2건, 실패 1건"));
				Assert.True(Shown(shell, "가의 하위 · 이동 (상위 문서와 함께 처리했습니다.)"));
				Assert.Equal(b, admin.Get(a).ParentId.Value);
				Assert.Equal(new List<string> { "나", "가", "가의 하위", "다", "글" }, names());
				Assert.Equal(0, list.SelectedItems.Count);
				pick(c);
				Dialogs.Expect("문서 1개와 그 하위 문서를 휴지통으로 이동할까요?", true);
				Press(shell, "휴지통으로 이동".Replace(" 이동", ""));
				Wait(() => Shown(shell, "다 · 휴지통으로 이동"));
				Assert.Equal(0, All<TabItem>(shell, "다").Count, "지운 문서의 탭은 닫힌다");
				Assert.Equal("manage:" + space, shell.CurrentKey);
				pick(a);
				Dialogs.Expect("보관할까요?", true);
				Press(shell, "보관");
				Wait(() => Shown(shell, "가 · 보관"));
				Assert.Equal(new List<string> { "나", "글" }, names());
				Assert.True(admin.Get(a).Archived);
			});
		}

		[Test]
		public void ManageImportsFiles()
		{
			long space = Space("가져올 팀");
			string folder = Path.Combine(Paths.Data, "import");
			Directory.CreateDirectory(folder);
			string text = Path.Combine(folder, "메모.txt"), odd = Path.Combine(folder, "그림.bmp"), gone = Path.Combine(folder, "없음.md");
			File.WriteAllText(text, "첫 줄");
			File.WriteAllText(odd, "x");
			With(shell =>
			{
				shell.Open("manage:" + space);
				Assert.True(Shown(shell, "문서가 없습니다."));
				Dialogs.Expect("가져오기", null);
				Press(shell, "가져오기...");
				Dialogs.Expect("가져오기", new[] { text, odd, gone });
				Press(shell, "가져오기...");
				Assert.False(One<Button>(shell, "가져오기...").IsEnabled, "하는 동안 막는다");
				Wait(() => Shown(shell, "성공 1건, 실패 2건"));
				Assert.True(One<Button>(shell, "가져오기...").IsEnabled);
				Assert.True(Shown(shell, "메모.txt · 가져옴"));
				Assert.True(Shown(shell, "그림.bmp · html, md, txt, zip 파일만 가져올 수 있습니다."));
				Assert.Equal(1, One<ListBox>(shell, "문서").Items.Count);
			});
		}

		[Test]
		public void SettingsChangePasswordUsersAndGroups()
		{
			var member = Actor.Member(Actor.Admin(), "changer", 0, null);
			With(member.LoginId, "pass1234", shell =>
			{
				shell.Open("settings");
				One<PasswordBox>(shell, "현재 비밀번호").Password = "틀림";
				One<PasswordBox>(shell, "새 비밀번호").Password = "next1234";
				Dialogs.Expect("현재 비밀번호가 다릅니다.");
				Press(shell, "변경");
				One<PasswordBox>(shell, "현재 비밀번호").Password = "pass1234";
				Dialogs.Expect("비밀번호를 바꿨습니다.");
				Press(shell, "변경");
				Assert.Equal("", One<PasswordBox>(shell, "새 비밀번호").Password);
				Session.Login(member.LoginId, "next1234");
			});
			With(shell =>
			{
				shell.Open("settings");
				One<TextBox>(shell, "아이디").Text = "newbie";
				One<TextBox>(shell, "이름").Text = "새 사람";
				One<PasswordBox>(shell, "비밀번호").Password = "1";
				Dialogs.Expect("비밀번호는 4~64자");
				Press(shell, "사용자 추가");
				One<PasswordBox>(shell, "비밀번호").Password = "pass1234";
				Press(shell, "사용자 추가");
				Assert.Equal("", One<TextBox>(shell, "아이디").Text);

				Dialogs.Expect("이름 바꾸기", "바꾼 사람");
				Dialogs.Click(InLine(shell, "새 사람 (newbie)", "이름"));
				Dialogs.Expect("바꾼 사람 (newbie) 비밀번호", "other1234");
				Dialogs.Expect("비밀번호를 바꿨습니다.");
				Dialogs.Click(InLine(shell, "바꾼 사람 (newbie)", "비밀번호"));
				long id = Session.Login("newbie", "other1234").User.Id;
				Dialogs.Click(InLine(shell, "바꾼 사람 (newbie)", "중지"));
				Assert.True(Shown(shell, "바꾼 사람 (newbie) · 중지"));
				Assert.Fails(401, () => Session.Login("newbie", "other1234"));

				One<TextBox>(shell, "그룹 이름").Text = "디자인";
				Press(shell, "그룹 추가");
				One<Expander>(shell, "디자인  0명").IsExpanded = true;
				One<CheckBox>(shell, "바꾼 사람 (newbie)").IsChecked = true;
				Press(shell, "저장");
				Assert.True(One<Expander>(shell, "디자인  1명").IsExpanded, "펼친 채로 남는다");
				Assert.Equal(new List<long> { id }, Actor.Admin().Read(() => Groups.All().Single(g => g.Name == "디자인").UserIds));
				Dialogs.Expect("디자인 그룹을 삭제할까요?", true);
				Press(shell, "그룹 삭제");
				Assert.Equal(0, All<Expander>(shell, "디자인  1명").Count);
			});
		}

		[Test]
		public void AdminChangesSettingsAndSearchesAudit()
		{
			var admin = Actor.Admin();
			With(shell =>
			{
				shell.Open("admin");
				var menu = One<ListBox>(shell, "관리 항목");
				Assert.True(Shown(shell, "사용 중인 계정"));

				menu.SelectedItem = "기능 켜고 끄기";
				Tick(shell, "웹훅", false);
				Assert.False(admin.Read(() => Extensions.IsOn("웹훅")));
				Tick(shell, "웹훅", true);

				menu.SelectedItem = "보존 기간과 자동 백업";
				One<TextBox>(shell, "휴지통 보관 일수").Text = "글자";
				Dialogs.Expect("휴지통은 0~3650일");
				Press(shell, "저장");
				One<TextBox>(shell, "휴지통 보관 일수").Text = "30";
				Dialogs.Expect("백업 없이 영구 삭제하지 않습니다");
				Press(shell, "저장");
				One<TextBox>(shell, "자동 백업을 남길 개수").Text = "1";
				Dialogs.Expect("저장했습니다.");
				Press(shell, "저장");
				Assert.Equal(30, admin.Read(() => Admin.Settings()).TrashDays);

				menu.SelectedItem = "웹훅";
				One<TextBox>(shell, "웹훅 주소").Text = "ftp://x";
				Dialogs.Expect("http 또는 https 주소를 입력하세요.");
				Press(shell, "웹훅 추가");
				One<TextBox>(shell, "웹훅 주소").Text = "http://127.0.0.1:9/hook";
				string secret = null;
				Dialogs.Expect("웹훅 서명 키", (Action<Window>)(w =>
				{
					secret = Below(w.Content).OfType<TextBox>().Single().Text;
					Dialogs.Finish(w, true);
				}));
				Press(shell, "웹훅 추가");
				Assert.Equal(64, secret.Length);
				Assert.True(Shown(shell, "보낸 적 없음"));
				admin.Save(admin.Page(Space("알릴 팀"), "알릴 문서"));
				shell.RefreshTab();
				Assert.True(Shown(shell, "최근 대기"));
				Assert.Equal(1, All<Expander>(shell, "최근 전송 1건").Count);
				Dialogs.Click(InLine(shell, "/hook", "중지"));
				Assert.True(Shown(shell, "중지 · page.published"));
				Dialogs.Expect("웹훅을 삭제할까요?", true);
				Press(shell, "삭제");
				Assert.False(Shown(shell, "/hook"));

				admin.Write(() => { for (int i = 0; i < 130; i++) Audit.Record("시험 작업", "대상 " + i, null, null); });
				menu.SelectedItem = "감사 기록";
				var list = One<ListView>(shell, "감사 기록");
				One<TextBox>(shell, "감사 기록 검색").Text = "시험 작업";
				Wait(() => list.Items.Cast<AuditLog>().All(l => l.Action == "시험 작업"));
				Assert.Equal(100, list.Items.Count);
				Press(shell, "더 보기");
				Assert.Equal(130, list.Items.Cast<AuditLog>().Select(l => l.Id).Distinct().Count());
				Assert.Equal(Visibility.Collapsed, One<Button>(shell, "더 보기").Visibility);
			});
		}

		[Test]
		public void AdminBacksUpAndVerifies()
		{
			With(shell =>
			{
				shell.Open("admin");
				One<ListBox>(shell, "관리 항목").SelectedItem = "백업";
				Assert.True(Shown(shell, "아직 백업이 없습니다."));
				Press(shell, "지금 백업");
				Wait(() => All<Button>(shell, "검증").Count == 1);
				Press(shell, "검증");
				Wait(() => Shown(shell, "검증 통과"));
				Directory.Delete(Paths.Backups, true);
				Press(shell, "검증");
				Assert.Fails(404, () => Wait(() => false));
				Wait(() => One<Button>(shell, "검증").IsEnabled);
			});
		}
	}
}
