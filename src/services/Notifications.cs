using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	static class NoticeType
	{
		public const string Mention = "MENTION", Reply = "REPLY", Comment = "COMMENT", Update = "UPDATE", Assign = "ASSIGN";
	}

	/// <summary>댓글, 답글, 멘션, 문서 변경, 작업 지정 알림</summary>
	static class Notifications
	{
		static Db Db { get { return Work.Db; } }

		/// <summary>지금 읽을 수 있는 페이지의 알림만 돌려준다. 권한이 회수되면 제목과 내용도 보이지 않는다</summary>
		public static List<Notification> List()
		{
			var titles = Pages.Tree().ToDictionary(p => p.Id, p => p.Title);
			var list = Db.Query<Notification>("select n.*, u.name as actor, case when n.comment_id is null then coalesce(n.detail, '') when c.deleted then '' else c.content end as content "
				+ "from notification n left join page_comment c on c.id = n.comment_id left join app_user u on u.id = n.actor_id "
				+ "where n.user_id = ? order by n.created_at desc, n.id desc limit 200", Users.Current().Id).Where(n => titles.ContainsKey(n.PageId)).ToList();
			foreach (var notification in list) notification.PageTitle = titles[notification.PageId];
			return list;
		}

		public static int Unread() { return List().Count(n => !n.Seen); }

		/// <summary>null 이면 모두 읽음으로 바꾼다</summary>
		public static void Seen(long? id)
		{
			long me = Users.Current().Id;
			if (id == null) Db.Execute("update notification set seen = 1 where user_id = ? and seen = 0", me);
			else Db.Execute("update notification set seen = 1 where id = ? and user_id = ?", id, me);
		}

		/// <summary>문서 변경과 작업 지정을 읽을 수 있는 사람에게 알린다. 값은 알림에 보일 내용</summary>
		public static void SendPage(PageVersion version, string type, Dictionary<long, string> details)
		{
			if (details.Count == 0) return;
			long actor = Users.Current().Id;
			var readers = Pages.Readers(version.PageId);
			foreach (var pair in details.Where(d => d.Key != actor && readers.Contains(d.Key)))
			{
				string detail = pair.Value.Cut(300);
				// 읽지 않은 변경 알림이 있으면 새로 쌓지 않고 최신 버전으로 바꾼다
				if (type == NoticeType.Update && Db.Execute("update notification set actor_id = ?, version_no = ?, detail = ?, created_at = ? where user_id = ? and page_id = ? and type = ? and seen = 0",
					actor, version.VersionNo, detail, version.CreatedAt, pair.Key, version.PageId, type) > 0) continue;
				Db.Insert("insert into notification (user_id, actor_id, page_id, version_no, detail, type, created_at) values (?, ?, ?, ?, ?, ?, ?)",
					pair.Key, actor, version.PageId, version.VersionNo, detail, type, version.CreatedAt);
			}
		}

		/// <summary>읽을 수 있는 사람에게 댓글마다 한 번만 알린다</summary>
		public static void Send(Comment comment, Dictionary<long, string> reasons)
		{
			long actor = Users.Current().Id;
			var readers = Pages.Readers(comment.PageId);
			foreach (var pair in reasons.Where(r => r.Key != actor && readers.Contains(r.Key)))
			{
				if (Db.Scalar<long>("select count(*) from notification where user_id = ? and comment_id = ?", pair.Key, comment.Id) > 0) continue;
				Db.Insert("insert into notification (user_id, actor_id, page_id, comment_id, type, created_at) values (?, ?, ?, ?, ?, ?)",
					pair.Key, actor, comment.PageId, comment.Id, pair.Value, comment.UpdatedAt);
			}
		}
	}
}
