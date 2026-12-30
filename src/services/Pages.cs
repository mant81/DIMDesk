using System;
using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	/// <summary>페이지 제한에 넣는 사람</summary>
	class Grant
	{
		public long UserId { get; set; }
		public bool CanEdit { get; set; }
	}

	/// <summary>페이지를 볼 수 있는 사람과 역할. 볼 수 없으면 Role 이 null</summary>
	class Reader
	{
		public long UserId { get; set; }
		public string LoginId { get; set; }
		public string Name { get; set; }
		public Role? Role { get; set; }
	}

	class Access
	{
		public string Restriction { get; set; }
		public List<Grant> Grants { get; set; }
		public List<Reader> People { get; set; }
	}

	/// <summary>문서와 공간. 모든 메서드는 Work.Read 또는 Work.Write 안에서 부른다</summary>
	static class Pages
	{
		public const string Blog = "블로그";
		public static readonly string[] Kinds = { "페이지", BoardData.Live, "화이트보드", "데이터베이스", "스마트 링크", "폴더", Blog };
		const int TitleLimit = 500, LabelLimit = 50;

		static Db Db { get { return Work.Db; } }

		// ---- 읽기 ----

		/// <summary>읽을 수 있고 휴지통에 없는 페이지 트리. 본문은 넣지 않는다</summary>
		public static List<Page> Tree() { return Alive(false); }

		/// <summary>content 가 false 이면 본문과 보드를 읽지 않는다. 트리는 자주 읽는다</summary>
		static List<Page> Alive(bool content = true)
		{
			var tree = PageTree.Load();
			return Visible(tree, content).Where(p => tree.Alive(p.Id)).ToList();
		}

		/// <summary>읽을 수 있는 전체 페이지와 본문. 휴지통 항목은 고칠 수 있을 때만 준다. 내 개인 공간이 맨 앞에 온다</summary>
		public static List<Page> All() { return Visible(PageTree.Load()); }

		/// <summary>읽을 수 있고 휴지통과 보관함에 없는 문서와 본문</summary>
		public static List<Page> Active() { return Alive().Where(p => !p.Space && !p.Frozen).ToList(); }

		const string Light = "id, parent_id, space, title, kind, deleted, revision, created_at, updated_at, owner_id, sort_order, author_id, restriction, edited_by, archived, deleted_at";

		static List<Page> Visible(PageTree tree, bool content = true)
		{
			var user = Users.Current();
			var list = Db.Query<Page>("select " + (content ? "*" : Light) + " from page order by id").Where(p => tree.Role(p.Id) != null && (tree.Alive(p.Id) || tree.CanEdit(p.Id))).ToList();
			Describe(list, tree, user, content);
			return list.OrderBy(p => p.OwnerId != user.Id).ThenBy(p => p.SortOrder).ThenBy(p => p.Id).ToList();
		}

		/// <summary>역할, 즐겨찾기, 라벨, 작성자를 채우고, 뷰어에게는 저장 전 초안 대신 마지막 버전을 준다</summary>
		static void Describe(List<Page> list, PageTree tree, AppUser user, bool content = true)
		{
			var favorites = new HashSet<long>(Db.Column<long>("select page_id from favorite where user_id = ?", user.Id));
			var names = Users.Names();
			var labels = Db.Query<PageLabel>("select * from page_label order by name").ToLookup(l => l.PageId, l => l.Name);
			foreach (var page in list)
			{
				page.Role = tree.Role(page.Id);
				page.Frozen = tree.Archived(page.Id);
				page.Favorite = favorites.Contains(page.Id);
				page.Labels = labels[page.Id].ToList();
				string author = null;
				if (page.AuthorId != null) names.TryGetValue(page.AuthorId.Value, out author);
				page.Author = author;
			}
			var published = list.Where(PublishedOnly).ToList();
			if (published.Count == 0) return;
			// 문서 하나를 열 때마다 모든 문서의 버전을 읽지 않는다
			var latest = published.Count > 1 ? Versions.AllLatest(content) : new Dictionary<long, PageVersion> { { published[0].Id, Versions.Latest(published[0].Id) } };
			foreach (var page in published)
			{
				PageVersion version;
				latest.TryGetValue(page.Id, out version);
				page.Title = version == null ? "" : version.Title;
				page.Content = !content ? null : version == null ? "" : version.Content;
				page.Board = version == null ? null : version.Board;
				page.UpdatedAt = version == null ? page.CreatedAt : version.CreatedAt;
			}
		}

		/// <summary>라이브 문서는 저장 단계가 없어 뷰어도 지금 내용을 본다</summary>
		static bool PublishedOnly(Page page) { return page.Role == Role.VIEWER && !page.Space && page.Kind != BoardData.Live; }

		/// <summary>읽을 수 있는 페이지. 상위가 삭제됐거나 권한이 없으면 없는 것으로 본다</summary>
		public static Page Get(long id)
		{
			var tree = PageTree.Load();
			if (tree.Page(id) == null || !tree.Alive(id) || tree.Role(id) == null) throw ApiException.NotFound("페이지가 없습니다.");
			var page = Row(id);
			Describe(new List<Page> { page }, tree, Users.Current());
			return page;
		}

		/// <summary>권한을 보지 않고 지금 초안을 그대로 읽는다. 서비스가 권한을 확인한 뒤에 쓴다</summary>
		public static Page Row(long id) { return Db.One<Page>("select * from page where id = ?", id); }

		/// <summary>읽을 수 있는 문서(공간 제외)</summary>
		public static Page Document(long id)
		{
			var page = Get(id);
			if (page.Space) throw ApiException.BadRequest("공간에는 내용을 저장할 수 없습니다.");
			return page;
		}

		/// <summary>고칠 수 있는 문서</summary>
		public static Page Editable(long id)
		{
			var page = Document(id);
			RequireEdit(page);
			return page;
		}

		/// <summary>하위 콘텐츠를 넣을 수 있는 공간이나 문서인지</summary>
		public static void RequireEditable(long id) { RequireEdit(Get(id)); }

		static void RequireEdit(Page page)
		{
			if (!page.CanEdit()) throw ApiException.Forbidden("편집 권한이 없습니다.");
			if (page.Frozen) throw ApiException.Conflict("보관한 문서입니다. 고치려면 먼저 보관을 해제하세요.");
		}

		/// <summary>
		/// 열린 화면이 다시 읽을지 정하는 번호. 자주 부르므로 권한은 보지 않는다.
		/// 내용이 없으며, 화면은 번호가 바뀌면 권한 검사를 거쳐 다시 읽는다
		/// </summary>
		public static PageState State(long id)
		{
			var state = Db.One<PageState>("select p.id, p.revision, p.deleted, p.archived, "
				+ "(select coalesce(max(v.version_no), 0) from page_version v where v.page_id = p.id) as version, "
				+ "(select count(*) || '-' || coalesce(sum(a.deleted), 0) from attachment a where a.page_id = p.id) as files "
				+ "from page p where p.id = ?", id);
			if (state == null) throw ApiException.NotFound("페이지가 없습니다.");
			return state;
		}

		/// <summary>제목, 본문, 보드 항목, 첨부 이름, 라벨에서 찾고 제목이 맞는 것을 앞에 둔다</summary>
		public static List<Page> Search(string query, long? spaceId, long? authorId, string label)
		{
			string word = query == null ? "" : query.Trim().ToLowerInvariant();
			if (word == "" && spaceId == null && authorId == null && label == null) return new List<Page>();
			var tree = PageTree.Load();
			var files = Db.Query<Attachment>("select * from attachment where deleted = 0").ToLookup(a => a.PageId, a => a.Name);
			return Active()
				.Where(p => spaceId == null || tree.Root(p.Id).Id == spaceId)
				.Where(p => authorId == null || p.AuthorId == authorId)
				.Where(p => label == null || p.Labels.Contains(label))
				.Where(p => string.Join(" ", p.Title, Html.Fragment(p.Content).InnerText(), p.Board == null ? "" : BoardData.Text(Json.Parse(p.Board)),
					string.Join(" ", files[p.Id]), string.Join(" ", p.Labels)).ToLowerInvariant().Contains(word))
				.OrderBy(p => !p.Title.ToLowerInvariant().Contains(word)).Select(DropContent).ToList();
		}

		static Page DropContent(Page page)
		{
			page.Content = null;
			page.Board = null;
			return page;
		}

		// ---- 공간 ----

		/// <summary>관리할 수 있는 팀스페이스</summary>
		static void RequireManaged(long id)
		{
			var space = Get(id);
			if (!space.Space || space.OwnerId != null) throw ApiException.NotFound("공간이 없습니다.");
			if (space.Role != Role.MANAGER) throw ApiException.Forbidden("팀 관리자만 할 수 있습니다.");
		}

		public static Page CreateSpace(string name)
		{
			long id = Insert(null, true, SpaceName(name), "페이지", null);
			Members.Insert(id, Users.Current().Id, Role.MANAGER);
			return Get(id);
		}

		public static Page RenameSpace(long id, string name)
		{
			RequireManaged(id);
			UpdateTitle(id, SpaceName(name));
			return Get(id);
		}

		public static void DeleteSpace(long id)
		{
			RequireManaged(id);
			UpdateDeleted(id, true);
			Audit.Record("공간 휴지통 이동", "공간 #" + id, null, null);
		}

		static string SpaceName(string name)
		{
			if (name.Blank()) throw ApiException.BadRequest("이름을 입력하세요.");
			return Title(name.Trim());
		}

		// ---- 문서 ----

		public static Page Create(long parentId, string title, string kind)
		{
			string type = kind ?? "페이지";
			if (!Kinds.Contains(type)) throw ApiException.BadRequest("지원하지 않는 종류입니다.");
			Extensions.Require(type);
			RequireParent(Get(parentId), type);
			return Get(Insert(parentId, false, Title(title), type, null));
		}

		/// <summary>블로그 글은 공간 바로 아래에만 두고, 글 아래에는 다른 콘텐츠를 두지 않는다</summary>
		static void RequireParent(Page parent, string kind)
		{
			RequireEdit(parent);
			if (parent.Kind == Blog || kind == Blog && !parent.Space) throw ApiException.BadRequest("블로그 글은 공간에만 넣을 수 있습니다.");
		}

		/// <summary>보관하면 하위까지 목록과 검색에서 빠지고 고칠 수 없다. 내용과 이력은 그대로다</summary>
		public static Page Archive(long id, bool archived)
		{
			var page = Document(id);
			if (archived) RequireEdit(page);
			else if (!page.CanEdit()) throw ApiException.Forbidden("편집 권한이 없습니다.");
			else if (!page.Archived) throw ApiException.BadRequest("상위 문서의 보관을 해제하세요.");
			Db.Execute("update page set archived = ? where id = ?", archived, id);
			return Get(id);
		}

		/// <summary>원본 바로 뒤에 사본을 만든다. 제한과 라벨도 옮겨 사본이 더 넓게 공개되지 않게 한다. 첨부까지 복사하려면 PageCopy 를 쓴다</summary>
		public static Page Copy(long id)
		{
			var source = Document(id);
			Extensions.Require(source.Kind);
			RequireEdit(Get(source.ParentId.Value));
			const string suffix = " 사본";
			string name = source.Title.Cut(TitleLimit - suffix.Length) + suffix;
			long copyId = Insert(source.ParentId, false, name.Trim(), source.Kind, source.Restriction);
			var grants = new Dictionary<long, bool>(PageTree.Load().Permissions(id));
			// 편집만 제한된 문서를 복사한 사람도 자기 사본은 고칠 수 있어야 한다
			long me = Users.Current().Id;
			if (source.Restriction != null && !grants.ContainsKey(me)) grants[me] = true;
			InsertPermissions(copyId, grants);
			foreach (string label in source.Labels) InsertLabel(copyId, label);
			Place(copyId, source.ParentId.Value, null, id);
			var copy = Row(copyId);
			copy.Content = source.Content;
			copy.Board = source.Board;
			UpdateDraft(copy);
			return Get(copyId);
		}

		/// <summary>초안 자동 저장. 다른 곳에서 먼저 고쳤으면 409. board 는 Json.Parse 의 결과다</summary>
		public static Page SaveDraft(long id, string title, string content, object board, long revision)
		{
			var page = Editable(id);
			BoardData.Check(page.Kind, board);
			string nextTitle = Title(title), nextContent = Sanitizer.Clean(content), nextBoard = board == null ? null : Json.Write(board);
			// 같은 내용이면 번호를 올리지 않는다. 창을 닫으며 한 저장이 다른 창의 번호를 낡게 만들지 않게 한다
			if (nextTitle == page.Title && nextContent == page.Content && nextBoard == page.Board) return page;
			page.Title = nextTitle;
			page.Content = nextContent;
			page.Board = nextBoard;
			page.Revision = revision;
			page.EditedBy = Users.Current().Id;
			page.UpdatedAt = Clock.Now();
			if (!UpdateDraft(page)) throw ApiException.Conflict("다른 곳에서 먼저 저장했습니다. 다시 불러오세요.");
			Db.Execute("insert or ignore into page_editor (page_id, user_id) values (?, ?)", id, page.EditedBy);
			return Get(id);
		}

		/// <summary>제목, 본문, 보드를 바꾸고 번호를 올린다. page.Revision 이 지금 번호와 다르면 바꾸지 않고 false</summary>
		public static bool UpdateDraft(Page page)
		{
			return Db.Execute("update page set title = ?, content = ?, board = ?, revision = revision + 1, updated_at = ?, edited_by = ? where id = ? and revision = ?",
				page.Title, page.Content, page.Board, page.UpdatedAt, page.EditedBy, page.Id, page.Revision) > 0;
		}

		/// <summary>상위와 순서를 바꾼다. beforeId 와 afterId 가 없으면 맨 뒤에 놓는다</summary>
		public static Page Move(long id, long parentId, long? beforeId, long? afterId)
		{
			var page = Editable(id);
			RequireParent(Get(parentId), page.Kind);
			if (PageTree.Load().Inside(parentId, id)) throw ApiException.BadRequest("자기 자신이나 하위 페이지로는 이동할 수 없습니다.");
			Place(id, parentId, beforeId, afterId);
			return Get(id);
		}

		static void Place(long id, long parentId, long? beforeId, long? afterId)
		{
			var order = Db.Column<long>("select id from page where parent_id = ? order by sort_order, id", parentId);
			order.Remove(id);
			long? anchor = beforeId ?? afterId;
			int at = order.Count;
			if (anchor != null)
			{
				at = order.IndexOf(anchor.Value);
				if (at < 0) throw ApiException.BadRequest("기준 페이지가 같은 위치에 없습니다.");
				if (beforeId == null) at++;
			}
			order.Insert(at, id);
			for (int i = 0; i < order.Count; i++) UpdatePosition(order[i], parentId, i + 1);
		}

		public static void UpdatePosition(long id, long? parentId, long sortOrder)
		{
			Db.Execute("update page set parent_id = ?, sort_order = ? where id = ?", parentId, sortOrder, id);
		}

		public static void UpdateTitle(long id, string title) { Db.Execute("update page set title = ?, revision = revision + 1 where id = ?", title, id); }

		public static void UpdateDeleted(long id, bool deleted)
		{
			Db.Execute("update page set deleted = ?, deleted_at = ? where id = ?", deleted, deleted ? (DateTime?)Clock.Now() : null, id);
		}

		public static void Favorite(long id, bool favorite)
		{
			Document(id);
			long userId = Users.Current().Id;
			Db.Execute("delete from favorite where user_id = ? and page_id = ?", userId, id);
			if (favorite) Db.Insert("insert into favorite (user_id, page_id) values (?, ?)", userId, id);
		}

		public static List<string> Label(long id, List<string> names)
		{
			Editable(id);
			var unique = new List<string>();
			foreach (string name in names ?? new List<string>())
			{
				string label = name == null ? "" : name.Trim();
				if (label == "" || label.Length > LabelLimit) throw ApiException.BadRequest("라벨은 1~" + LabelLimit + "자로 입력하세요.");
				if (!unique.Any(u => u.Same(label))) unique.Add(label);
			}
			if (unique.Count > 20) throw ApiException.BadRequest("라벨은 20개까지 붙일 수 있습니다.");
			Db.Execute("delete from page_label where page_id = ?", id);
			foreach (string label in unique) InsertLabel(id, label);
			return unique;
		}

		static void InsertLabel(long id, string name) { Db.Insert("insert into page_label (page_id, name) values (?, ?)", id, name); }

		public static void MoveToTrash(long id)
		{
			Editable(id);
			Webhooks.Enqueue(Webhooks.Deleted, id, null);
			UpdateDeleted(id, true);
		}

		// ---- 페이지 제한 ----

		/// <summary>페이지 제한과, 이 문서를 열 수 있는 사람</summary>
		public static Access Access(long id)
		{
			Document(id);
			var tree = PageTree.Load();
			return new Access
			{
				Restriction = tree.Page(id).Restriction,
				Grants = tree.Permissions(id).Select(p => new Grant { UserId = p.Key, CanEdit = p.Value }).ToList(),
				People = Users.All().Where(u => u.Enabled).Select(u => new Reader { UserId = u.Id, LoginId = u.LoginId, Name = u.Name, Role = tree.As(u.Id).Role(id) }).ToList()
			};
		}

		/// <summary>읽을 수 있는 사용자 ID</summary>
		public static HashSet<long> Readers(long id) { return new HashSet<long>(Access(id).People.Where(r => r.Role != null).Select(r => r.UserId)); }

		/// <summary>제한을 바꾼다. restriction 은 VIEW, EDIT, null(제한 없음). 바꾸는 사람은 항상 편집할 수 있게 남긴다</summary>
		public static Access Restrict(long id, string restriction, List<Grant> grants)
		{
			Editable(id);
			if (restriction != null && restriction != PageTree.View && restriction != PageTree.Edit) throw ApiException.BadRequest("제한 종류가 올바르지 않습니다.");
			var known = Users.Names();
			var next = new Dictionary<long, bool>();
			if (restriction != null)
			{
				foreach (var grant in grants ?? new List<Grant>())
				{
					if (!known.ContainsKey(grant.UserId)) throw ApiException.NotFound("사용자가 없습니다.");
					next[grant.UserId] = grant.CanEdit;
				}
				next[Users.Current().Id] = true;
			}
			var tree = PageTree.Load();
			Audit.Record("페이지 제한 변경", "문서 #" + id, Describe(tree.Page(id).Restriction, tree.Permissions(id)), Describe(restriction, next));
			Db.Execute("update page set restriction = ? where id = ?", restriction, id);
			Db.Execute("delete from page_permission where page_id = ?", id);
			InsertPermissions(id, next);
			return Access(id);
		}

		static string Describe(string restriction, Dictionary<long, bool> grants)
		{
			if (restriction == null) return "제한 없음";
			var logins = Users.All().ToDictionary(u => u.Id, u => u.LoginId);
			return (restriction == PageTree.View ? "보기 제한: " : "편집 제한: ")
				+ string.Join(", ", grants.Select(g => logins[g.Key] + (g.Value ? "(편집)" : "(보기)")));
		}

		static void InsertPermissions(long id, Dictionary<long, bool> grants)
		{
			foreach (var grant in grants) Db.Insert("insert into page_permission (page_id, user_id, can_edit) values (?, ?, ?)", id, grant.Key, grant.Value);
		}

		static long Insert(long? parentId, bool space, string title, string kind, string restriction)
		{
			var now = Clock.Now();
			long id = Db.Insert("insert into page (parent_id, space, author_id, restriction, title, kind, content, created_at, updated_at) values (?, ?, ?, ?, ?, ?, '', ?, ?)",
				parentId, space, Users.Current().Id, restriction, title, kind, now, now);
			if (parentId != null) Place(id, parentId.Value, null, null);
			else UpdatePosition(id, null, id);
			return id;
		}

		public static string Title(string title)
		{
			string value = title ?? "";
			if (value.Length > TitleLimit) throw ApiException.BadRequest("제목은 " + TitleLimit + "자까지 입력할 수 있습니다.");
			return value;
		}
	}
}
