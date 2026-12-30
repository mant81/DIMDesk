using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DIMDesk
{
	/// <summary>본문의 할 일(check)과 프로젝트 보드 항목(board). 할 일은 "@이름" 과 "2027-01-05" 로 담당자와 기한을 적는다</summary>
	class TaskItem
	{
		// ECMAScript: 날짜 바로 뒤에 "까지" 가 붙어도 날짜로 본다
		static readonly Regex Date = new Regex(@"\b\d{4}-\d{2}-\d{2}\b", RegexOptions.ECMAScript);

		public string Source { get; set; }
		public int Index { get; set; }
		public string Text { get; set; }
		public bool Done { get; set; }
		public string Due { get; set; }
		/// <summary>본문의 할 일이면 null</summary>
		public string Owner { get; set; }

		public static List<TaskItem> Read(string content, string board)
		{
			var items = Checks(Html.Fragment(content)).Select((li, i) =>
			{
				string text = TextOf(li);
				return new TaskItem { Source = "check", Index = i, Text = text, Done = li["data-done"] == "1", Due = Date.Match(text).Value };
			}).ToList();
			if (board != null)
			{
				items.AddRange(Json.Items(Json.Parse(board)).Select((t, i) => new TaskItem
				{
					Source = "board", Index = i, Text = Json.Str(t, "title"), Done = Json.Int(t, "status") == 2, Due = Json.Str(t, "date"), Owner = Json.Str(t, "owner")
				}));
			}
			return items;
		}

		public static List<Node> Checks(Node body) { return body.Find("li").Where(li => li.Parent.Name == "ul" && li.Parent.HasClass("check")).ToList(); }

		/// <summary>하위 목록을 뺀 글자</summary>
		static string TextOf(Node li)
		{
			var copy = li.Clone();
			foreach (var list in copy.Find("ul", "ol")) list.Remove();
			return copy.InnerText();
		}

		public bool AssignedTo(AppUser user)
		{
			if (Owner != null) return Owner.Same(user.Name) || Owner.Same(user.LoginId);
			return Called(user.Name) || Called(user.LoginId);
		}

		/// <summary>"@밥" 이 "@밥솥" 에 걸리지 않게 뒤에 글자가 이어지면 다른 이름으로 본다</summary>
		bool Called(string name)
		{
			return Regex.IsMatch(Text, "@" + Regex.Escape(name) + @"(?![\p{L}\p{N}._-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
		}
	}

	class MyTask
	{
		public long PageId { get; set; }
		public string PageTitle { get; set; }
		public string Source { get; set; }
		public int Index { get; set; }
		public string Text { get; set; }
		public bool Done { get; set; }
		public string Due { get; set; }
		public bool Editable { get; set; }
	}

	/// <summary>내 작업. 따로 저장하지 않고 문서에서 읽으므로 문서의 체크 상태와 항상 같다</summary>
	static class Tasks
	{
		/// <summary>기한이 빠른 것부터. 기한이 없으면 뒤에 둔다</summary>
		public static List<MyTask> Mine()
		{
			var me = Users.Current();
			return Pages.Active().SelectMany(p => TaskItem.Read(p.Content, p.Board).Where(t => t.AssignedTo(me)).Select(t => new MyTask
			{
				PageId = p.Id, PageTitle = p.Title, Source = t.Source, Index = t.Index, Text = t.Text, Done = t.Done, Due = t.Due, Editable = p.CanEdit()
			})).OrderBy(t => t.Done).ThenBy(t => t.Due == "").ThenBy(t => t.Due, System.StringComparer.Ordinal).ToList();
		}

		/// <summary>문서의 체크를 바꾼다. 목록을 본 뒤 문서가 바뀌어 다른 항목을 가리키면 409</summary>
		public static void Check(long pageId, string source, int index, string text, bool done)
		{
			Pages.Editable(pageId);
			var page = Pages.Row(pageId);
			var item = TaskItem.Read(page.Content, page.Board).FirstOrDefault(t => t.Source == source && t.Index == index);
			if (item == null || item.Text != text) throw ApiException.Conflict("그 사이 문서가 바뀌었습니다. 목록을 새로 여세요.");
			if (item.Done == done) return;
			bool saved = Versions.IsSaved(page);
			if (source == "check")
			{
				var body = Html.Fragment(page.Content);
				TaskItem.Checks(body)[index]["data-done"] = done ? "1" : "0";
				page.Content = body.InnerHtml();
			}
			else
			{
				object tasks = Json.Parse(page.Board);
				((Dictionary<string, object>)Json.Items(tasks)[index])["status"] = done ? 2L : 0L;
				page.Board = Json.Write(tasks);
			}
			page.UpdatedAt = Clock.Now();
			Pages.UpdateDraft(page);
			// 누가 쓰던 초안이 있으면 대신 공개하지 않는다. 그 사람이 저장할 때 함께 남는다
			if (saved) Versions.Snapshot(pageId, Reason.Task, null, null);
		}
	}
}
