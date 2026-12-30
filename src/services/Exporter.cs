using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DIMDesk
{
	/// <summary>문서를 HTML 과 첨부가 든 ZIP 으로 만든다. 파일은 권한 밖으로 나가므로 제한한 하위 문서는 볼 수 있어도 넣지 않는다</summary>
	static class Exporter
	{
		public class Bundle
		{
			public string Title { get; set; }
			/// <summary>상위가 먼저 온다</summary>
			public List<Page> Pages { get; set; }
			/// <summary>제한 때문에 뺀 문서 수</summary>
			public int Excluded { get; set; }
		}

		const string Style = "body{max-width:880px;margin:40px auto;padding:0 20px;font:16px/1.8 sans-serif}"
			+ "table{border-collapse:collapse;width:100%}td,th{border:1px solid #ddd;padding:8px;text-align:left}img{max-width:100%}pre{background:#f5f5f5;padding:12px}";
		static readonly string[] Phases = { "시작 전", "진행 중", "완료" };
		static readonly Regex Unsafe = new Regex("[\\\\/:*?\"<>|\\x00-\\x1f\\x7f]");

		public static Bundle Collect(long id, bool children)
		{
			var start = Pages.Get(id);
			var tree = PageTree.Load();
			var bundle = new Bundle { Title = Title(start), Pages = new List<Page>() };
			if (!start.Space) bundle.Pages.Add(start);
			if (children || start.Space) Walk(id, Pages.Active(), bundle, tree);
			return bundle;
		}

		static void Walk(long parent, List<Page> all, Bundle bundle, PageTree tree)
		{
			foreach (var page in all.Where(p => p.ParentId == parent))
			{
				if (page.Restriction != null)
				{
					bundle.Excluded += all.Count(p => tree.Inside(p.Id, page.Id));
					continue;
				}
				bundle.Pages.Add(page);
				Walk(page.Id, all, bundle, tree);
			}
		}

		/// <summary>Collect 와 같은 트랜잭션에서 부른다. 권한은 Collect 가 확인했다</summary>
		public static void Write(Bundle bundle, Stream output)
		{
			var names = new Dictionary<long, string>();
			foreach (var page in bundle.Pages) names[page.Id] = (names.Count + 1).ToString("0000") + "-" + page.Id + ".html";
			using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true, Encoding.UTF8))
			{
				var index = Document(bundle.Title);
				var body = index.Children[1];
				var list = body.Add("ul");
				foreach (var page in bundle.Pages)
				{
					list.Add("li").Add("a").Set("href", "pages/" + names[page.Id]).AddText(Title(page));
					var attached = Files.ByPage(page.Id);
					Put(zip, "pages/" + names[page.Id], Render(page, attached, names, bundle.Pages));
					foreach (var file in attached)
					{
						using (var source = File.OpenRead(Files.Content(file)))
						using (var target = zip.CreateEntry(PathOf(file)).Open()) source.CopyTo(target);
					}
				}
				if (bundle.Excluded > 0) body.Add("p").AddText("보기나 편집을 제한한 문서 " + bundle.Excluded + "개는 넣지 않았습니다.");
				Put(zip, "index.html", index);
			}
		}

		static void Put(ZipArchive zip, string name, Node document)
		{
			using (var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false))) writer.Write(document.OuterHtml());
		}

		static string PathOf(Attachment file) { return "files/" + file.Id + "/" + Unsafe.Replace(file.Name, "_"); }

		static string Title(Page page) { return page.Title.Blank() ? "제목 없음" : page.Title; }

		static Node Document(string title)
		{
			var doc = Html.Shell(title);
			doc.Children[0].Add("style").Add(new Node(null) { Value = Style, Data = true });
			doc.Children[1].Add("h1").AddText(title);
			return doc;
		}

		/// <summary>다시 가져올 수 있도록 종류, 상위, 보드 원본을 meta 에 함께 적는다</summary>
		static Node Render(Page page, List<Attachment> attached, Dictionary<long, string> names, List<Page> all)
		{
			var doc = Document(Title(page));
			var body = doc.Children[1];
			Meta(doc, "id", page.Id.ToString());
			Meta(doc, "parent", page.ParentId.ToString());
			Meta(doc, "kind", page.Kind);
			Meta(doc, "title", page.Title);
			if (page.Board != null)
			{
				Meta(doc, "board", page.Board);
				body.Add(Table(Json.Parse(page.Board)));
			}
			var content = body.Add("article");
			foreach (var child in Html.Fragment(page.Content).Children.ToList()) content.Add(child);
			foreach (var macro in content.All().Where(n => n.Has("data-macro")).ToList()) Fill(macro, page, content, names, all);
			foreach (var link in content.Find("a").Where(a => a["href"].StartsWith("/pages/", StringComparison.Ordinal)))
			{
				string target;
				long id;
				if (long.TryParse(link["href"].Substring("/pages/".Length), out id) && names.TryGetValue(id, out target)) link["href"] = target;
				else link.Unset("href");
			}
			foreach (var image in content.Find("img"))
			{
				var file = attached.FirstOrDefault(f => image["src"].EndsWith(f.Id, StringComparison.Ordinal));
				if (file != null) image["src"] = "../" + PathOf(file);
				else image.Remove();
			}
			if (attached.Count > 0)
			{
				var section = body.Add("section").Set("id", "dimpage-files");
				section.Add("h2").AddText("첨부파일");
				var list = section.Add("ul");
				foreach (var file in attached) list.Add("li").Add("a").Set("href", "../" + PathOf(file)).Set("type", file.ContentType).AddText(file.Name);
			}
			return doc;
		}

		static void Meta(Node doc, string name, string value)
		{
			doc.Children[0].Add("meta").Set("name", "dimpage-" + name).Set("content", value);
		}

		/// <summary>함께 내보내는 문서만 채운다. 나머지는 파일을 받은 사람이 볼 수 없는 문서일 수 있다</summary>
		static void Fill(Node macro, Page page, Node content, Dictionary<long, string> names, List<Page> all)
		{
			string kind = macro["data-macro"];
			if (kind == "toc")
			{
				var list = macro.Add("ul");
				foreach (var heading in content.Find("h2", "h3")) list.Add("li").AddText(heading.InnerText());
			}
			else if (kind == "children")
			{
				var list = macro.Add("ul");
				foreach (var child in all.Where(p => p.ParentId == page.Id)) list.Add("li").Add("a").Set("href", names[child.Id]).AddText(Title(child));
			}
			else
			{
				var target = all.FirstOrDefault(p => macro["data-page"] == p.Id.ToString());
				if (target != null) macro.Add("a").Set("href", names[target.Id]).AddText(Title(target));
				else macro.AddText("함께 내보내지 않은 문서입니다.");
			}
		}

		static Node Table(object board)
		{
			var table = new Node("table");
			if (board is List<object>)
			{
				Row(table, "th", "이름", "상태", "담당자", "기한");
				foreach (object t in Json.Items(board))
				{
					Row(table, "td", Json.Str(t, "title"), Phases[Math.Max(0, Math.Min(2, Json.Int(t, "status")))], Json.Str(t, "owner"), Json.Str(t, "date"));
				}
			}
			else if (Json.Get(board, "notes") is List<object>)
			{
				Row(table, "th", "메모", "효과", "노력", "결정", "사유");
				foreach (object n in Json.Items(Json.Get(board, "notes")))
				{
					Row(table, "td", Json.Str(n, "text"), Json.Str(n, "effect"), Json.Str(n, "effort"), Json.Str(n, "decision"), Json.Str(n, "reason"));
				}
			}
			else if (Json.Get(board, "rows") is List<object>)
			{
				var columns = Json.Items(Json.Get(board, "columns"));
				Row(table, "th", columns.Select(c => Json.Str(c, "name")).ToArray());
				foreach (object r in Json.Items(Json.Get(board, "rows"))) Row(table, "td", columns.Select(c => Json.Str(Json.Get(r, "values"), Json.Str(c, "id"))).ToArray());
			}
			else Row(table, "td", Json.Str(board, "name"), Json.Str(board, "url"));
			return table;
		}

		static void Row(Node table, string tag, params string[] cells)
		{
			var row = table.Add("tr");
			foreach (string cell in cells) row.Add(tag).AddText(cell);
		}
	}
}
