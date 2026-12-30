using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	/// <summary>버전을 만든 이유</summary>
	static class Reason
	{
		public const string Save = "저장", Auto = "자동", BeforeDelete = "삭제 전", BeforeRestore = "복원 전", Restore = "복원", BeforeReplace = "교체 전",
			Replace = "첨부 교체", Rename = "이름 변경", Copy = "복사", LinkTask = "작업 연결", Task = "작업 상태", Import = "가져오기";
	}

	/// <summary>문서 이력</summary>
	static class Versions
	{
		/// <summary>고치기 직전 상태를 남기는 이유. 새 내용이 아니므로 알리지 않는다</summary>
		static readonly string[] Quiet = { Reason.BeforeDelete, Reason.BeforeRestore, Reason.BeforeReplace, Reason.Copy, Reason.Import };
		const int NoteLimit = 200;

		static Db Db { get { return Work.Db; } }

		/// <summary>본문과 보드를 뺀 목록. 최신이 앞에 온다</summary>
		public static List<PageVersion> List(long pageId)
		{
			Pages.Document(pageId);
			return Db.Query<PageVersion>("select id, page_id, version_no, reason, from_no, title, author, author_id, co_authors, note, created_at from page_version where page_id = ? order by version_no desc", pageId);
		}

		public static PageVersion Get(long pageId, int versionNo)
		{
			Pages.Document(pageId);
			var version = One(pageId, versionNo);
			if (version == null) throw ApiException.NotFound("버전이 없습니다.");
			version.Files = version.FileList().Select(Files.Row).Where(f => f != null).ToList();
			return version;
		}

		static PageVersion One(long pageId, int versionNo) { return Db.One<PageVersion>("select * from page_version where page_id = ? and version_no = ?", pageId, versionNo); }

		/// <summary>권한을 보지 않고 마지막 버전을 읽는다. 없으면 null</summary>
		public static PageVersion Latest(long pageId) { return Db.One<PageVersion>("select * from page_version where page_id = ? order by version_no desc limit 1", pageId); }

		/// <summary>문서마다 마지막 버전. 권한은 부르는 쪽이 확인한다</summary>
		public static Dictionary<long, PageVersion> AllLatest(bool content = true)
		{
			return Db.Query<PageVersion>("select " + (content ? "v.*" : "v.page_id, v.version_no, v.title, v.created_at") + " from page_version v join (select page_id, max(version_no) as latest_no from page_version group by page_id) m "
				+ "on m.page_id = v.page_id and m.latest_no = v.version_no").ToDictionary(v => v.PageId);
		}

		/// <summary>저장 버튼, 페이지를 벗어날 때, 보드 삭제 직전에 부른다. 바뀐 것이 없으면 마지막 버전을 그대로 돌려준다</summary>
		public static PageVersion Save(long pageId, string reason, string note)
		{
			string why = reason ?? Reason.Save;
			if (why != Reason.Save && why != Reason.Auto && why != Reason.BeforeDelete) throw ApiException.BadRequest("저장 사유가 올바르지 않습니다.");
			Pages.Editable(pageId);
			string text = note.Blank() ? null : note.Trim();
			if (text != null && text.Length > NoteLimit) throw ApiException.BadRequest("변경 사유는 " + NoteLimit + "자까지 입력할 수 있습니다.");
			return Snapshot(pageId, why, null, text);
		}

		/// <summary>초안을 먼저 저장하고 같은 트랜잭션에서 이력을 남긴다</summary>
		public static PageVersion SaveWithDraft(long pageId, string reason, string note, string title, string content, object board, long revision)
		{
			Pages.SaveDraft(pageId, title, content, board, revision);
			return Save(pageId, reason, note);
		}

		/// <summary>지금 상태를 이력에 남긴다. 권한은 부르는 쪽이 확인한다</summary>
		public static PageVersion Snapshot(long pageId, string reason, int? fromNo, string note)
		{
			var page = Pages.Row(pageId);
			string fileIds = FileIds(pageId);
			var last = Latest(pageId);
			if (last != null && Matches(last, page, fileIds))
			{
				DeleteEditors(pageId);
				return last;
			}
			var me = Users.Current();
			string others = string.Join(", ", Editors(pageId, me.Id));
			var version = new PageVersion
			{
				PageId = pageId,
				VersionNo = last == null ? 1 : last.VersionNo + 1,
				Reason = reason,
				FromNo = fromNo,
				Title = page.Title,
				Content = page.Content,
				Board = page.Board,
				FileIds = fileIds,
				Note = note,
				Author = me.Name,
				AuthorId = me.Id,
				CoAuthors = others == "" ? null : others.Cut(500),
				CreatedAt = Clock.Now()
			};
			DeleteEditors(pageId);
			version.Id = Db.Insert("insert into page_version (page_id, version_no, reason, from_no, title, content, board, file_ids, author, author_id, co_authors, note, created_at) "
				+ "values (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)", version.PageId, version.VersionNo, version.Reason, version.FromNo, version.Title, version.Content, version.Board,
				version.FileIds, version.Author, version.AuthorId, version.CoAuthors, version.Note, version.CreatedAt);
			if (!Quiet.Contains(reason)) Publisher.Published(page, last, version);
			return version;
		}

		static string FileIds(long pageId) { return string.Join(",", Db.Column<string>("select id from attachment where page_id = ? and deleted = 0 order by id", pageId)); }

		static void DeleteEditors(long pageId) { Db.Execute("delete from page_editor where page_id = ?", pageId); }

		/// <summary>마지막 버전 뒤로 고친 다른 사람의 이름</summary>
		public static List<string> Editors(long pageId, long exceptId)
		{
			return Db.Column<string>("select u.name from page_editor e join app_user u on u.id = e.user_id where e.page_id = ? and e.user_id <> ? order by u.id", pageId, exceptId);
		}

		/// <summary>저장하지 않은 초안이 없는지. 버전이 하나도 없으면 false</summary>
		public static bool IsSaved(Page page)
		{
			var last = Latest(page.Id);
			return last != null && Matches(last, page, FileIds(page.Id));
		}

		/// <summary>지금 상태를 남긴 뒤 지난 버전의 내용으로 되돌리고 새 버전을 만든다</summary>
		public static PageVersion Restore(long pageId, int versionNo)
		{
			Pages.Editable(pageId);
			var past = Get(pageId, versionNo);
			Snapshot(pageId, Reason.BeforeRestore, null, null);
			Apply(Pages.Row(pageId), past);
			return Snapshot(pageId, Reason.Restore, versionNo, null);
		}

		/// <summary>저장하지 않은 초안을 버리고 마지막 버전으로 되돌린다. 목록을 본 뒤 초안이 바뀌었으면 409</summary>
		public static Page DiscardDraft(long pageId, long revision)
		{
			Pages.Editable(pageId);
			var page = Pages.Row(pageId);
			if (page.Revision != revision) throw ApiException.Conflict("그 사이 초안이 바뀌었습니다. 다시 확인하세요.");
			var last = Latest(pageId);
			if (last == null) throw ApiException.BadRequest("저장한 버전이 없는 문서입니다. 필요 없으면 휴지통으로 옮기세요.");
			Apply(page, last);
			DeleteEditors(pageId);
			return Pages.Get(pageId);
		}

		static void Apply(Page page, PageVersion past)
		{
			page.Title = past.Title;
			page.Content = past.Content;
			page.Board = past.Board;
			page.UpdatedAt = Clock.Now();
			Pages.UpdateDraft(page);
			var wanted = past.FileList();
			foreach (var file in Files.ByPage(page.Id).Where(f => !wanted.Contains(f.Id))) Files.UpdateDeleted(file.Id, true);
			foreach (string id in wanted) Files.UpdateDeleted(id, false);
		}

		/// <summary>이 버전이 지금 초안과 같은지</summary>
		public static bool Matches(PageVersion version, Page page, string fileIds)
		{
			return version.Title == page.Title && version.Content == page.Content && version.Board == page.Board && version.FileIds == fileIds;
		}

		/// <summary>
		/// 지난 버전을 되돌릴 수 없게 지운다. 복원은 편집자도 하지만 삭제는 팀 관리자(개인 페이지는 주인)만 한다.
		/// 최신 버전은 독자가 보는 내용이고 다음 번호의 기준이므로 지우지 않는다. 그래서 지운 번호가 다시 쓰이지 않는다
		/// </summary>
		public static void Erase(long pageId, int versionNo)
		{
			if (Pages.Document(pageId).Role != Role.MANAGER) throw ApiException.Forbidden("팀 관리자만 버전을 삭제할 수 있습니다.");
			Pages.Editable(pageId);
			var page = Pages.Row(pageId);
			var version = One(pageId, versionNo);
			if (version == null) throw ApiException.NotFound("버전이 없습니다.");
			if (Latest(pageId).VersionNo == versionNo) throw ApiException.BadRequest("최신 버전은 삭제할 수 없습니다.");
			Db.Execute("delete from page_version where page_id = ? and version_no = ?", pageId, versionNo);
			var unused = version.FileList().Where(id => Unused(page, id)).ToList();
			foreach (string id in unused) Db.Execute("delete from attachment where id = ?", id);
			Audit.Record("버전 삭제", "문서 #" + pageId + " v" + versionNo, version.Reason + ", " + version.Author + ", " + Clock.Text(Clock.Local(version.CreatedAt)), null);
			// DB 가 확정된 뒤에 파일을 지워, 실패해서 되돌아가도 파일이 남게 한다
			Db.AfterCommit(() => Files.Erase(unused));
		}

		/// <summary>문서에서 뺀 첨부이고 남은 버전과 본문 어디에서도 쓰지 않는지</summary>
		static bool Unused(Page page, string fileId)
		{
			var file = Files.Row(fileId);
			return file != null && file.Deleted && !page.Content.Contains(fileId)
				&& Db.Scalar<long>("select count(*) from page_version where page_id = ? and (instr(file_ids, ?) > 0 or instr(content, ?) > 0)", page.Id, fileId, fileId) == 0;
		}
	}
}
