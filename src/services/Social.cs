using System;
using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	class SocialState
	{
		public bool Watching { get; set; }
		public List<Reaction> Reactions { get; set; }
	}

	/// <summary>문서 구독과 반응. 읽을 수 있으면 쓸 수 있다</summary>
	static class Social
	{
		public static readonly string[] Emojis = { "👍", "❤️", "🎉", "👀" };

		static Db Db { get { return Work.Db; } }

		public static SocialState Get(long pageId)
		{
			Pages.Get(pageId);
			return new SocialState
			{
				Watching = Db.Scalar<long>("select count(*) from page_watch where user_id = ? and page_id = ?", Users.Current().Id, pageId) > 0,
				Reactions = Db.Query<Reaction>("select r.user_id, r.emoji, u.name from page_reaction r join app_user u on u.id = r.user_id where r.page_id = ? order by u.name", pageId)
			};
		}

		public static List<long> Watchers(params long[] pageIds) { return Db.Column<long>("select distinct user_id from page_watch where page_id in " + Db.In(pageIds)); }

		/// <summary>공간을 구독하면 그 안의 모든 문서 변경을 받는다</summary>
		public static void Watch(long pageId, bool on)
		{
			Pages.Get(pageId);
			long me = Users.Current().Id;
			Db.Execute("delete from page_watch where user_id = ? and page_id = ?", me, pageId);
			if (on) Db.Insert("insert into page_watch (user_id, page_id) values (?, ?)", me, pageId);
		}

		public static SocialState React(long pageId, string emoji, bool on)
		{
			Pages.Document(pageId);
			if (!Emojis.Contains(emoji)) throw ApiException.BadRequest("지원하지 않는 반응입니다.");
			long me = Users.Current().Id;
			Db.Execute("delete from page_reaction where page_id = ? and user_id = ? and emoji = ?", pageId, me, emoji);
			if (on) Db.Insert("insert into page_reaction (page_id, user_id, emoji) values (?, ?, ?)", pageId, me, emoji);
			return Get(pageId);
		}
	}

	/// <summary>같은 문서를 보고 있는 다른 사람. Block 은 커서가 있는 문단의 순서이며 편집하고 있지 않으면 null</summary>
	class Visitor
	{
		public long UserId { get; set; }
		public string Name { get; set; }
		public int? Block { get; set; }
	}

	/// <summary>지금 문서를 보고 있는 사람. 메모리에만 두며 신호가 끊기면 사라진다</summary>
	static class Presence
	{
		class Seen
		{
			public long PageId;
			public string Key;
			public Visitor Visitor;
			public DateTime At;
		}

		static readonly TimeSpan Life = TimeSpan.FromSeconds(35);
		static readonly List<Seen> All = new List<Seen>();

		/// <summary>내가 보고 있음을 알리고 다른 사람을 받는다. 35초 안에 다시 부른다. key 는 창의 이름</summary>
		public static List<Visitor> Visit(long pageId, int? block, string key = "")
		{
			Pages.Document(pageId);
			var me = Users.Current();
			lock (All)
			{
				All.RemoveAll(s => s.At + Life < DateTime.UtcNow || Is(s, pageId, me.Id, key));
				All.Add(new Seen { PageId = pageId, Key = key, At = DateTime.UtcNow, Visitor = new Visitor { UserId = me.Id, Name = me.Name, Block = block } });
			}
			return Others(pageId);
		}

		/// <summary>나를 뺀 사람. 창을 여러 개 연 사람은 마지막 신호를 쓴다. 권한은 Visit 이 확인한다</summary>
		public static List<Visitor> Others(long pageId)
		{
			long me = Users.Current().Id;
			lock (All)
			{
				return All.Where(s => s.PageId == pageId && s.Visitor.UserId != me && s.At + Life >= DateTime.UtcNow)
					.GroupBy(s => s.Visitor.UserId).Select(g => g.Last().Visitor).ToList();
			}
		}

		/// <summary>창을 닫는다. 같은 문서를 다른 창에서도 보고 있으면 이름은 남는다</summary>
		public static void Leave(long pageId, string key = "")
		{
			long me = Users.Current().Id;
			lock (All) All.RemoveAll(s => Is(s, pageId, me, key));
		}

		static bool Is(Seen seen, long pageId, long userId, string key) { return seen.PageId == pageId && seen.Visitor.UserId == userId && seen.Key == key; }
	}
}
