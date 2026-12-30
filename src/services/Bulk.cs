using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	class BulkResult
	{
		public long Id { get; set; }
		public bool Ok { get; set; }
		public string Reason { get; set; }
	}

	/// <summary>여러 문서를 한 번에 정리한다. 문서마다 따로 저장하므로 트랜잭션 밖에서 부른다</summary>
	static class Bulk
	{
		/// <summary>action 은 move, archive, trash</summary>
		public static List<BulkResult> Run(List<long> pageIds, string action, long? parentId)
		{
			if (pageIds == null || pageIds.Count == 0 || pageIds.Count > 500) throw ApiException.BadRequest("문서를 1~500개 고르세요.");
			if (action != "move" && action != "archive" && action != "trash") throw ApiException.BadRequest("지원하지 않는 작업입니다.");
			if (action == "move" && parentId == null) throw ApiException.BadRequest("옮길 위치를 고르세요.");
			var tree = Work.Read(() => PageTree.Load());
			var ids = pageIds.Distinct().ToList();
			var chosen = new HashSet<long>(ids);
			var done = new Dictionary<long, BulkResult>();
			// 상위를 함께 골랐으면 상위를 따라간다. 따로 옮기면 구조가 납작해진다
			foreach (long id in ids.Where(i => Above(tree, chosen, i) == null))
			{
				try
				{
					Work.Write(() =>
					{
						if (action == "move") Pages.Move(id, parentId.Value, null, null);
						else if (action == "archive") Pages.Archive(id, true);
						else Pages.MoveToTrash(id);
					});
					done[id] = new BulkResult { Id = id, Ok = true };
				}
				catch (ApiException e)
				{
					done[id] = new BulkResult { Id = id, Reason = e.Message };
				}
			}
			return ids.Select(id =>
			{
				long? top = Above(tree, chosen, id);
				if (top == null) return done[id];
				bool ok = done[top.Value].Ok;
				return new BulkResult { Id = id, Ok = ok, Reason = ok ? "상위 문서와 함께 처리했습니다." : "상위 문서를 처리하지 못했습니다." };
			}).ToList();
		}

		/// <summary>함께 고른 문서 가운데 가장 위의 상위. 없으면 null</summary>
		static long? Above(PageTree tree, HashSet<long> ids, long id)
		{
			long? top = null;
			for (var page = tree.Page(id); page != null && page.ParentId != null; page = tree.Page(page.ParentId.Value))
			{
				if (ids.Contains(page.ParentId.Value)) top = page.ParentId;
			}
			return top;
		}
	}
}
