using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	/// <summary>
	/// 한 시점의 전체 트리와 한 사용자의 역할. 공간 역할이 상한이고, 상위와 자신의 제한을 모두 적용한다
	/// </summary>
	sealed class PageTree
	{
		public const string View = "VIEW", Edit = "EDIT";
		static readonly Dictionary<long, bool> None = new Dictionary<long, bool>();

		readonly Dictionary<long, Page> byId;
		readonly Dictionary<long, Dictionary<long, bool>> permissions;
		readonly long userId;
		readonly Dictionary<long, Role> spaceRoles;

		PageTree(Dictionary<long, Page> byId, Dictionary<long, Dictionary<long, bool>> permissions, long userId)
		{
			this.byId = byId;
			this.permissions = permissions;
			this.userId = userId;
			spaceRoles = SpaceRoles();
		}

		public static PageTree Load() { return Load(Users.Current().Id); }

		/// <summary>사용자 없이 도는 정리 작업용. 아무 역할도 없다</summary>
		public static PageTree System() { return Load(-1); }

		static PageTree Load(long userId)
		{
			var pages = Work.Db.Query<Page>("select id, parent_id, space, owner_id, author_id, restriction, sort_order, title, kind, deleted, deleted_at, archived, revision, created_at, updated_at from page order by id");
			var permissions = Work.Db.Query<PagePermission>("select * from page_permission").GroupBy(p => p.PageId)
				.ToDictionary(g => g.Key, g => g.ToDictionary(p => p.UserId, p => p.CanEdit));
			return new PageTree(pages.ToDictionary(p => p.Id), permissions, userId);
		}

		Dictionary<long, Role> SpaceRoles()
		{
			// 직접 받은 역할과 그룹 역할 중 큰 것을 쓴다
			var roles = Members.ByUser(userId).GroupBy(m => m.SpaceId).ToDictionary(g => g.Key, g => g.Max(m => m.Role));
			// 개인 공간은 주인만 쓴다. 소속 정보가 있어도 남에게 열지 않는다
			foreach (var page in byId.Values.Where(p => p.OwnerId != null))
			{
				if (page.OwnerId == userId) roles[page.Id] = DIMDesk.Role.MANAGER;
				else roles.Remove(page.Id);
			}
			return roles;
		}

		/// <summary>같은 트리에서 다른 사용자의 역할을 본다</summary>
		public PageTree As(long otherId) { return new PageTree(byId, permissions, otherId); }

		/// <summary>없으면 null</summary>
		public Page Page(long id)
		{
			Page page;
			return byId.TryGetValue(id, out page) ? page : null;
		}

		public List<Page> Pages() { return byId.Values.ToList(); }

		/// <summary>자신부터 맨 위까지</summary>
		IEnumerable<Page> Up(long id)
		{
			for (var page = Page(id); page != null; page = page.ParentId == null ? null : Page(page.ParentId.Value)) yield return page;
		}

		public Page Root(long id) { return Up(id).Last(); }

		/// <summary>자신과 상위가 모두 휴지통에 없는지</summary>
		public bool Alive(long id)
		{
			var path = Up(id).ToList();
			return path.Count > 0 && path.Last().ParentId == null && !path.Any(p => p.Deleted);
		}

		/// <summary>자신이나 상위를 보관했는지</summary>
		public bool Archived(long id) { return Up(id).Any(p => p.Archived); }

		public bool Inside(long id, long ancestorId) { return Up(id).Any(p => p.Id == ancestorId); }

		/// <summary>볼 수 없으면 null. 팀 관리자에게는 페이지 제한을 적용하지 않아 아무도 못 여는 페이지가 생기지 않는다</summary>
		public Role? Role(long id)
		{
			Role role;
			if (!spaceRoles.TryGetValue(Root(id).Id, out role)) return null;
			if (role == DIMDesk.Role.MANAGER) return role;
			bool edit = role >= DIMDesk.Role.EDITOR;
			foreach (var page in Up(id).Where(p => p.ParentId != null && p.Restriction != null))
			{
				bool canEdit, known = Permissions(page.Id).TryGetValue(userId, out canEdit);
				if (!known && page.Restriction == View) return null;
				if (!canEdit) edit = false;
			}
			return edit ? DIMDesk.Role.EDITOR : DIMDesk.Role.VIEWER;
		}

		public bool CanEdit(long id) { return Role(id) >= DIMDesk.Role.EDITOR; }

		/// <summary>제한에 넣은 사용자와 편집 여부</summary>
		public Dictionary<long, bool> Permissions(long id)
		{
			Dictionary<long, bool> found;
			return permissions.TryGetValue(id, out found) ? found : None;
		}
	}
}
