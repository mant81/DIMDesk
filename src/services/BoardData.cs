using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DIMDesk
{
	/// <summary>
	/// 페이지의 board 칸. 배열이면 문서 안의 프로젝트 보드이고, 객체이면 종류별 편집기의 내용이다.
	/// 한 칸에 두면 초안, 이력, 복원, 권한이 모든 종류에 똑같이 적용된다
	/// </summary>
	static class BoardData
	{
		public const string Live = "라이브 문서";
		static readonly Dictionary<string, string> Types = new Dictionary<string, string> { { "화이트보드", "whiteboard" }, { "데이터베이스", "database" }, { "스마트 링크", "link" } };
		static readonly Regex Link = new Regex(@"^(https?://\S+|/(pages|spaces)/[0-9]+)\z", RegexOptions.IgnoreCase);

		public static void Check(string kind, object board)
		{
			if (board == null || board is List<object>) return;
			string type;
			if (!(board is Dictionary<string, object>) || !Types.TryGetValue(kind, out type) || type != Json.Str(board, "type")) throw Wrong();
			if (type == "whiteboard") CheckNotes(Items(board, "notes"));
			else if (type == "database")
			{
				Ids(Items(board, "columns"));
				Ids(Items(board, "rows"));
			}
			else if (!Link.IsMatch(Json.Str(board, "url"))) throw ApiException.BadRequest("http, https 주소 또는 DIMPage 문서 주소를 입력하세요.");
		}

		static ApiException Wrong() { return ApiException.BadRequest("보드 형식이 올바르지 않습니다."); }

		static void CheckNotes(List<object> notes)
		{
			Ids(notes);
			foreach (object note in notes)
			{
				string decision = Json.Str(note, "decision");
				if (decision != "" && decision != "채택" && decision != "보류") throw ApiException.BadRequest("결정이 올바르지 않습니다.");
				if (decision != "" && Json.Str(note, "reason").Blank()) throw ApiException.BadRequest("채택 또는 보류 사유를 입력하세요.");
			}
		}

		static List<object> Items(object board, string name)
		{
			var items = Json.Get(board, name) as List<object>;
			if (items == null) throw Wrong();
			return items;
		}

		static void Ids(List<object> items)
		{
			var seen = new HashSet<string>();
			foreach (object item in items)
			{
				string id = Json.Str(item, "id");
				if (id == "" || !seen.Add(id)) throw ApiException.BadRequest("보드 항목의 ID가 올바르지 않습니다.");
			}
		}

		/// <summary>검색할 글자</summary>
		public static string Text(object board)
		{
			var text = new StringBuilder();
			Add(text, board, "title", "owner");
			Add(text, Json.Get(board, "notes"), "text", "reason");
			Add(text, Json.Get(board, "columns"), "name");
			foreach (object row in Json.Items(Json.Get(board, "rows")))
			{
				object values = Json.Get(row, "values");
				var map = values as Dictionary<string, object>;
				foreach (object value in map == null ? Json.Items(values) : map.Values.ToList()) text.Append(Json.Str(value)).Append(' ');
			}
			return text.Append(Json.Str(board, "url")).Append(' ').Append(Json.Str(board, "name")).ToString();
		}

		static void Add(StringBuilder text, object items, params string[] names)
		{
			foreach (object item in Json.Items(items))
			{
				foreach (string name in names) text.Append(Json.Str(item, name)).Append(' ');
			}
		}
	}
}
