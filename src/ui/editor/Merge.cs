using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DIMDesk
{
	/// <summary>저장하는 값. Board 는 Json.Parse 의 결과다</summary>
	class PageDraft
	{
		public string Title = "", Content = "";
		public object Board;

		public static PageDraft Of(Page page)
		{
			return new PageDraft { Title = page.Title ?? "", Content = page.Content ?? "", Board = page.Board == null ? null : Json.Parse(page.Board) };
		}

		public bool Same(PageDraft other) { return Title == other.Title && Content == other.Content && Merge.Equal(Board, other.Board); }
	}

	/// <summary>세 갈래 병합: 함께 시작한 내용, 내 내용(mine), 저장된 내용(theirs)</summary>
	static class Merge
	{
		/// <summary>선택의 시작과 끝. 본문 복사본에만 넣고 저장하지 않는다</summary>
		public const char From = '\uE000', To = '\uE001';
		/// <summary>객체에 없는 값. JSON 의 null 과 다르다</summary>
		static readonly object Missing = new object();
		// 태그는 하나로, 글자는 한 자씩 나눈다
		static readonly Regex Token = new Regex("<(?:\"[^\"]*\"|[^\">])*>|&[a-zA-Z0-9#]+;|[\\uD800-\\uDBFF][\\uDC00-\\uDFFF]|[\\s\\S]");

		public static string Unmark(string text) { return text.Replace("\uE000", "").Replace("\uE001", ""); }

		public static bool Equal(object a, object b)
		{
			if (a == Missing || b == Missing) return a == b;
			return ReferenceEquals(a, b) || Json.Write(a) == Json.Write(b);
		}

		// 태그 사이의 글을 한 덩어리로 본다
		static readonly Regex Run = new Regex("<(?:\"[^\"]*\"|[^\">])*>|[^<]+|[\\s\\S]");
		/// <summary>이보다 큰 표는 짝을 찾지 않는다(가운데 다른 부분의 가로 x 세로)</summary>
		const long Limit = 4000000;

		static List<string> Runs(string html) { return Run.Matches(html).Cast<Match>().Select(m => m.Value).ToList(); }

		/// <summary>앞뒤의 같은 부분을 뺀 가운데가 너무 커서 Pairs 가 짝을 찾지 않는지</summary>
		static bool Hard(List<string> a, List<string> b)
		{
			int start = 0, ea = a.Count, eb = b.Count;
			while (start < ea && start < eb && a[start] == b[start]) start++;
			while (ea > start && eb > start && a[ea - 1] == b[eb - 1]) { ea--; eb--; }
			return ea > start && eb > start && (long)(ea - start) * (eb - start) >= Limit;
		}

		/// <summary>태그가 짝이 맞아 다시 읽어도 그대로인지</summary>
		static bool Whole(string html)
		{
			string plain = Unmark(html);
			return Html.Fragment(plain).InnerHtml() == plain;
		}

		/// <summary>
		/// 둘 다 고친 문단이나 표를 글자 단위로 합친다. 큰 표에 열을 넣은 것처럼 바뀐 곳이 많으면 태그와 글 덩어리로 맞춘다.
		/// 그래도 맞출 수 없거나 합친 결과의 태그가 어긋나면 섞지 않고 저장된 것 뒤에 내 것을 따로 둔다. 섞으면 표의 칸이 풀린다
		/// </summary>
		static List<string> Texts(List<string> origin, List<string> mine, List<string> theirs)
		{
			string b = string.Concat(origin), m = string.Concat(mine), t = string.Concat(theirs);
			List<string> x = Tokens(b), y = Tokens(m), z = Tokens(t);
			if (Hard(x, y) || Hard(x, z))
			{
				x = Runs(b); y = Runs(m); z = Runs(t);
				if (Hard(x, y) || Hard(x, z)) return theirs.Concat(mine).ToList();
			}
			// 겹친 자리에서는 내 태그를 버린다. 그것이 표의 칸이나 줄이면 칸이 사라지므로 섞지 않는다
			bool cells = false;
			var merged = Lists(x, y, z, (o, mi, th, xs, ys) =>
			{
				if (xs.SelectMany(c => c.Lines).Any(l => l.StartsWith("<t", StringComparison.OrdinalIgnoreCase) || l.StartsWith("</t", StringComparison.OrdinalIgnoreCase))) cells = true;
				return BothTexts(o, mi, th, xs, ys);
			});
			if (cells || Whole(m) && Whole(t) && !Whole(string.Concat(merged))) return theirs.Concat(mine).ToList();
			return merged;
		}

		static List<string> Tokens(string html) { return Token.Matches(html).Cast<Match>().Select(m => m.Value).ToList(); }

		/// <summary>두 목록에서 순서대로 같은 항목의 짝</summary>
		public static List<KeyValuePair<int, int>> Pairs(List<string> a, List<string> b)
		{
			int start = 0, ea = a.Count, eb = b.Count;
			while (start < ea && start < eb && a[start] == b[start]) start++;
			while (ea > start && eb > start && a[ea - 1] == b[eb - 1]) { ea--; eb--; }
			int n = ea - start, m = eb - start;
			var pairs = new List<KeyValuePair<int, int>>();
			for (int i = 0; i < start; i++) pairs.Add(new KeyValuePair<int, int>(i, i));
			// 아주 긴 문서를 통째로 바꾼 경우에는 가운데를 모두 다른 것으로 본다
			if (n > 0 && m > 0 && (long)n * m < Limit)
			{
				var best = new int[n + 1, m + 1];
				for (int i = n - 1; i >= 0; i--)
					for (int j = m - 1; j >= 0; j--) best[i, j] = a[start + i] == b[start + j] ? best[i + 1, j + 1] + 1 : Math.Max(best[i + 1, j], best[i, j + 1]);
				for (int i = 0, j = 0; i < n && j < m;)
				{
					if (a[start + i] == b[start + j]) pairs.Add(new KeyValuePair<int, int>(start + i++, start + j++));
					else if (best[i + 1, j] >= best[i, j + 1]) i++;
					else j++;
				}
			}
			for (int k = 0; ea + k < a.Count; k++) pairs.Add(new KeyValuePair<int, int>(ea + k, eb + k));
			return pairs;
		}

		/// <summary>base 의 [From, To) 를 Lines 로 바꾼 자리</summary>
		class Change
		{
			public int From, To;
			public List<string> Lines;
		}

		static List<Change> Changes(List<string> origin, List<string> next)
		{
			var list = new List<Change>();
			int i = 0, j = 0;
			foreach (var pair in Pairs(origin, next).Concat(new[] { new KeyValuePair<int, int>(origin.Count, next.Count) }))
			{
				if (pair.Key > i || pair.Value > j) list.Add(new Change { From = i, To = pair.Key, Lines = next.GetRange(j, pair.Value - j) });
				i = pair.Key + 1;
				j = pair.Value + 1;
			}
			return list;
		}

		static List<string> Applied(List<string> origin, List<Change> list, int from, int to)
		{
			var result = new List<string>();
			int at = from;
			foreach (var change in list)
			{
				result.AddRange(origin.GetRange(at, change.From - at));
				result.AddRange(change.Lines);
				at = change.To;
			}
			result.AddRange(origin.GetRange(at, to - at));
			return result;
		}

		/// <summary>겹친 자리를 정한다. 인수는 원래 값, 내 값, 저장된 값, 내 변경, 저장된 변경</summary>
		delegate List<string> Resolve(List<string> origin, List<string> mine, List<string> theirs, List<Change> xs, List<Change> ys);

		/// <summary>겹치지 않는 변경은 모두 담고, 겹친 자리는 resolve 가 정한다</summary>
		static List<string> Lists(List<string> origin, List<string> mine, List<string> theirs, Resolve resolve)
		{
			var a = new Queue<Change>(Changes(origin, mine));
			var b = new Queue<Change>(Changes(origin, theirs));
			var result = new List<string>();
			int at = 0;
			Action<Change> put = c =>
			{
				result.AddRange(origin.GetRange(at, c.From - at));
				result.AddRange(c.Lines);
				at = c.To;
			};
			while (a.Count + b.Count > 0)
			{
				if (a.Count == 0 || b.Count == 0) { put((a.Count > 0 ? a : b).Dequeue()); continue; }
				Change x = a.Peek(), y = b.Peek();
				if (x.From == y.From && x.To == y.To && x.Lines.SequenceEqual(y.Lines))
				{
					put(a.Dequeue());
					b.Dequeue();
					continue;
				}
				bool insert = x.From == x.To && y.From == y.To && x.From == y.From;
				if (insert || !(x.From < y.To && y.From < x.To))
				{
					// 같은 자리에 둘 다 덧붙였으면 먼저 저장된 쪽을 앞에 둔다
					put(insert || y.To <= x.From && !(x.From == x.To && x.From == y.From) ? b.Dequeue() : a.Dequeue());
					continue;
				}
				int from = Math.Min(x.From, y.From), to = Math.Max(x.To, y.To);
				List<Change> xs = new List<Change>(), ys = new List<Change>();
				for (bool more = true; more;)
				{
					more = false;
					foreach (var side in new[] { new { List = a, Taken = xs }, new { List = b, Taken = ys } })
					{
						while (side.List.Count > 0 && side.List.Peek().From < to)
						{
							var change = side.List.Dequeue();
							to = Math.Max(to, change.To);
							side.Taken.Add(change);
							more = true;
						}
					}
				}
				result.AddRange(origin.GetRange(at, from - at));
				result.AddRange(resolve(origin.GetRange(from, to - from), Applied(origin, xs, from, to), Applied(origin, ys, from, to), xs, ys));
				at = to;
			}
			result.AddRange(origin.GetRange(at, origin.Count - at));
			return result;
		}

		/// <summary>같은 글자를 서로 다르게 고쳤으면 둘 다 남긴다. 태그는 먼저 저장된 쪽을 따른다</summary>
		static List<string> BothTexts(List<string> origin, List<string> mine, List<string> theirs, List<Change> xs, List<Change> ys)
		{
			return ys.SelectMany(c => c.Lines).Concat(xs.SelectMany(c => c.Lines).Where(x => x[0] != '<' || x.StartsWith("<img", StringComparison.OrdinalIgnoreCase))).ToList();
		}

		static List<string> Blocks(string html) { return Flow.Units(html).Select(u => u.Html).ToList(); }

		public static string Contents(string origin, string mine, string theirs)
		{
			return string.Concat(Lists(Blocks(origin), Blocks(mine), Blocks(theirs), (b, m, t, xs, ys) =>
			{
				// 한쪽이 지운 문단을 다른 쪽이 고치고 있었으면 살린다. 커서만 두었던 문단은 지운다
				if (t.Count == 0) return m.Select(Unmark).SequenceEqual(b) ? new List<string>() : m;
				if (m.Count == 0) return t;
				return Texts(b, m, t);
			}));
		}

		static bool HasId(object value) { return Json.Str(value, "id") != ""; }

		/// <summary>보드의 값. 항목에 id 가 있으면 항목끼리, 없으면 순서로 맞춘다. notes 에 알릴 말을 모은다</summary>
		public static object Value(object origin, object mine, object theirs, List<string> notes)
		{
			if (Equal(mine, origin) || Equal(mine, theirs)) return theirs;
			if (Equal(theirs, origin)) return mine;
			if (mine is List<object> && theirs is List<object>) return Items(origin as List<object> ?? new List<object>(), (List<object>)mine, (List<object>)theirs, notes);
			var my = mine as Dictionary<string, object>;
			var their = theirs as Dictionary<string, object>;
			// 같은 칸을 동시에 고쳤으면 나중에 저장한 값. 이전 값은 이력에 있다
			if (my == null || their == null) return mine == null || mine == Missing ? theirs : mine;
			var old = origin as Dictionary<string, object> ?? new Dictionary<string, object>();
			var result = new Dictionary<string, object>();
			foreach (string key in their.Keys.Union(my.Keys))
			{
				object value = Value(Take(old, key), Take(my, key), Take(their, key), notes);
				if (value != Missing) result[key] = value;
			}
			// 같은 메모를 동시에 결정했으면 먼저 저장된 결정을 두고 다시 검토하게 한다
			string decided = Json.Str(their, "decision"), before = Json.Str(old, "decision"), mineToo = Json.Str(my, "decision");
			if (decided != "" && decided != before && mineToo != "" && mineToo != before && (mineToo != decided || Json.Str(my, "reason") != Json.Str(their, "reason")))
			{
				result["decision"] = their["decision"];
				result["reason"] = Json.Get(their, "reason");
				result["review"] = true;
				string text = Json.Str(their, "text");
				notes.Add("'" + (text == "" ? "빈 메모" : text) + "' 메모는 다른 사람이 먼저 '" + decided + "'(으)로 결정했습니다.\n사유: " + Json.Str(their, "reason") + "\n재검토로 표시했습니다.");
			}
			return result;
		}

		static object Take(Dictionary<string, object> map, string key)
		{
			object value;
			return map.TryGetValue(key, out value) ? value : Missing;
		}

		static List<object> Items(List<object> origin, List<object> mine, List<object> theirs, List<string> notes)
		{
			if (mine.Concat(theirs).All(HasId))
			{
				Func<List<object>, List<string>> keys = list => list.Select(v => Json.Str(v, "id")).ToList();
				Func<List<object>, Dictionary<string, object>> byId = list => list.GroupBy(v => Json.Str(v, "id")).ToDictionary(g => g.Key, g => g.Last());
				Dictionary<string, object> x = byId(origin), y = byId(mine), z = byId(theirs);
				var order = Lists(keys(origin), keys(mine), keys(theirs), (b, m, t, xs, ys) => t.Concat(m.Where(id => !t.Contains(id) && !x.ContainsKey(id))).ToList());
				return order.Distinct().Select(id => y.ContainsKey(id) && z.ContainsKey(id) ? Value(Take(x, id), y[id], z[id], notes) : y.ContainsKey(id) ? y[id] : z[id]).ToList();
			}
			Func<List<object>, List<string>> text = list => list.Select(Json.Write).ToList();
			return Lists(text(origin), text(mine), text(theirs), (b, m, t, xs, ys) => b.Count == m.Count && m.Count == t.Count
				? b.Select((v, k) => Json.Write(Value(Json.Parse(v), Json.Parse(m[k]), Json.Parse(t[k]), notes))).ToList()
				: t.Concat(m.Where(v => !t.Contains(v) && !b.Contains(v))).ToList()).Select(Json.Parse).ToList();
		}

		public static PageDraft Drafts(PageDraft origin, PageDraft mine, PageDraft theirs, List<string> notes)
		{
			return new PageDraft
			{
				Title = (string)Value(origin.Title, mine.Title, theirs.Title, notes),
				Content = Contents(origin.Content, mine.Content, theirs.Content),
				Board = Value(origin.Board, mine.Board, theirs.Board, notes)
			};
		}
	}
}
