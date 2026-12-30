using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	class Person
	{
		public long Id { get; set; }
		public string Name { get; set; }
		public string LoginId { get; set; }
		public bool Enabled { get; set; }
		public bool Following { get; set; }
	}

	class Profile
	{
		public Person Person { get; set; }
		public List<Activity> Activity { get; set; }
	}

	/// <summary>사람 찾기, 팔로우, 활동. 활동은 보는 사람이 읽을 수 있는 문서의 것만 나온다</summary>
	static class People
	{
		const int Limit = 50;

		static Db Db { get { return Work.Db; } }

		public static List<Person> List()
		{
			var following = Following();
			return Users.All().Where(u => u.Enabled).Select(u => Make(u, following)).ToList();
		}

		public static Profile Profile(long id)
		{
			var user = Users.ById(id);
			if (user == null) throw ApiException.NotFound("사용자가 없습니다.");
			return new Profile { Person = Make(user, Following()), Activity = Activity(new List<long> { id }) };
		}

		/// <summary>팔로우한 사람들의 활동</summary>
		public static List<Activity> Feed() { return Activity(Following()); }

		/// <summary>팔로우를 끊어도 문서 구독은 그대로 둔다</summary>
		public static void Follow(long id, bool on)
		{
			long me = Users.Current().Id;
			if (me == id) throw ApiException.BadRequest("자신은 팔로우할 수 없습니다.");
			if (Users.ById(id) == null) throw ApiException.NotFound("사용자가 없습니다.");
			Db.Execute("delete from follow where user_id = ? and target_id = ?", me, id);
			if (on) Db.Insert("insert into follow (user_id, target_id) values (?, ?)", me, id);
		}

		static List<long> Following() { return Db.Column<long>("select target_id from follow where user_id = ?", Users.Current().Id); }

		static List<Activity> Activity(List<long> userIds)
		{
			var titles = Pages.Tree().Where(p => !p.Space).ToDictionary(p => p.Id, p => p.Title);
			string ids = Db.In(userIds);
			var list = Db.Query<Activity>("select author_id as user_id, page_id, 'VERSION' as type, null as comment_id, created_at from page_version where author_id in " + ids
				+ " union all select author_id, page_id, 'COMMENT', id, created_at from page_comment where deleted = 0 and author_id in " + ids
				+ " order by created_at desc limit 500").Where(a => titles.ContainsKey(a.PageId)).Take(Limit).ToList();
			foreach (var activity in list) activity.PageTitle = titles[activity.PageId];
			return list;
		}

		static Person Make(AppUser user, List<long> following)
		{
			return new Person { Id = user.Id, Name = user.Name, LoginId = user.LoginId, Enabled = user.Enabled, Following = following.Contains(user.Id) };
		}
	}
}
