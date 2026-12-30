using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	/// <summary>댓글과 답글. 페이지를 읽을 수 있으면 뷰어도 쓸 수 있다</summary>
	static class Comments
	{
		const int Limit = 5000, QuoteLimit = 500;
		const string Select = "select c.*, u.name as author from page_comment c left join app_user u on u.id = c.author_id ";

		static Db Db { get { return Work.Db; } }

		/// <summary>삭제한 댓글은 답글이 남아 있을 때만 내용 없이 준다</summary>
		public static List<Comment> List(long pageId)
		{
			Pages.Document(pageId);
			var all = Db.Query<Comment>(Select + "where c.page_id = ? order by c.id", pageId);
			var list = all.Where(c => !c.Deleted || all.Any(r => r.ParentId == c.Id && !r.Deleted)).ToList();
			foreach (var comment in list.Where(c => c.Deleted))
			{
				comment.Content = "";
				comment.Quote = null;
				comment.Author = null;
			}
			return list;
		}

		public static Comment Add(long pageId, long? parentId, string content, string quote, List<long> mentions)
		{
			var page = Pages.Document(pageId);
			var parent = parentId == null ? null : Find(parentId.Value);
			if (parent != null && (parent.PageId != pageId || parent.ParentId != null || parent.Deleted)) throw ApiException.BadRequest("답글을 달 수 없는 댓글입니다.");
			var now = Clock.Now();
			long id = Db.Insert("insert into page_comment (page_id, parent_id, author_id, content, quote, created_at, updated_at) values (?, ?, ?, ?, ?, ?, ?)",
				pageId, parentId, Users.Current().Id, Text(content), quote.Blank() ? null : quote.Trim().Cut(QuoteLimit), now, now);
			var comment = Find(id);

			var reasons = Mentions(mentions);
			if (parent != null && !reasons.ContainsKey(parent.AuthorId.Value)) reasons[parent.AuthorId.Value] = NoticeType.Reply;
			if (page.AuthorId != null && !reasons.ContainsKey(page.AuthorId.Value)) reasons[page.AuthorId.Value] = NoticeType.Comment;
			Notifications.Send(comment, reasons);
			Webhooks.Enqueue(Webhooks.Commented, pageId, new Dictionary<string, object> { { "commentId", id } });
			return comment;
		}

		/// <summary>자기 댓글만 고친다. 새로 멘션한 사람에게만 알린다</summary>
		public static Comment Edit(long id, string content, List<long> mentions)
		{
			var comment = Readable(id);
			if (!Mine(comment)) throw ApiException.Forbidden("자기 댓글만 고칠 수 있습니다.");
			comment.Content = Text(content);
			Save(comment);
			Notifications.Send(comment, Mentions(mentions));
			return comment;
		}

		/// <summary>해결 표시. 댓글을 쓴 사람과 편집할 수 있는 사람이 바꾼다</summary>
		public static Comment Resolve(long id, bool resolved)
		{
			var comment = Readable(id);
			if (comment.ParentId != null) throw ApiException.BadRequest("답글은 해결로 표시할 수 없습니다.");
			if (!Mine(comment) && !Pages.Document(comment.PageId).CanEdit()) throw ApiException.Forbidden("해결로 바꿀 권한이 없습니다.");
			comment.Resolved = resolved;
			Save(comment);
			return comment;
		}

		/// <summary>쓴 사람과 팀 관리자가 지운다</summary>
		public static void Delete(long id)
		{
			var comment = Readable(id);
			if (!Mine(comment) && Pages.Document(comment.PageId).Role != Role.MANAGER) throw ApiException.Forbidden("댓글을 지울 권한이 없습니다.");
			comment.Deleted = true;
			Save(comment);
		}

		static void Save(Comment comment)
		{
			comment.UpdatedAt = Clock.Now();
			Db.Execute("update page_comment set content = ?, resolved = ?, deleted = ?, updated_at = ? where id = ?",
				comment.Content, comment.Resolved, comment.Deleted, comment.UpdatedAt, comment.Id);
		}

		static bool Mine(Comment comment) { return comment.AuthorId == Users.Current().Id; }

		static Comment Readable(long id)
		{
			var comment = Find(id);
			Pages.Document(comment.PageId);
			if (comment.Deleted) throw ApiException.NotFound("댓글이 없습니다.");
			return comment;
		}

		static Comment Find(long id)
		{
			var comment = Db.One<Comment>(Select + "where c.id = ?", id);
			if (comment == null) throw ApiException.NotFound("댓글이 없습니다.");
			return comment;
		}

		static Dictionary<long, string> Mentions(List<long> ids) { return (ids ?? new List<long>()).Distinct().ToDictionary(id => id, id => NoticeType.Mention); }

		static string Text(string content)
		{
			if (content.Blank() || content.Length > Limit) throw ApiException.BadRequest("댓글은 1~" + Limit + "자로 입력하세요.");
			return content.Trim();
		}
	}
}
