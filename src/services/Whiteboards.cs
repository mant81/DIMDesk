using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DIMDesk
{
	/// <summary>화이트보드에서 채택한 메모를 다른 문서의 프로젝트 보드 항목으로 만든다</summary>
	static class Whiteboards
	{
		/// <summary>여러 번 불러도 작업은 하나만 만든다. date 는 2027-01-05 형식이거나 비운다</summary>
		public static Page CreateTask(long pageId, string noteId, long targetId, string owner, string date)
		{
			if (!string.IsNullOrEmpty(date) && !Regex.IsMatch(date, @"^[0-9]{4}-[0-9]{2}-[0-9]{2}\z")) throw ApiException.BadRequest("잘못된 요청입니다.");
			Pages.Editable(pageId);
			object note = Note(Pages.Row(pageId), noteId);
			if (Json.Str(note, "decision") != "채택" || Json.Str(note, "review") == "true") throw ApiException.BadRequest("채택한 메모만 작업으로 만들 수 있습니다. 재검토 중이면 먼저 결정하세요.");
			string source = pageId + ":" + noteId;
			foreach (var page in Work.Db.Query<Page>("select id, board from page where deleted = 0 and board is not null order by id"))
			{
				if (!Json.Items(Json.Parse(page.Board)).Any(t => Json.Str(t, "source") == source)) continue;
				if (page.Id == targetId) return Pages.Get(targetId);
				throw ApiException.Conflict("이미 다른 문서에 작업으로 연결한 메모입니다.");
			}
			Pages.Editable(targetId);
			var target = Pages.Row(targetId);
			var tasks = target.Board == null ? new List<object>() : Json.Parse(target.Board) as List<object>;
			if (tasks == null || target.Kind != "페이지" && target.Kind != BoardData.Live) throw ApiException.BadRequest("프로젝트 보드를 둘 수 있는 페이지를 고르세요.");
			string text = Json.Str(note, "text").Trim();
			tasks.Add(new Dictionary<string, object>
			{
				{ "title", text == "" ? "제목 없음" : text.Cut(200) }, { "status", 0L }, { "owner", (owner ?? "").Trim() }, { "date", date ?? "" }, { "source", source }
			});
			target.Board = Json.Write(tasks);
			target.EditedBy = Users.Current().Id;
			target.UpdatedAt = Clock.Now();
			Pages.UpdateDraft(target);
			Versions.Snapshot(targetId, Reason.LinkTask, null, null);
			return Pages.Get(targetId);
		}

		/// <summary>이 메모로 만든 작업이 있는 문서. 없거나 볼 수 없으면 null</summary>
		public static Page Linked(long pageId, string noteId)
		{
			string source = pageId + ":" + noteId;
			var ids = Work.Db.Column<long>("select id from page where board is not null and instr(board, ?) > 0 order by id", source);
			if (ids.Count == 0) return null;
			var tree = PageTree.Load();
			return ids.Where(id => tree.Alive(id) && tree.Role(id) != null).Select(Pages.Get)
				.FirstOrDefault(p => p.Board != null && Json.Items(Json.Parse(p.Board)).Any(t => Json.Str(t, "source") == source));
		}

		static object Note(Page page, string noteId)
		{
			object note = page.Board == null ? null : Json.Items(Json.Get(Json.Parse(page.Board), "notes")).FirstOrDefault(n => Json.Str(n, "id") == noteId);
			if (note == null) throw ApiException.NotFound("메모가 없습니다.");
			return note;
		}
	}
}
