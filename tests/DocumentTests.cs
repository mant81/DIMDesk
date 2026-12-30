using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DIMDesk
{
	/// <summary>본문 정리, 비밀번호, JSON</summary>
	class FoundationTests
	{
		[Test]
		public void SanitizerKeepsOnlyKnownMarkup()
		{
			string id = Guid.NewGuid().ToString();
			var cases = new[,]
			{
				{ "<p onclick='x()'>글<script>alert(1)</script></p>", "<p>글</p>" },
				{ "<p><a href=\"javascript:x()\">a</a><a href=\"https://a.kr/\">b</a><a href=\"/pages/1\">c</a><img src=\"https://evil/x.png\" onerror=\"x()\"></p><ul class=\"check\"><li data-done=\"1\">d</li></ul><pre>e</pre>",
					"<p><a>a</a><a href=\"https://a.kr/\">b</a><a href=\"/pages/1\">c</a></p><ul class=\"check\"><li data-done=\"1\">d</li></ul><pre>e</pre>" },
				{ "<a href=\"java&#10;script:x()\">a</a>", "<a>a</a>" },
				{ "<a href=\" jAvascript:x()\">a</a>", "<a>a</a>" },
				{ "<svg onload=x()><p>a</p></svg>", "<p>a</p>" },
				{ "<style>p{}</style><section><p>a</p></section>", "<p>a</p>" },
				{ "<p>a &lt;b&gt; &amp;amp; c</p>", "<p>a &lt;b&gt; &amp;amp; c</p>" },
				{ "<p><br></p>", "" },
				{ "  ", "" },
				{ null, "" },
				{ "<ul><li></li></ul>", "<ul><li></li></ul>" },
				{ "<p>a<p>b", "<p>a</p><p>b</p>" },
				{ "<ul><li>a<li>b</ul>", "<ul><li>a</li><li>b</li></ul>" },
				{ "<table><tr><td>a<td>b</table>", "<table><tbody><tr><td>a</td><td>b</td></tr></tbody></table>" },
				{ "<b>a<p>b</b>c</p>", "<b>a</b><p><b>b</b>c</p>" },
				{ "<div data-macro=\"toc\">본문</div>", "<div data-macro=\"toc\"></div>" },
				{ "<div data-macro=\"include\" data-page=\"x\">본문</div>", "<div>본문</div>" },
				{ "<div data-macro=\"include\" data-page=\"12\">본문</div>", "<div data-macro=\"include\" data-page=\"12\"></div>" },
				{ "<img src=\"/api/files/" + id + "\" alt=\"가\" style=\"x\">", "<img src=\"/api/files/" + id + "\" alt=\"가\">" },
				{ "<img src=\"/api/files/../../secret\">", "" }
			};
			for (int i = 0; i < cases.GetLength(0); i++)
			{
				string clean = Sanitizer.Clean(cases[i, 0]);
				Assert.Equal(cases[i, 1], clean, cases[i, 0]);
				Assert.Equal(clean, Sanitizer.Clean(clean), "두 번 정리");
			}
		}

		[Test]
		public void HtmlGivesReadableText()
		{
			Assert.Equal("제목 가 나 다", Html.Fragment("<h1>제목</h1><p>가 \n 나<br>다</p><script>x</script>").InnerText());
			Assert.Equal("a\u20ac&b", Html.Fragment("a&#8364;&amp;b").InnerText());
			var doc = Html.Document("<meta charset=utf-8><title>이름</title><h2>본문</h2>");
			Assert.Equal("이름", Html.Title(doc));
			Assert.Equal("<h2>본문</h2>", doc.Children[1].InnerHtml());
			// 아주 깊은 본문도 멈추지 않는다
			Assert.True(Sanitizer.Clean(string.Concat(Enumerable.Repeat("<div>", 20000)) + "끝").Contains("끝"));
		}

		[Test]
		public void BcryptHashesFromDimPageStillWork()
		{
			// 널리 쓰는 bcrypt 시험값(OpenBSD, jBCrypt)
			Assert.True(Passwords.Matches("U*U", "{bcrypt}$2a$05$CCCCCCCCCCCCCCCCCCCCC.E5YPO9kmyuRGyh0XouQYb4YMJKvyOeW"));
			Assert.True(Passwords.Matches("abc", "{bcrypt}$2a$06$If6bvum7DFjUnE9p2uDeDu0YHzrHM6tf.iqN8.yx.jNN1ILEf7h0i"));
			Assert.False(Passwords.Matches("abd", "{bcrypt}$2a$06$If6bvum7DFjUnE9p2uDeDu0YHzrHM6tf.iqN8.yx.jNN1ILEf7h0i"));
			Assert.False(Passwords.Matches("abc", "{noop}abc"));
			Assert.False(Passwords.Matches("abc", "abc"));
		}

		[Test]
		public void Pbkdf2RoundTrip()
		{
			string hash = Passwords.Hash("비밀 pass");
			Assert.True(hash.StartsWith("{pbkdf2@SpringSecurity_v5_8}"));
			Assert.True(Passwords.Matches("비밀 pass", hash));
			Assert.False(Passwords.Matches("비밀 Pass", hash));
			Assert.NotEqual(hash, Passwords.Hash("비밀 pass"));
		}

		[Test]
		public void JsonKeepsOrderAndValues()
		{
			const string text = "{\"z\":1,\"a\":[true,false,null,-2.5,\"줄\\n\\\"끝\\\\\"],\"빈\":{},\"목록\":[],\"큰수\":9007199254740993}";
			Assert.Equal(text, Json.Write(Json.Parse(text)));
			Assert.Equal("👍", Json.Str(Json.Parse("\"\\ud83d\\udc4d\"")));
			Assert.Equal("{\"userId\":1,\"name\":null,\"emoji\":\"👍\"}", Json.Write(new Reaction { UserId = 1, Emoji = "👍" }));
			Assert.False(Json.Write(new AppUser { Password = "비밀" }).Contains("비밀"));
			foreach (string bad in new[] { "", "{", "[1,]", "{\"a\"}", "tru", "1 2", "\"a", "{a:1}", new string('[', 5000) })
			{
				bool failed = false;
				try { Json.Parse(bad); }
				catch (FormatException) { failed = true; }
				Assert.True(failed, bad.Cut(20));
			}
		}
	}

	/// <summary>DIMPage 의 ApiTest</summary>
	class DocumentTests
	{
		readonly Actor admin = Actor.Admin();

		[Test]
		public void PasswordCanChange()
		{
			admin.Refused(400, () => Users.ChangePassword("wrong", "newpass1"));
			admin.Write(() => Users.ChangePassword("root", "newpass1"));
			string hash = admin.Read(() => Users.Current().Password);
			Assert.False(Passwords.Matches("root", hash));
			Assert.True(Passwords.Matches("newpass1", hash));
			admin.Write(() => Users.ChangePassword("newpass1", "root"));
			Assert.Fails(401, () => Work.Read(() => Pages.Tree()));
		}

		[Test]
		public void DraftIsSanitizedAndStaleRevisionConflicts()
		{
			long id = admin.Page(1, "초안");
			Assert.Equal("<p>글</p>", admin.Write(() => Pages.SaveDraft(id, "초안", "<p onclick='x()'>글<script>alert(1)</script></p>", null, 0)).Content);
			admin.Refused(409, () => Pages.SaveDraft(id, "덮어쓰기", "", null, 0));
			// 같은 내용이면 번호가 낡았어도 그대로 받아들이고 번호를 올리지 않는다
			Assert.Equal(1, admin.Write(() => Pages.SaveDraft(id, "초안", "<p>글</p>", null, 0)).Revision);
			admin.Refused(400, () => Pages.SaveDraft(id, new string('가', 501), "", null, 1));
		}

		[Test]
		public void HistoryIsKeptAndRestoreAddsVersion()
		{
			long id = admin.Page(1, "이력");
			admin.Put(id, "이력", "<p>하나</p>");
			Assert.Equal(1, admin.Write(() => Versions.Save(id, null, null)).VersionNo);
			Assert.Equal("관리자", admin.Read(() => Versions.Get(id, 1)).Author);
			Assert.Equal(1, admin.Write(() => Versions.Save(id, Reason.Auto, null)).VersionNo);
			admin.Refused(400, () => Versions.Save(id, "아무거나", null));
			admin.Put(id, "이력", "<p>둘</p>", "[{\"title\":\"일\",\"status\":0}]");
			Assert.Equal(2, admin.Save(id).VersionNo);
			admin.Put(id, "이력", "<p>저장 안 함</p>");

			var restored = admin.Write(() => Versions.Restore(id, 1));
			Assert.Equal(4, restored.VersionNo);
			Assert.Equal(1, restored.FromNo);
			Assert.Equal("<p>하나</p>", admin.Get(id).Content);
			Assert.Equal("<p>저장 안 함</p>", admin.Read(() => Versions.Get(id, 3)).Content);
			Assert.Equal(4, admin.History(id).Count);
			admin.Denied(404, () => Versions.Get(id, 9));
			var saved = admin.Write(() => Versions.SaveWithDraft(id, Reason.Auto, null, "이력", "<p>한 번에</p>", null, Pages.Get(id).Revision));
			Assert.Equal("<p>한 번에</p>", saved.Content);
		}

		[Test]
		public void DeletedAttachmentComesBackWithRestore()
		{
			long id = admin.Page(1, "첨부");
			var file = admin.Upload(id, "../../보고서.html", "<script>1</script>");
			Assert.Equal("보고서.html", file.Name);
			Assert.Equal(18, file.SizeBytes);
			Assert.Equal("<script>1</script>", admin.Content(file.Id));
			admin.Refused(400, () => Files.Upload(id, "폴더/", Actor.Stream("x")));
			admin.Write(() => Files.Delete(file.Id));
			admin.Refused(404, () => Files.Delete(file.Id));
			Assert.Equal(0, admin.FilesOf(id).Count);
			admin.Write(() => Versions.Restore(id, 1));
			Assert.Equal(1, admin.FilesOf(id).Count);
			Assert.True(admin.Read(() => Files.All()).Any(f => f.Id == file.Id));
			Assert.True(admin.Read(() => Files.Everything()).Any(f => f.Id == file.Id));
		}

		[Test]
		public void TreeMoveTrashAndSearch()
		{
			long space = admin.Write(() => Pages.CreateSpace("개발팀")).Id;
			long parent = admin.Page(space, "상위"), child = admin.Page(parent, "하위");
			admin.Refused(400, () => Pages.Move(parent, child, null, null));
			admin.Put(child, "하위", "", "[{\"title\":\"결제모듈\",\"status\":0,\"owner\":\"담당\"}]");
			Assert.Equal(1, admin.Find("결제").Count);

			admin.Write(() => Pages.MoveToTrash(parent));
			admin.Denied(404, () => Pages.Get(child));
			Assert.Equal(0, admin.Find("결제").Count);
			admin.Write(() => Trash.Restore(parent, null, null));
			Assert.Equal(child, admin.Get(child).Id);
		}

		[Test]
		public void FormsUseOnlyKnownMarkup()
		{
			var forms = Forms.List();
			Assert.Equal(42, forms.Count);
			Assert.Equal("4L 회고", forms[0].Title);
			Assert.Equal(12, forms.Count(f => f.Block));
			Assert.Equal(42, forms.Select(f => f.Id).Distinct().Count());
			foreach (var form in forms)
			{
				Assert.False(form.Title.Blank(), form.Id);
				Assert.False(form.Html.Contains("\n"), form.Id);
				Assert.Equal(form.Html, Sanitizer.Clean(form.Html), form.Id);
			}
			foreach (string id in new[] { "page/project-plan", "page/meeting", "page/brainstorm" }) Assert.True(forms.Any(f => f.Id == id), id);
		}

		[Test]
		public void PermissionsFollowSpaceMembership()
		{
			long space = admin.Write(() => Pages.CreateSpace("비밀팀")).Id;
			long secret = admin.Page(space, "비밀문서zz"), mine = admin.Page(1, "내것");
			string file = admin.Upload(secret, "a.txt", "x").Id;
			admin.Save(secret);

			var bob = Actor.Member(admin, "bob", space, null);
			bob.Denied(404, () => Pages.Get(secret));
			bob.Denied(404, () => Versions.List(secret));
			bob.Denied(404, () => Versions.Get(secret, 1));
			bob.Denied(404, () => Files.List(secret));
			bob.Denied(404, () => Files.Get(file));
			bob.Denied(404, () => Pages.Get(mine));
			Assert.Equal(new[] { "개인 페이지" }, bob.Read(() => Pages.All()).Select(p => p.Title));
			Assert.Equal(0, bob.Read(() => Files.Everything()).Count);
			Assert.Equal(0, bob.Find("zz").Count);
			bob.Page(bob.Home(), "밥의 문서");
			bob.Refused(403, () => Users.Create("eve1", "e", "pass1234"));
			bob.Refused(404, () => Members.Set(space, bob.Id, Role.MANAGER));

			admin.Write(() => Members.Set(space, bob.Id, Role.VIEWER));
			Assert.Equal(Role.VIEWER, bob.Get(secret).Role);
			bob.Refused(403, () => Pages.SaveDraft(secret, "x", "", null, 0));
			bob.Refused(403, () => Versions.Save(secret, null, null));
			bob.Refused(403, () => Versions.Restore(secret, 1));
			bob.Refused(403, () => Files.Upload(secret, "b.txt", Actor.Stream("x")));
			bob.Refused(403, () => Files.Delete(file));
			bob.Refused(403, () => Pages.MoveToTrash(secret));
			bob.Refused(403, () => Pages.Create(space, null, null));
			bob.Refused(403, () => Members.Set(space, bob.Id, Role.MANAGER));

			admin.Write(() => Members.Set(space, bob.Id, Role.EDITOR));
			bob.Put(secret, "비밀문서zz", "<p>밥</p>");
			admin.Write(() => Members.Set(space, bob.Id, null));
			bob.Denied(404, () => Pages.Get(secret));
			admin.Write(() => Users.Update(bob.Id, null, false, null));
			bob.Denied(401, () => Pages.Tree());
		}
	}

	/// <summary>DIMPage 의 EditorTest</summary>
	class EditorTests
	{
		readonly Actor admin = Actor.Admin(), bob;
		readonly long space;

		public EditorTests()
		{
			space = admin.Write(() => Pages.CreateSpace("팀")).Id;
			bob = Actor.Member(admin, "bob", space, Role.VIEWER);
		}

		long Make(string kind) { return admin.Page(space, kind, kind); }

		/// <summary>작은따옴표로 쓴 JSON 을 보드로 저장한다</summary>
		Page Board(long id, string board) { return admin.Put(id, admin.Get(id).Title, "", board.Replace('\'', '"')); }

		void Rejects(long id, string board) { Assert.Fails(400, () => Board(id, board), board); }

		[Test]
		public void EditorDataIsCheckedVersionedAndSearchable()
		{
			long wb = Make("화이트보드"), link = Make("스마트 링크"), db = Make("데이터베이스");
			const string note = "{'type':'whiteboard','notes':[{'id':'n1','text':'탐색개선','decision':'%1','reason':'%2'}]}";
			Rejects(wb, note.Replace("%1", "채택").Replace("%2", ""));
			Rejects(wb, note.Replace("%1", "기타").Replace("%2", "x"));
			Rejects(wb, "{'type':'database','columns':[],'rows':[]}");
			Rejects(wb, "{'type':'whiteboard','notes':[{'id':'a'},{'id':'a'}]}");
			Rejects(wb, "'글자'");
			Rejects(Make("페이지"), note.Replace("%1", "").Replace("%2", ""));
			Rejects(link, "{'type':'link','url':'javascript:alert(1)'}");
			Rejects(db, "{'type':'database','columns':[{'name':'x'}],'rows':[]}");
			Board(link, "{'type':'link','url':'https://a.kr/x'}");
			Board(db, "{'type':'database','columns':[{'id':'c','name':'이름'}],'rows':[{'id':'r','values':{'c':'표안의값'}}]}");
			Assert.Equal(1, admin.Find("표안의값", space).Count);

			Board(wb, note.Replace("%1", "보류").Replace("%2", "나중에"));
			admin.Save(wb);
			Board(wb, "{'type':'whiteboard','notes':[]}");
			admin.Save(wb);
			Assert.True(admin.Write(() => Versions.Restore(wb, 1)).Board.Contains("탐색개선"));
			Assert.Equal(1, admin.Find("탐색개선", space).Count);
		}

		[Test]
		public void AdoptedNoteMakesOneTask()
		{
			long wb = Make("화이트보드"), target = Make("페이지"), other = Make("페이지"), folder = Make("폴더");
			Board(wb, "{'type':'whiteboard','notes':[{'id':'yes','text':'할 일','decision':'채택','reason':'필요'},"
				+ "{'id':'no','text':'안 함','decision':'보류','reason':'비용'},{'id':'again','text':'다시','decision':'채택','reason':'필요','review':true}]}");
			admin.Refused(400, () => Whiteboards.CreateTask(wb, "no", target, "밥", "2027-01-05"));
			admin.Refused(400, () => Whiteboards.CreateTask(wb, "again", target, "밥", "2027-01-05"));
			admin.Refused(404, () => Whiteboards.CreateTask(wb, "none", target, "밥", "2027-01-05"));
			admin.Refused(400, () => Whiteboards.CreateTask(wb, "yes", target, "밥", "내일"));
			admin.Refused(400, () => Whiteboards.CreateTask(wb, "yes", folder, null, null));
			// 동시에 여러 번 불러도 작업은 하나다
			var jobs = Enumerable.Range(0, 4).Select(i => Task.Run(() => admin.Write(() => Whiteboards.CreateTask(wb, "yes", target, "밥", "2027-01-05")))).ToArray();
			Task.WaitAll(jobs);
			var tasks = Json.Items(Json.Parse(admin.Get(target).Board));
			Assert.Equal(1, tasks.Count);
			Assert.Equal(wb + ":yes", Json.Str(tasks[0], "source"));
			Assert.Equal(1, admin.History(target).Count);
			admin.Refused(409, () => Whiteboards.CreateTask(wb, "yes", other, null, null));
			bob.Refused(403, () => Whiteboards.CreateTask(wb, "yes", target, "밥", "2027-01-05"));
		}

		[Test]
		public void ViewerReadsLiveDocumentsWithoutSaving()
		{
			long live = Make("라이브 문서"), page = Make("페이지");
			admin.Put(live, "실시간", "<p>지금</p>");
			admin.Put(page, "일반", "<p>초안</p>");
			Assert.Equal("<p>지금</p>", bob.Get(live).Content);
			Assert.Equal("", bob.Get(page).Content);
		}

		static Draft DraftOf(Actor who, long id) { return who.Read(() => Drafts.List()).FirstOrDefault(d => d.PageId == id); }

		[Test]
		public void DraftsAreListedDiscardedAndReadOnlyAfterLosingAccess()
		{
			admin.Write(() => Members.Set(space, bob.Id, Role.EDITOR));
			long id = bob.Page(space, "");
			Assert.Equal(null, DraftOf(bob, id));
			bob.Put(id, "계획", "<p>하나</p>");
			Assert.Equal(null, DraftOf(bob, id).VersionNo);
			bob.Refused(400, () => Versions.DiscardDraft(id, Pages.Get(id).Revision));
			bob.Save(id);
			Assert.Equal(null, DraftOf(bob, id));

			bob.Put(id, "계획", "<p>둘</p>");
			long revision = DraftOf(bob, id).Revision;
			Assert.Equal(null, DraftOf(admin, id));
			bob.Refused(409, () => Versions.DiscardDraft(id, revision - 1));
			Assert.Equal("<p>하나</p>", bob.Write(() => Versions.DiscardDraft(id, revision)).Content);
			Assert.Equal(1, bob.History(id).Count);

			bob.Put(id, "계획", "<p>셋</p>");
			admin.Write(() => Members.Set(space, bob.Id, Role.VIEWER));
			var old = DraftOf(bob, id);
			Assert.Equal("READ", old.State);
			Assert.Equal("셋", old.Text);
			bob.Refused(403, () => Versions.DiscardDraft(id, old.Revision));
			admin.Write(() => Members.Set(space, bob.Id, null));
			Assert.Equal(null, DraftOf(bob, id));
		}

		[Test]
		public void UnreadCountFollowsPermission()
		{
			long id = admin.Page(space, "문서");
			int before = admin.Read(() => Notifications.Unread());
			bob.Write(() => Comments.Add(id, null, "질문", null, null));
			Assert.Equal(before + 1, admin.Read(() => Notifications.Unread()));
			Assert.Equal(0, bob.Read(() => Notifications.Unread()));
			admin.Write(() => Notifications.Seen(null));
			Assert.Equal(0, admin.Read(() => Notifications.Unread()));
		}
	}
}
