using System;
using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	class Draft
	{
		public long PageId { get; set; }
		public string Title { get; set; }
		public string Text { get; set; }
		/// <summary>EDIT: 이어서 쓴다. READ: 편집 권한이 사라져 읽기만 한다</summary>
		public string State { get; set; }
		/// <summary>한 번도 저장하지 않은 문서이면 null</summary>
		public int? VersionNo { get; set; }
		public long Revision { get; set; }
		public DateTime UpdatedAt { get; set; }
		/// <summary>함께 고친 사람</summary>
		public List<string> Others { get; set; }
	}

	/// <summary>내가 고쳤지만 아직 버전으로 저장하지 않은 문서. 폐기는 Versions.DiscardDraft</summary>
	static class Drafts
	{
		public static List<Draft> List()
		{
			var tree = PageTree.Load();
			long me = Users.Current().Id;
			var latest = Versions.AllLatest();
			var files = Work.Db.Query<Attachment>("select id, page_id from attachment where deleted = 0 order by id").ToLookup(f => f.PageId, f => f.Id);
			return Work.Db.Query<Page>("select * from page where space = 0 and (coalesce(edited_by, author_id) = ? or id in (select page_id from page_editor where user_id = ?)) "
					+ "order by updated_at desc, id desc", me, me)
				.Where(p => tree.Alive(p.Id) && tree.Role(p.Id) != null && !tree.Archived(p.Id))
				.Select(p =>
				{
					PageVersion last;
					latest.TryGetValue(p.Id, out last);
					return Make(p, tree.CanEdit(p.Id), last, string.Join(",", files[p.Id]), me);
				}).Where(d => d != null).ToList();
		}

		static Draft Make(Page page, bool canEdit, PageVersion last, string fileIds, long me)
		{
			bool empty = page.Title == "" && page.Content == "" && page.Board == null && fileIds == "";
			if (last == null ? empty : Versions.Matches(last, page, fileIds)) return null;
			return new Draft
			{
				PageId = page.Id,
				Title = page.Title,
				Text = Html.Fragment(page.Content).InnerText(),
				State = canEdit ? "EDIT" : "READ",
				VersionNo = last == null ? (int?)null : last.VersionNo,
				Revision = page.Revision,
				UpdatedAt = page.UpdatedAt,
				Others = Versions.Editors(page.Id, me)
			};
		}
	}
}
