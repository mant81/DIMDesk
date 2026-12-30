using System.Collections.Generic;

namespace DIMDesk
{
	class TemplateLibrary
	{
		public List<UserTemplate> Templates { get; set; }
		public List<string> Favorites { get; set; }
	}

	/// <summary>내 템플릿과 양식 즐겨찾기. 본인만 볼 수 있다</summary>
	static class Templates
	{
		static Db Db { get { return Work.Db; } }

		public static TemplateLibrary Library()
		{
			long me = Users.Current().Id;
			return new TemplateLibrary
			{
				Templates = Db.Query<UserTemplate>("select * from user_template where user_id = ? order by id", me),
				Favorites = Db.Column<string>("select form_id from template_favorite where user_id = ?", me)
			};
		}

		public static UserTemplate Add(string title, string html)
		{
			string content = Sanitizer.Clean(html);
			if (content == "") throw ApiException.BadRequest("본문에 내용을 먼저 작성하세요.");
			if (title.Blank() || title.Length > 500) throw ApiException.BadRequest("제목은 1~500자로 입력하세요.");
			var template = new UserTemplate { UserId = Users.Current().Id, Title = title.Trim(), Html = content, CreatedAt = Clock.Now() };
			template.Id = Db.Insert("insert into user_template (user_id, title, html, created_at) values (?, ?, ?, ?)", template.UserId, template.Title, template.Html, template.CreatedAt);
			return template;
		}

		public static void Delete(long id)
		{
			long me = Users.Current().Id;
			if (Db.Execute("delete from user_template where id = ? and user_id = ?", id, me) == 0) throw ApiException.NotFound("템플릿이 없습니다.");
			DeleteFavorite(me, "mine-" + id);
		}

		/// <summary>내 템플릿의 양식 ID 는 mine-번호</summary>
		public static void Favorite(string formId, bool favorite)
		{
			if (formId.Blank() || formId.Length > 200) throw ApiException.BadRequest("양식 ID가 올바르지 않습니다.");
			long me = Users.Current().Id;
			DeleteFavorite(me, formId);
			if (favorite) Db.Insert("insert into template_favorite (user_id, form_id) values (?, ?)", me, formId);
		}

		static void DeleteFavorite(long userId, string formId) { Db.Execute("delete from template_favorite where user_id = ? and form_id = ?", userId, formId); }
	}
}
