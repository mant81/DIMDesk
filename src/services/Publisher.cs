using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	/// <summary>새 버전이 독자에게 보일 때 할 일: 새로 맡은 작업과 구독한 문서의 변경을 알린다</summary>
	static class Publisher
	{
		public static void Published(Page page, PageVersion last, PageVersion next)
		{
			var assigned = Assigned(last, next);
			Notifications.SendPage(next, NoticeType.Assign, assigned);
			long root = PageTree.Load().Root(page.Id).Id;
			string detail = "v" + next.VersionNo + (next.Note == null ? "" : " · " + next.Note);
			var watchers = Social.Watchers(page.Id, root).Where(id => !assigned.ContainsKey(id)).ToDictionary(id => id, id => detail);
			Notifications.SendPage(next, NoticeType.Update, watchers);
			Webhooks.Enqueue(Webhooks.Published, page.Id, new Dictionary<string, object> { { "version", next.VersionNo } });
		}

		/// <summary>앞 버전에 없던 작업을 맡은 사람과 그 작업</summary>
		static Dictionary<long, string> Assigned(PageVersion last, PageVersion next)
		{
			var before = new HashSet<string>(last == null ? new string[0] : TaskItem.Read(last.Content, last.Board).Select(Key));
			var added = TaskItem.Read(next.Content, next.Board).Where(t => !t.Done && !before.Contains(Key(t))).ToList();
			var result = new Dictionary<long, string>();
			if (added.Count == 0) return result;
			foreach (var user in Users.All())
			{
				var task = added.FirstOrDefault(t => t.AssignedTo(user));
				if (task != null) result[user.Id] = task.Text;
			}
			return result;
		}

		static string Key(TaskItem task) { return task.Text + "|" + (task.Owner ?? "null"); }
	}
}
