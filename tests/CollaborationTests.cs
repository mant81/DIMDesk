using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace DIMDesk
{
	/// <summary>DIMPage 의 CollaborationTest. 페이지 제한, 초안 공개 범위, 댓글과 알림, 휴지통, 복사와 순서, 그룹, 템플릿</summary>
	class CollaborationTests
	{
		readonly Actor admin = Actor.Admin(), bob, kim;
		readonly long space;

		public CollaborationTests()
		{
			space = admin.Write(() => Pages.CreateSpace("팀")).Id;
			bob = Actor.Member(admin, "bob", space, Role.EDITOR);
			kim = Actor.Member(admin, "kim", space, Role.VIEWER);
		}

		static List<Grant> Give(long userId, bool canEdit) { return new List<Grant> { new Grant { UserId = userId, CanEdit = canEdit } }; }

		[Test]
		public void ViewersSeeOnlyThePublishedVersion()
		{
			long id = admin.Page(space, "");
			admin.Put(id, "공개", "<p>v1</p>");
			Assert.False(Json.Write(kim.Read(() => Pages.All())).Contains("공개"));
			admin.Save(id, "첫 공개");
			admin.Put(id, "초안제목", "<p>초안본문</p>");

			Assert.Equal("<p>v1</p>", kim.Get(id).Content);
			Assert.False(Json.Write(kim.Read(() => Pages.All())).Contains("초안"));
			Assert.False(Json.Write(kim.Read(() => Pages.Tree())).Contains("초안"));
			Assert.False(Json.Write(kim.Get(id)).Contains("초안"));
			Assert.False(Json.Write(kim.Find("v1")).Contains("초안"));
			Assert.Equal(0, kim.Find("초안").Count);
			Assert.True(bob.Get(id).Content.Contains("초안본문"));
			Assert.Equal("첫 공개", kim.History(id)[0].Note);
		}

		[Test]
		public void PageRestrictionAppliesToChildrenAndCopies()
		{
			long parent = bob.Page(space, "제한상위"), child = bob.Page(parent, "제한하위");
			bob.Save(child);
			string file = bob.Upload(child, "a.txt", "x").Id;
			kim.Get(child);

			bob.Write(() => Pages.Restrict(parent, PageTree.View, null));
			kim.Denied(404, () => Pages.Get(parent));
			kim.Denied(404, () => Pages.Get(child));
			kim.Denied(404, () => Versions.List(child));
			kim.Denied(404, () => Files.Get(file));
			kim.Denied(404, () => Comments.List(child));
			kim.Denied(404, () => Pages.Access(child));
			Assert.False(Json.Write(kim.Read(() => Pages.All())).Contains("제한"));
			// 바꾼 사람과 팀 관리자는 계속 쓴다
			bob.Put(child, "제한하위", "<p>밥</p>");
			Assert.Equal(Role.MANAGER, admin.Get(child).Role);

			long copy = bob.Write(() => PageCopy.Copy(parent)).Id;
			kim.Denied(404, () => Pages.Get(copy));

			var lee = Actor.Member(admin, "lee", space, Role.EDITOR);
			bob.Write(() => Pages.Restrict(parent, PageTree.View, Give(lee.Id, false)));
			Assert.Equal(Role.VIEWER, lee.Get(child).Role);
			lee.Refused(403, () => Pages.MoveToTrash(child));
			lee.Refused(403, () => Pages.Restrict(parent, null, null));
			// 제한이 공간 역할보다 넓어지지는 않는다
			bob.Write(() => Pages.Restrict(parent, PageTree.Edit, Give(kim.Id, true)));
			Assert.Equal(Role.VIEWER, kim.Get(parent).Role);
			Assert.Equal(Role.VIEWER, lee.Get(parent).Role);
			var access = bob.Read(() => Pages.Access(parent));
			Assert.True(access.People.Count >= 4);
			Assert.Equal(2, access.Grants.Count);
			var outsider = Actor.Member(admin, "out", space, null);
			outsider.Denied(404, () => Pages.Access(parent));
			bob.Refused(400, () => Pages.Restrict(parent, "NONE", null));
			bob.Refused(404, () => Pages.Restrict(parent, PageTree.View, Give(99999, true)));
		}

		[Test]
		public void ReadOnlyGranteeCopiesTheWholeDocument()
		{
			long id = admin.Page(space, "제한 원본");
			admin.Put(id, "제한 원본", "<p>내용</p>");
			admin.Save(id);
			admin.Write(() => Pages.Restrict(id, PageTree.View, Give(bob.Id, false)));
			var copy = bob.Write(() => PageCopy.Copy(id));
			Assert.Equal("제한 원본 사본", copy.Title);
			Assert.Equal("<p>내용</p>", copy.Content);
		}

		[Test]
		public void CommentsNotifyReadersOnce()
		{
			long id = bob.Page(space, "질문문서");
			bob.Save(id);
			var outsider = Actor.Member(admin, "out", space, null);
			// 뷰어의 댓글: 작성자(밥)와 멘션한 관리자에게 알리고, 읽을 수 없는 사람에게는 알리지 않는다
			long asked = kim.Write(() => Comments.Add(id, null, "언제인가요", "일정", new List<long> { admin.Id, outsider.Id, bob.Id })).Id;
			Assert.Equal(new[] { "MENTION" }, bob.Notices().Select(n => n.Type));
			Assert.Equal("언제인가요", bob.Notices()[0].Content);
			Assert.Equal(0, outsider.Notices().Count);
			Assert.Equal(0, kim.Notices().Count);

			long reply = bob.Write(() => Comments.Add(id, asked, "내일입니다", null, null)).Id;
			Assert.Equal("REPLY", kim.Notices()[0].Type);
			Assert.Equal(1, kim.Read(() => Notifications.Unread()));
			kim.Write(() => Notifications.Seen(kim.Notices()[0].Id));
			Assert.Equal(0, kim.Read(() => Notifications.Unread()));

			// 고치면서 같은 사람을 다시 멘션해도 한 번만 알린다
			kim.Write(() => Comments.Edit(asked, "언제까지인가요", new List<long> { bob.Id }));
			Assert.Equal(1, bob.Notices().Count);
			bob.Refused(403, () => Comments.Edit(asked, "x", null));
			bob.Refused(403, () => Comments.Delete(asked));
			kim.Refused(400, () => Comments.Add(id, reply, "x", null, null));
			kim.Refused(400, () => Comments.Add(id, null, " ", null, null));
			Assert.True(bob.Write(() => Comments.Resolve(asked, true)).Resolved);

			// 삭제한 댓글은 자리만 남고 내용은 어디에도 나오지 않는다
			kim.Write(() => Comments.Delete(asked));
			var comments = bob.Read(() => Comments.List(id));
			Assert.Equal(2, comments.Count);
			Assert.False(Json.Write(comments).Contains("언제"));
			Assert.False(Json.Write(bob.Notices()).Contains("언제"));
			outsider.Refused(404, () => Comments.Add(id, null, "x", null, null));

			// 권한이 회수되면 알림도 보이지 않는다
			bob.Write(() => Pages.Restrict(id, PageTree.View, null));
			Assert.Equal(0, kim.Notices().Count);
		}

		[Test]
		public void OrderCopyAndLabels()
		{
			long a = bob.Page(space, "가"), b = bob.Page(space, "나"), c = bob.Page(space, "다");
			bob.Write(() => Pages.Move(c, space, a, null));
			bob.Refused(400, () => Pages.Move(c, space, 1, null));
			string file = bob.Upload(a, "그림.png", "png").Id;
			bob.Put(a, "가", "<p>본문<img src=\"/api/files/" + file + "\"></p>");
			Assert.Equal(new[] { "설계", "API" }, bob.Write(() => Pages.Label(a, new List<string> { "설계", " 설계 ", "API", "api" })));
			bob.Refused(400, () => Pages.Label(a, new List<string> { "" }));

			var copy = bob.Write(() => PageCopy.Copy(a));
			Assert.Equal("가 사본", copy.Title);
			Assert.Equal(2, copy.Labels.Count);
			string copied = bob.FilesOf(copy.Id)[0].Id;
			Assert.NotEqual(file, copied);
			Assert.True(copy.Content.Contains(copied) && !copy.Content.Contains(file));
			Assert.Equal("png", bob.Content(copied));
			Assert.Equal("복사", bob.History(copy.Id)[0].Reason);
			Assert.Equal(new[] { "다", "가", "가 사본", "나" }, bob.Read(() => Pages.Tree()).Where(p => p.ParentId == space).Select(p => p.Title));
			bob.Write(() => Pages.Move(c, space, null, b));
			Assert.Equal(new[] { "가", "가 사본", "나", "다" }, bob.Read(() => Pages.Tree()).Where(p => p.ParentId == space).Select(p => p.Title));

			kim.Refused(403, () => PageCopy.Copy(a));
			Assert.Equal(2, bob.Read(() => Pages.Search(null, space, null, "API")).Count);
			Assert.Equal(0, bob.Read(() => Pages.Search(null, space, kim.Id, null)).Count);
			bob.Write(() => Pages.Favorite(a, true));
			Assert.True(bob.Get(a).Favorite);
			Assert.False(admin.Get(a).Favorite);
		}

		[Test]
		public void TrashRestoreAndPurge()
		{
			long parent = bob.Page(space, "상위"), child = bob.Page(parent, "하위"), same = bob.Page(space, "하위");
			string file = bob.Upload(child, "a.txt", "x").Id;
			bob.Write(() => Pages.MoveToTrash(child));
			bob.Write(() => Pages.MoveToTrash(parent));
			Assert.Equal(2, bob.Read(() => Trash.List()).Count);
			bob.Refused(409, () => Trash.Restore(child, null, null));
			bob.Refused(409, () => Trash.Restore(child, space, null));
			kim.Refused(404, () => Trash.Restore(child, space, null));
			bob.Refused(400, () => Trash.Restore(child, space, new string('가', 501)));
			var moved = bob.Write(() => Trash.Restore(child, space, "하위 2"));
			Assert.Equal("하위 2", moved.Title);
			Assert.Equal(space, moved.ParentId);

			bob.Write(() => Pages.MoveToTrash(child));
			string stored = Path.Combine(Paths.Files, file);
			Assert.True(File.Exists(stored));
			bob.Refused(403, () => Trash.Purge(child));
			admin.Refused(404, () => Trash.Purge(same));
			// 되돌아간 트랜잭션은 파일을 지우지 않는다
			admin.Refused(400, () => { Trash.Purge(child); throw ApiException.BadRequest("취소"); });
			Assert.True(File.Exists(stored));
			admin.Write(() => Trash.Purge(child));
			Assert.False(File.Exists(stored));
			admin.Refused(404, () => Trash.Restore(child, null, null));
			Assert.Equal(0, bob.Write(() => Trash.Empty()));
			Assert.Equal(1, admin.Write(() => Trash.Empty()));
			bob.Get(same);

			// 공간의 이름과 삭제는 팀 관리자만 바꾼다
			bob.Refused(403, () => Pages.RenameSpace(space, "x"));
			Assert.Equal("새이름", admin.Write(() => Pages.RenameSpace(space, "새이름")).Title);
			bob.Refused(403, () => Pages.DeleteSpace(space));
			admin.Refused(404, () => Pages.DeleteSpace(1));
			admin.Write(() => Pages.DeleteSpace(space));
			bob.Denied(404, () => Pages.Get(same));
			bob.Refused(404, () => Trash.Restore(space, null, null));
			admin.Write(() => Trash.Restore(space, null, null));
			bob.Get(same);

			bob.Write(() => Pages.MoveToTrash(same));
			Assert.Equal(0, Work.Write(() => Trash.EraseBefore(Clock.Now().AddDays(-1))));
			Assert.Equal(1, Work.Write(() => Trash.EraseBefore(Clock.Now().AddDays(1))));
		}

		[Test]
		public void GroupsGiveRolesToAllMembers()
		{
			var lee = Actor.Member(admin, "lee", space, null);
			long mine = lee.Page(lee.Home(), "개인"), doc = bob.Page(space, "문서");
			bob.Refused(403, () => Groups.Create("x"));
			long group = admin.Write(() => Groups.Create("개발")).Id;
			admin.Write(() => Groups.SetUsers(group, new List<long> { lee.Id, kim.Id }));
			lee.Denied(404, () => Pages.Get(doc));
			bob.Refused(403, () => Members.SetGroup(space, group, Role.EDITOR));
			admin.Write(() => Members.SetGroup(space, group, Role.EDITOR));
			Assert.Equal(Role.EDITOR, lee.Get(doc).Role);
			Assert.Equal(Role.EDITOR, kim.Get(doc).Role);
			admin.Denied(404, () => Pages.Get(mine));
			admin.Write(() => Groups.Delete(group));
			lee.Denied(404, () => Pages.Get(doc));
			Assert.Equal(Role.VIEWER, kim.Get(doc).Role);
		}

		[Test]
		public void TemplatesAndFileReplace()
		{
			long template = bob.Write(() => Templates.Add("내 양식", "<h2>제목</h2><script>1</script>")).Id;
			bob.Refused(400, () => Templates.Add("빈 양식", "<p></p>"));
			bob.Write(() => Templates.Favorite("page/meeting", true));
			bob.Write(() => Templates.Favorite("mine-" + template, true));
			var library = bob.Read(() => Templates.Library());
			Assert.Equal("<h2>제목</h2>", library.Templates[0].Html);
			Assert.Equal(2, library.Favorites.Count);
			Assert.Equal(0, kim.Read(() => Templates.Library()).Templates.Count);
			kim.Refused(404, () => Templates.Delete(template));
			bob.Write(() => Templates.Delete(template));
			Assert.Equal(new[] { "page/meeting" }, bob.Read(() => Templates.Library()).Favorites);

			long id = bob.Page(space, "첨부");
			string old = bob.Upload(id, "a.txt", "이전").Id;
			bob.Put(id, "첨부", "<p><img src=\"/api/files/" + old + "\"></p>");
			kim.Refused(403, () => Files.Replace(old, "a.txt", Actor.Stream("x")));
			string next = bob.Write(() => Files.Replace(old, "a.txt", Actor.Stream("다음"))).Id;
			Assert.True(bob.Get(id).Content.Contains(next));
			Assert.Equal(1, bob.FilesOf(id).Count);
			Assert.Equal(new[] { "첨부 교체", "교체 전" }, bob.History(id).Select(v => v.Reason));
			bob.Write(() => Versions.Restore(id, 1));
			Assert.Equal(old, bob.FilesOf(id)[0].Id);
			Assert.Equal("이전", bob.Content(old));
		}
	}

	/// <summary>DIMPage 의 SocialTest. 보관, 구독과 작업, 반응, 일괄 정리, 함께 보기, 이력, 웹훅</summary>
	class SocialTests
	{
		readonly Actor admin = Actor.Admin(), bob;
		readonly long space;

		public SocialTests()
		{
			space = admin.Write(() => Pages.CreateSpace("팀")).Id;
			bob = Actor.Member(admin, "bob", space, Role.VIEWER);
		}

		[Test]
		public void ArchivedPagesAreReadOnlyAndHidden()
		{
			long top = admin.Page(space, "상위"), child = admin.Page(top, "하위보관");
			admin.Save(child);
			bob.Refused(403, () => Pages.Archive(top, true));
			admin.Write(() => Pages.Archive(top, true));
			admin.Refused(409, () => Pages.SaveDraft(child, "x", "", null, 0));
			admin.Refused(409, () => Pages.Create(top, "x", null));
			admin.Refused(400, () => Pages.Archive(child, false));
			Assert.Equal(0, admin.Find("하위보관", space).Count);
			Assert.True(bob.Get(child).Frozen);
			admin.Write(() => Pages.Archive(top, false));
			admin.Put(child, "하위보관", "<p>a</p>");
		}

		[Test]
		public void WatchersAndAssigneesAreToldOnce()
		{
			long id = admin.Page(space, "알림");
			admin.Save(id);
			bob.Write(() => Social.Watch(id, true));
			Assert.True(bob.Read(() => Social.Get(id)).Watching);
			admin.Put(id, "알림", "<p>수정</p>");
			Assert.Equal(0, bob.Notices().Count);
			admin.Save(id);
			Assert.Equal("UPDATE", bob.Notices()[0].Type);
			// 읽지 않은 변경 알림은 쌓지 않고 최신 버전으로 바꾼다
			admin.Put(id, "알림", "<p>또 수정</p>");
			admin.Save(id, "사유");
			Assert.Equal(1, bob.Notices().Count);
			Assert.Equal("v3 · 사유", bob.Notices()[0].Content);

			string task = "정리 @" + bob.LoginId + " 2027-01-05까지";
			admin.Put(id, "알림", "<ul class=\"check\"><li data-done=\"0\">" + task + "</li></ul>", "[{\"title\":\"보드 일\",\"status\":0,\"owner\":\"BOB\",\"date\":\"\"}]");
			admin.Save(id);
			Assert.Equal(2, bob.Notices().Count);
			Assert.Equal("ASSIGN", bob.Notices()[0].Type);
			var mine = bob.Read(() => Tasks.Mine());
			Assert.Equal(new[] { task, "보드 일" }, mine.Select(t => t.Text));
			Assert.Equal("2027-01-05", mine[0].Due);
			Assert.False(mine[0].Editable);
			bob.Refused(403, () => Tasks.Check(id, "check", 0, task, true));
			admin.Refused(409, () => Tasks.Check(id, "check", 0, "다른 글", true));
			admin.Write(() => Tasks.Check(id, "check", 0, task, true));
			admin.Write(() => Tasks.Check(id, "board", 0, "보드 일", true));
			Assert.True(admin.Get(id).Content.Contains("data-done=\"1\""));
			Assert.True(admin.Get(id).Board.Contains("\"status\":2"));
			Assert.Equal("작업 상태", admin.History(id)[0].Reason);
			Assert.True(bob.Read(() => Tasks.Mine()).All(t => t.Done));
			// 권한을 잃은 문서의 작업은 보이지 않는다
			admin.Write(() => Members.Set(space, bob.Id, null));
			Assert.Equal(0, bob.Read(() => Tasks.Mine()).Count);
			bob.Denied(404, () => Social.Get(id));
		}

		[Test]
		public void MentionNeedsTheWholeName()
		{
			var item = TaskItem.Read("<ul class=\"check\"><li>정리 @밥솥<ul><li>@밥</li></ul></li></ul>", null)[0];
			Assert.Equal("정리 @밥솥", item.Text);
			Assert.False(item.AssignedTo(new AppUser { Name = "밥", LoginId = "bob" }));
			Assert.True(item.AssignedTo(new AppUser { Name = "밥솥", LoginId = "bob" }));
		}

		[Test]
		public void ReactionsAndPeopleShowOnlyReadablePages()
		{
			long open = admin.Page(space, "공개 활동"), secret = admin.Page(1, "비밀 활동");
			admin.Save(open);
			admin.Save(secret);
			bob.Refused(400, () => Social.React(open, "x", true));
			for (int i = 0; i < 2; i++) Assert.Equal(1, bob.Write(() => Social.React(open, "👍", true)).Reactions.Count);
			Assert.Equal(0, bob.Write(() => Social.React(open, "👍", false)).Reactions.Count);
			bob.Refused(404, () => Social.React(secret, "👍", true));
			Assert.Equal(0, bob.Read(() => People.Feed()).Count);
			bob.Write(() => People.Follow(admin.Id, true));
			bob.Refused(400, () => People.Follow(bob.Id, true));
			bob.Refused(404, () => People.Follow(99999, true));
			Assert.True(bob.Read(() => People.List()).Single(p => p.Id == admin.Id).Following);
			var feed = bob.Read(() => People.Feed()).Select(a => a.PageTitle).ToList();
			Assert.True(feed.Contains("공개 활동") && !feed.Contains("비밀 활동"));
			Assert.False(bob.Read(() => People.Profile(admin.Id)).Activity.Any(a => a.PageTitle == "비밀 활동"));
		}

		[Test]
		public void BulkReportsEachPage()
		{
			long target = admin.Page(space, "대상"), top = admin.Page(space, "묶음"), child = admin.Page(top, "딸림");
			var moved = admin.As(() => Bulk.Run(new List<long> { child, top, 999999 }, "move", target));
			Assert.Equal(new object[] { true, true, false }, moved.Select(r => r.Ok));
			Assert.Equal("상위 문서와 함께 처리했습니다.", moved[0].Reason);
			Assert.Equal(top, admin.Get(child).ParentId);
			Assert.Equal(target, admin.Get(top).ParentId);
			var denied = bob.As(() => Bulk.Run(new List<long> { top, child }, "trash", null));
			Assert.Equal(new object[] { false, false }, denied.Select(r => r.Ok));
			Assert.Fails(400, () => admin.As(() => Bulk.Run(new List<long>(), "trash", null)));
			Assert.Fails(400, () => admin.As(() => Bulk.Run(new List<long> { top }, "move", null)));
		}

		[Test]
		public void BlogPostsLiveInSpaces()
		{
			long post = admin.Page(space, "글", "블로그"), page = admin.Page(space, "문서");
			admin.Refused(400, () => Pages.Create(post, "x", null));
			admin.Refused(400, () => Pages.Create(page, "x", "블로그"));
			admin.Refused(400, () => Pages.Create(space, "x", "없는 종류"));
		}

		[Test]
		public void OpenScreensHearAboutChanges()
		{
			var eve = Actor.Member(admin, "eve", space, Role.EDITOR);
			var outsider = Actor.Member(admin, "out", space, null);
			long id = admin.Page(space, "함께"), mine = admin.Page(1, "내 것");
			admin.Save(id);
			outsider.Denied(404, () => Presence.Visit(id, null));
			bob.Denied(404, () => Presence.Visit(mine, null));

			var before = eve.Read(() => Pages.State(id));
			admin.Put(id, "함께", "<p>A가 씀</p>");
			var after = eve.Read(() => Pages.State(id));
			Assert.True(after.Revision > before.Revision);
			admin.Upload(id, "a.txt", "x");
			Assert.NotEqual(after.Files, eve.Read(() => Pages.State(id)).Files);
			eve.Denied(404, () => Pages.State(999999));

			Assert.Equal(0, eve.Read(() => Presence.Visit(id, null)).Count);
			admin.Read(() => Presence.Visit(id, 1, "창1"));
			admin.Read(() => Presence.Visit(id, 2, "창2"));
			var others = eve.Read(() => Presence.Others(id));
			Assert.Equal(1, others.Count);
			Assert.Equal(2, others[0].Block);
			admin.Read(() => { Presence.Leave(id, "창2"); return 0; });
			Assert.Equal(1, eve.Read(() => Presence.Others(id))[0].Block);
			admin.Read(() => { Presence.Leave(id, "창1"); return 0; });
			Assert.Equal(0, eve.Read(() => Presence.Others(id)).Count);

			eve.Put(id, "함께", "<p>A가 씀 E도 씀</p>");
			Assert.Equal("eve", admin.Save(id).CoAuthors);
			eve.Put(id, "함께", "<p>셋</p>");
			admin.Put(id, "함께", "<p>넷</p>");
			Assert.Equal(new[] { "관리자" }, eve.Read(() => Drafts.List())[0].Others);
		}

		[Test]
		public void OnlyManagersErasePastVersions()
		{
			var eve = Actor.Member(admin, "eve", space, Role.EDITOR);
			long id = admin.Page(space, "버전 삭제 제목");
			string only = admin.Upload(id, "v1만.txt", "1").Id, kept = admin.Upload(id, "v2까지.txt", "2").Id;
			admin.Save(id);
			admin.Write(() => Files.Delete(only));
			admin.Put(id, "버전 삭제 제목", "<p>둘</p>");
			admin.Save(id);
			admin.Write(() => Files.Delete(kept));
			admin.Put(id, "버전 삭제 제목", "<p>셋</p>");
			Assert.Equal(3, admin.Save(id).VersionNo);

			bob.Refused(403, () => Versions.Erase(id, 1));
			eve.Refused(403, () => Versions.Erase(id, 1));
			admin.Refused(400, () => Versions.Erase(id, 3));
			admin.Refused(404, () => Versions.Erase(id, 99));
			admin.Write(() => Versions.Erase(id, 1));
			admin.Denied(404, () => Versions.Get(id, 1));
			admin.Refused(404, () => Versions.Restore(id, 1));
			// 지운 버전에만 있던 파일만 사라진다
			admin.Denied(404, () => Files.Get(only));
			Assert.False(File.Exists(Path.Combine(Paths.Files, only)));
			Assert.Equal("2", admin.Content(kept));
			string log = Json.Write(Work.Read(() => Work.Db.Query<AuditLog>("select * from audit_log")));
			Assert.True(log.Contains("문서 #" + id + " v1"));
			Assert.False(log.Contains("버전 삭제 제목"));
			Assert.Equal("<p>둘</p>", admin.Write(() => Versions.Restore(id, 2)).Content);
			Assert.Equal(4, admin.History(id)[0].VersionNo);
			Assert.Equal("2", admin.Content(kept));
		}

		/// <summary>독자가 보는 내용(마지막 버전)이 지금 문서와 같은지. 다르면 이력이 빠진 것이다</summary>
		void Recorded(long id, int versionNo, string reason)
		{
			var last = admin.History(id)[0];
			Assert.Equal(versionNo, last.VersionNo, reason);
			Assert.Equal(reason, last.Reason);
			var version = admin.Read(() => Versions.Get(id, versionNo));
			Page page = admin.Get(id), read = bob.Get(id);
			Assert.Equal(new[] { page.Title, page.Content, page.Board }, new[] { version.Title, version.Content, version.Board }, reason);
			Assert.Equal(Json.Write(admin.FilesOf(id)), Json.Write(version.Files), reason);
			Assert.Equal(new[] { page.Title, page.Content }, new[] { read.Title, read.Content });
			Assert.Equal(admin.Id, last.AuthorId);
		}

		[Test]
		public void EveryPublishedChangeLeavesAVersion()
		{
			long id = admin.Page(space, "이력 점검");
			admin.Put(id, "이력 점검", "<p>하나</p>");
			Assert.Equal(0, admin.History(id).Count);
			admin.Save(id);
			Recorded(id, 1, "저장");
			// 같은 저장을 다시 하거나 댓글, 조회만 해서는 늘지 않는다
			admin.Save(id);
			admin.Write(() => Comments.Add(id, null, "의견", null, null));
			Recorded(id, 1, "저장");

			string file = admin.Upload(id, "가.txt", "1").Id;
			admin.Put(id, "이력 점검", "<p><img src=\"/api/files/" + file + "\"></p>");
			admin.Save(id);
			string next = admin.Write(() => Files.Replace(file, "나.txt", Actor.Stream("2"))).Id;
			Recorded(id, 3, "첨부 교체");
			Assert.True(bob.Get(id).Content.Contains(next));

			admin.Write(() => Pages.MoveToTrash(id));
			admin.Page(space, "이력 점검");
			admin.Refused(409, () => Trash.Restore(id, null, null));
			admin.Write(() => Trash.Restore(id, null, "새 제목"));
			Recorded(id, 4, "이름 변경");
			Assert.Equal(4, admin.History(id).Count);

			admin.Write(() => Versions.Restore(id, 1));
			Recorded(id, 5, "복원");
			Assert.Equal(1, admin.History(id)[0].FromNo);
			Recorded(admin.Write(() => PageCopy.Copy(id)).Id, 1, "복사");
		}

		[Test]
		public void RestoringUnderANewTitleKeepsAnUnsavedDraftPrivate()
		{
			long id = admin.Page(space, "초안 제목");
			admin.Put(id, "초안 제목", "<p>공개</p>");
			admin.Save(id);
			admin.Put(id, "초안 제목", "<p>아직 비밀</p>");
			admin.Write(() => Pages.MoveToTrash(id));
			admin.Write(() => Trash.Restore(id, null, "다른 제목"));
			Assert.Equal("<p>공개</p>", bob.Get(id).Content);
		}

		[Test]
		public void ExtensionsStopOnlyNewContent()
		{
			long wb = admin.Page(space, "보드", "화이트보드");
			bob.Refused(403, () => Extensions.Change("화이트보드", false));
			admin.Refused(404, () => Extensions.Change("API 토큰", false));
			admin.Write(() => Extensions.Change("화이트보드", false));
			Assert.Equal(new[] { "화이트보드" }, bob.Read(() => Extensions.Disabled()));
			admin.Refused(403, () => Pages.Create(space, "x", "화이트보드"));
			admin.Refused(403, () => PageCopy.Copy(wb));
			admin.Put(wb, "보드", "", "{\"type\":\"whiteboard\",\"notes\":[]}");
			admin.Write(() => Extensions.Change("화이트보드", true));
			Assert.Equal(5, admin.Read(() => Extensions.List()).Count(e => e.Enabled));
		}

		/// <summary>요청 하나를 받아 글자로 돌려주고 이 상태로 답한다. 이 PC 안에서만 받는다</summary>
		static Task<string> Receive(TcpListener server, string status)
		{
			return Task.Run(() =>
			{
				using (var client = server.AcceptTcpClient())
				using (var stream = client.GetStream())
				{
					stream.ReadTimeout = 10000;
					var bytes = new List<byte>();
					var buffer = new byte[4096];
					string text = "";
					int head = -1, length = 0;
					while (head < 0 || bytes.Count < head + length)
					{
						int count = stream.Read(buffer, 0, buffer.Length);
						if (count == 0) break;
						bytes.AddRange(buffer.Take(count));
						text = Encoding.UTF8.GetString(bytes.ToArray());
						if (head >= 0 || text.IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0) continue;
						head = text.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4;
						length = int.Parse(Header(text, "Content-Length"));
					}
					byte[] answer = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nLocation: http://127.0.0.1:1/\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
					stream.Write(answer, 0, answer.Length);
					return text;
				}
			});
		}

		static string Header(string request, string name)
		{
			return request.Split(new[] { "\r\n" }, StringSplitOptions.None).First(l => l.StartsWith(name + ": ", StringComparison.OrdinalIgnoreCase)).Substring(name.Length + 2);
		}

		WebhookDelivery Last(long hook) { return admin.Read(() => Webhooks.List()).Single(d => d.Webhook.Id == hook).Deliveries[0]; }

		[Test]
		public void WebhooksAreSignedAndRetried()
		{
			var server = new TcpListener(IPAddress.Loopback, 0);
			server.Start();
			string url = "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port + "/hook";
			bob.Refused(403, () => Webhooks.Create(url, new List<string> { Webhooks.Published }));
			admin.Refused(400, () => Webhooks.Create(url, new List<string> { "x" }));
			foreach (string bad in new[] { null, "ftp://a.kr/", "javascript:x", "http://u:p@a.kr/", "http://a b/" }) admin.Refused(400, () => Webhooks.Create(bad, new List<string> { Webhooks.Published }), bad);
			var made = admin.Write(() => Webhooks.Create(url, new List<string> { Webhooks.Published, Webhooks.Commented }));
			long hook = made.Webhook.Id;

			// 개인 공간과 제한한 문서는 알리지 않는다
			admin.Save(admin.Page(1, "개인 비밀"));
			long secret = admin.Page(space, "제한 비밀");
			admin.Write(() => Pages.Restrict(secret, PageTree.View, null));
			admin.Save(secret);
			Assert.Equal(0, admin.Read(() => Webhooks.List()).Single(d => d.Webhook.Id == hook).Deliveries.Count);

			long id = admin.Page(space, "웹훅 제목");
			admin.Save(id);
			// 다른 주소로 가라는 답을 따라가지 않고 실패로 본다
			var first = Receive(server, "302 Found");
			WebhookSender.Send();
			string request = first.Result;
			string body = request.Substring(request.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4);
			Assert.Equal(id, Json.Get(Json.Parse(body), "pageId"));
			Assert.Equal(1, Json.Int(Json.Parse(body), "version"));
			Assert.False(request.Contains("웹훅 제목"));
			Assert.Equal("sha256=" + WebhookSender.Sign(made.Secret, body), Header(request, "X-DIMPage-Signature"));
			var failed = Last(hook);
			Assert.Equal("응답 302", failed.LastError);
			Assert.Equal(1, failed.Attempts);
			Assert.Equal("PENDING", failed.Status);
			Assert.True(failed.NextAt > Clock.Now().AddSeconds(20) && failed.NextAt <= Clock.Now().AddSeconds(30));

			Work.Write(() => Work.Db.Execute("update webhook_delivery set next_at = ?", Clock.Now()));
			var second = Receive(server, "204 No Content");
			WebhookSender.Send();
			Assert.Equal(failed.EventId, Header(second.Result, "X-DIMPage-Event-Id"));
			Assert.Equal("DONE", Last(hook).Status);

			// 계속 실패하면 여섯 번까지 간격을 두 배씩 늘린다
			admin.Write(() => Comments.Add(id, null, "의견", null, null));
			for (int attempt = 1; attempt <= 6; attempt++)
			{
				var receive = Receive(server, "500 Error");
				WebhookSender.Send();
				receive.Wait();
				var delivery = Last(hook);
				Assert.Equal(attempt, delivery.Attempts);
				Assert.Equal(attempt < 6 ? "PENDING" : "FAILED", delivery.Status);
				if (attempt < 6) Assert.True(delivery.NextAt > Clock.Now().AddSeconds((30 << attempt - 1) - 10), "간격 " + attempt);
				Work.Write(() => Work.Db.Execute("update webhook_delivery set next_at = ?", Clock.Now()));
			}

			// 받는 곳이 없어도 멈추지 않고, 끄면 보내지 않은 알림을 버린다
			server.Stop();
			admin.Write(() => Comments.Add(id, null, "의견 2", null, null));
			WebhookSender.Send();
			Assert.True(Last(hook).LastError.StartsWith("연결 실패"));
			admin.Write(() => Webhooks.Enable(hook, false));
			Assert.Equal("FAILED", Last(hook).Status);
			admin.Write(() => Webhooks.Delete(hook));
			admin.Refused(404, () => Webhooks.Delete(hook));
		}

		[Test]
		public void SignatureMatchesKnownVector()
		{
			// RFC 4231 의 두 번째 시험값
			Assert.Equal("5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843", WebhookSender.Sign("Jefe", "what do ya want for nothing?"));
		}
	}
}
