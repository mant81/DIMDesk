using System;
using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	/// <summary>휴지통 복원과 영구 삭제</summary>
	static class Trash
	{
		static readonly string[] Tables = { "notification", "page_comment", "page_label", "page_permission", "favorite", "page_version", "attachment", "page_watch", "page_reaction", "page_editor" };

		static Db Db { get { return Work.Db; } }

		/// <summary>직접 지운 항목. 함께 휴지통에 들어간 하위 페이지는 넣지 않는다</summary>
		public static List<Page> List()
		{
			var tree = PageTree.Load();
			return Pages.All().Where(p => p.Deleted && Restorable(tree, p)).ToList();
		}

		static bool Restorable(PageTree tree, Page page) { return page.Space ? tree.Role(page.Id) == Role.MANAGER : tree.CanEdit(page.Id); }

		/// <summary>원래 자리로 되살린다. 상위가 없으면 parentId 가 필요하고, 같은 자리에 같은 제목이 있으면 새 제목이 필요하다</summary>
		public static Page Restore(long id, long? parentId, string title)
		{
			var tree = PageTree.Load();
			var page = tree.Page(id);
			if (page == null || !page.Deleted || !Restorable(tree, page)) throw ApiException.NotFound("복원할 수 있는 페이지가 없습니다.");
			if (page.Space)
			{
				Pages.UpdateDeleted(id, false);
				return Pages.Get(id);
			}
			long target = parentId ?? page.ParentId.Value;
			if (!tree.Alive(target)) throw ApiException.Conflict("상위 페이지가 휴지통에 있습니다. 복원할 위치를 고르세요.");
			string name = title.Blank() ? page.Title : Pages.Title(title.Trim());
			bool taken = !name.Blank() && tree.Pages().Any(p => !p.Deleted && p.ParentId == target && p.Title.Trim().Same(name.Trim()));
			if (taken) throw ApiException.Conflict("같은 제목의 페이지가 있습니다. 새 제목을 입력하세요.");
			if (!tree.CanEdit(target)) throw ApiException.Forbidden("편집 권한이 없습니다.");
			Pages.UpdateDeleted(id, false);
			if (target != page.ParentId)
			{
				// 삭제된 상위에서 먼저 떼어 낸 뒤 순서를 정한다
				Pages.UpdatePosition(id, target, 0);
				Pages.Move(id, target, null, null);
			}
			if (name != page.Title)
			{
				// 저장하지 않은 초안이 있으면 대신 공개하지 않는다. 다음에 저장할 때 제목도 함께 남는다
				bool saved = Versions.IsSaved(Pages.Row(id));
				Pages.UpdateTitle(id, name);
				if (saved) Versions.Snapshot(id, Reason.Rename, null, null);
			}
			return Pages.Get(id);
		}

		/// <summary>하위 페이지, 이력, 첨부까지 되돌릴 수 없게 지운다. 이력이 사라지므로 공간 관리자만 할 수 있다</summary>
		public static void Purge(long id)
		{
			var tree = PageTree.Load();
			var page = tree.Page(id);
			if (page == null || !page.Deleted || tree.Role(id) == null) throw ApiException.NotFound("휴지통에 없는 페이지입니다.");
			if (tree.Role(id) != Role.MANAGER) throw ApiException.Forbidden("팀 관리자만 영구 삭제할 수 있습니다.");
			Erase(tree, new List<long> { id });
			Audit.Record("영구 삭제", (page.Space ? "공간 #" : "문서 #") + id, null, null);
		}

		/// <summary>관리하는 공간의 휴지통을 모두 비우고 지운 항목 수를 돌려준다</summary>
		public static int Empty()
		{
			var tree = PageTree.Load();
			var roots = tree.Pages().Where(p => p.Deleted && tree.Role(p.Id) == Role.MANAGER).Select(p => p.Id).ToList();
			if (roots.Count > 0)
			{
				Erase(tree, roots);
				Audit.Record("휴지통 비우기", roots.Count + "개", Ids(roots), null);
			}
			return roots.Count;
		}

		/// <summary>이 시각보다 먼저 휴지통에 들어간 것을 지운다. 보존 기간을 정했을 때만 부른다</summary>
		public static int EraseBefore(DateTime time)
		{
			var tree = PageTree.System();
			var roots = tree.Pages().Where(p => p.Deleted && p.DeletedAt < time).Select(p => p.Id).ToList();
			if (roots.Count == 0) return 0;
			Erase(tree, roots);
			Audit.Record("보존 기간 경과 삭제", roots.Count + "개", Ids(roots), null);
			return roots.Count;
		}

		static string Ids(List<long> roots) { return string.Join(", ", roots.Select(id => "#" + id)); }

		static void Erase(PageTree tree, List<long> roots)
		{
			string ids = Db.In(tree.Pages().Select(p => p.Id).Where(id => roots.Any(root => tree.Inside(id, root))));
			var fileIds = Db.Column<string>("select id from attachment where page_id in " + ids);
			foreach (string table in Tables) Db.Execute("delete from " + table + " where page_id in " + ids);
			Db.Execute("delete from space_member where space_id in " + ids);
			Db.Execute("delete from space_group where space_id in " + ids);
			Db.Execute("delete from page where id in " + ids);
			// DB 가 확정된 뒤에 파일을 지워, 실패해서 되돌아가도 파일이 남게 한다
			Db.AfterCommit(() => Files.Erase(fileIds));
		}
	}
}
