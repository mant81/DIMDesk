using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DIMDesk
{
	/// <summary>HTML, 마크다운, 텍스트와 이들을 담은 ZIP 을 문서로 만든다. 파일마다 성공과 실패를 돌려준다</summary>
	static class Importer
	{
		public class Source
		{
			public string Name { get; set; }
			public Stream Content { get; set; }
		}

		public class Result
		{
			public string Name { get; set; }
			public bool Ok { get; set; }
			public long? PageId { get; set; }
			public string Reason { get; set; }
		}

		class Doc
		{
			public string Title, Kind, Html, Board;
		}

		class Binary
		{
			public string Key, Name;
			public byte[] Bytes;
		}

		const int MaxEntries = 2000;
		const long MaxBytes = 200L * 1024 * 1024;
		static readonly string[] Documents = { "html", "htm", "md", "txt" };
		static readonly Regex Exported = new Regex(@"^pages/[0-9]{4}-[0-9]+\.html\z"), Outside = new Regex("^(https?://|mailto:)", RegexOptions.IgnoreCase), Scheme = new Regex("^[a-z][a-z0-9+.-]*:|^//", RegexOptions.IgnoreCase);
		const string LineEnd = "(?>\\r\\n|[\\n\\v\\f\\r\\u0085\\u2028\\u2029])";
		/// <summary>그림 등 흔한 첨부의 종류. 없는 것은 일반 파일로 둔다</summary>
		static readonly Dictionary<string, string> Types = new Dictionary<string, string>
		{
			{ "png", "image/png" }, { "jpg", "image/jpeg" }, { "jpeg", "image/jpeg" }, { "gif", "image/gif" }, { "bmp", "image/bmp" }, { "webp", "image/webp" }, { "svg", "image/svg+xml" },
			{ "txt", "text/plain" }, { "md", "text/markdown" }, { "csv", "text/csv" }, { "htm", "text/html" }, { "html", "text/html" }, { "xml", "application/xml" }, { "json", "application/json" },
			{ "pdf", "application/pdf" }, { "zip", "application/zip" }, { "doc", "application/msword" }, { "xls", "application/vnd.ms-excel" },
			{ "docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document" }, { "xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" },
			{ "pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation" }, { "mp3", "audio/mpeg" }, { "mp4", "video/mp4" }
		};

		/// <summary>문서마다 따로 저장하므로 트랜잭션 밖에서 부른다. parentId 는 공간이나 문서</summary>
		public static List<Result> Run(long parentId, IEnumerable<Source> uploads)
		{
			Work.Read(() => { Pages.RequireEditable(parentId); return 0; });
			var results = new List<Result>();
			foreach (var upload in uploads)
			{
				string name = upload.Name ?? "";
				if (Extension(name) != "zip")
				{
					results.Add(One(parentId, name, Bytes(upload.Content, int.MaxValue), new SortedDictionary<string, byte[]>(), new Dictionary<string, long>()));
					continue;
				}
				try { results.AddRange(Zip(parentId, upload.Content)); }
				catch (ApiException e) { results.Add(new Result { Name = name, Reason = e.Message }); }
				catch (IOException) { results.Add(Broken(name)); }
				catch (InvalidDataException) { results.Add(Broken(name)); }
				catch (ArgumentException) { results.Add(Broken(name)); }
				catch (NotSupportedException) { results.Add(Broken(name)); }
			}
			return results;
		}

		static Result Broken(string name) { return new Result { Name = name, Reason = "ZIP 파일을 읽을 수 없습니다." }; }

		static byte[] Bytes(Stream source, long limit)
		{
			using (var all = new MemoryStream())
			{
				var part = new byte[81920];
				for (int read; all.Length < limit && (read = source.Read(part, 0, (int)Math.Min(part.Length, limit - all.Length))) > 0;) all.Write(part, 0, read);
				return all.ToArray();
			}
		}

		static List<Result> Zip(long parentId, Stream upload)
		{
			var entries = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
			long left = MaxBytes;
			// 이름이 UTF-8 이 아닌 ZIP 은 깨진 제목으로 만들지 않고 거절한다
			using (var zip = new ZipArchive(upload, ZipArchiveMode.Read, true, new UTF8Encoding(false, true)))
			{
				foreach (var entry in zip.Entries)
				{
					if (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.StartsWith("__MACOSX/", StringComparison.Ordinal)) continue;
					// 압축을 푼 실제 크기로 센다
					byte[] bytes;
					using (var source = entry.Open()) bytes = Bytes(source, left + 1);
					left -= bytes.Length;
					if (left < 0 || entries.Count >= MaxEntries) throw ApiException.BadRequest("ZIP 은 파일 " + MaxEntries + "개, 압축을 푼 크기 200 MB까지 가져올 수 있습니다.");
					entries[entry.FullName.Replace('\\', '/')] = bytes;
				}
			}
			bool exported = entries.Keys.Any(n => Exported.IsMatch(n));
			var created = new Dictionary<string, long>();
			var results = new List<Result>();
			foreach (string name in entries.Keys)
			{
				// DIMPage 가 만든 ZIP 에서는 목차와 첨부 파일을 문서로 만들지 않는다
				if (exported && !name.StartsWith("pages/", StringComparison.Ordinal) || !Documents.Contains(Extension(name))) continue;
				results.Add(One(parentId, name, entries[name], entries, created));
			}
			if (results.Count == 0) throw ApiException.BadRequest("ZIP 안에 가져올 문서(html, md, txt)가 없습니다.");
			return results;
		}

		/// <summary>created 는 내보낼 때의 ID 와 새 ID. 상위 문서가 같이 있으면 구조를 되살린다</summary>
		static Result One(long parentId, string name, byte[] bytes, SortedDictionary<string, byte[]> entries, Dictionary<string, long> created)
		{
			try
			{
				var attached = new List<Binary>();
				Node source;
				switch (Extension(name))
				{
					case "html":
					case "htm": source = Html.Document(Decode(bytes)); break;
					case "md": source = Html.Document(Markdown.ToHtml(Utf8(bytes))); break;
					case "txt": source = Plain(Utf8(bytes)); break;
					default: throw ApiException.BadRequest("html, md, txt, zip 파일만 가져올 수 있습니다.");
				}
				var doc = Read(name, source, entries, attached);
				long parent;
				if (!created.TryGetValue(Meta(source, "parent"), out parent)) parent = parentId;
				var page = Work.Write(() => Write(parent, doc, attached));
				string id = Meta(source, "id");
				if (id != "") created[id] = page.Id;
				return new Result { Name = name, Ok = true, PageId = page.Id };
			}
			catch (ApiException e) { return new Result { Name = name, Reason = e.Message }; }
			catch (Exception) { return new Result { Name = name, Reason = "내용을 읽을 수 없습니다." }; }
		}

		static Doc Read(string name, Node source, SortedDictionary<string, byte[]> entries, List<Binary> attached)
		{
			bool exported = Meta(source, "id") != "";
			var body = (exported ? source.Find("article").FirstOrDefault() : null) ?? source.Children[1];
			string title = exported ? Meta(source, "title") : Html.Title(source);
			if (!exported)
			{
				var heading = body.Find("h1").FirstOrDefault();
				if (heading != null)
				{
					title = heading.InnerText();
					heading.Remove();
				}
				if (title.Blank()) title = Regex.Replace(name.Substring(name.LastIndexOf('/') + 1), @"\.[^.]+\z", "");
				// 우리 편집기의 제목은 h2 부터 쓴다
				foreach (var h1 in body.Find("h1")) h1.Name = "h2";
				foreach (var hidden in body.Find("script", "style", "noscript")) hidden.Remove();
			}
			foreach (var image in body.Find("img"))
			{
				string path = Resolve(name, image["src"]);
				byte[] found;
				if (!entries.TryGetValue(path, out found)) image.Remove();
				else image["src"] = Attach(attached, path.Substring(path.LastIndexOf('/') + 1), found);
			}
			var files = source.All().FirstOrDefault(n => n["id"] == "dimpage-files");
			if (files != null)
			{
				foreach (var link in files.Find("a").Where(a => a.Has("href")))
				{
					byte[] found;
					if (entries.TryGetValue(Resolve(name, link["href"]), out found)) Attach(attached, link.InnerText(), found);
				}
			}
			// 다른 파일을 가리키던 상대 주소는 새 위치에서 열리지 않는다
			foreach (var link in body.Find("a").Where(a => a.Has("href") && !Outside.IsMatch(a["href"]))) link.Unset("href");
			foreach (var macro in body.All().Where(n => n["data-macro"] == "include").ToList()) macro.Remove();
			string board = Meta(source, "board");
			return new Doc { Title = title.Cut(500), Kind = exported ? Meta(source, "kind") : "페이지", Html = body.InnerHtml(), Board = board == "" ? null : board };
		}

		/// <summary>본문이 임시로 쓸 그림 주소. 같은 파일은 한 번만 넣는다</summary>
		static string Attach(List<Binary> attached, string name, byte[] bytes)
		{
			var file = attached.FirstOrDefault(b => b.Bytes == bytes);
			if (file == null) attached.Add(file = new Binary { Key = "import-" + attached.Count, Name = name, Bytes = bytes });
			return file.Key;
		}

		/// <summary>가져온 문서 하나를 한 트랜잭션으로 만든다. 실패하면 그 문서만 되돌아간다</summary>
		static Page Write(long parentId, Doc doc, List<Binary> attached)
		{
			long id = Pages.Create(parentId, doc.Title, doc.Kind).Id;
			string content = doc.Html;
			foreach (var file in attached)
			{
				if (file.Bytes.Length > Files.Limit) throw ApiException.BadRequest("50 MB를 넘는 파일은 첨부할 수 없습니다.");
				string type;
				Types.TryGetValue(Extension(file.Name), out type);
				string fileId = Files.Store(id, file.Name, type, new MemoryStream(file.Bytes)).Id;
				content = content.Replace("\"" + file.Key + "\"", "\"/api/files/" + fileId + "\"");
			}
			Pages.SaveDraft(id, doc.Title, content, doc.Board == null ? null : Json.Parse(doc.Board), Pages.Row(id).Revision);
			Versions.Snapshot(id, Reason.Import, null, null);
			return Pages.Get(id);
		}

		static string Meta(Node doc, string name)
		{
			return doc.Find("meta").Where(m => m["name"].Same("dimpage-" + name)).Select(m => m["content"]).FirstOrDefault() ?? "";
		}

		/// <summary>base 파일에서 본 link 의 ZIP 안 경로. ZIP 밖을 가리키면 빈 글자</summary>
		static string Resolve(string file, string link)
		{
			// data: 주소는 매우 길 수 있어 풀기 전에 거른다
			if (Scheme.IsMatch(link)) return "";
			string path = Uri.UnescapeDataString(Regex.Replace(link, "[?#][\\s\\S]*$", ""));
			var parts = new List<string>();
			if (!path.StartsWith("/", StringComparison.Ordinal)) path = file.Substring(0, file.LastIndexOf('/') + 1) + path;
			foreach (string part in path.TrimStart('/').Split('/'))
			{
				if (part == ".") continue;
				if (part != "..") parts.Add(part);
				else if (parts.Count == 0) return "";
				else parts.RemoveAt(parts.Count - 1);
			}
			return string.Join("/", parts);
		}

		static Node Plain(string text)
		{
			var doc = Html.Shell("");
			var parts = Regex.Split(text, LineEnd + "{2,}").ToList();
			while (parts.Count > 1 && parts[parts.Count - 1] == "") parts.RemoveAt(parts.Count - 1);
			foreach (string part in parts)
			{
				var p = doc.Children[1].Add("p");
				string[] rows = Regex.Split(part, LineEnd);
				for (int i = 0; i < rows.Length; i++)
				{
					if (i > 0) p.Add("br");
					if (rows[i] != "") p.AddText(rows[i]);
				}
			}
			return doc;
		}

		static string Utf8(byte[] bytes) { return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'); }

		/// <summary>BOM, meta 에 적힌 문자 집합, UTF-8 순서로 정한다</summary>
		static string Decode(byte[] bytes)
		{
			using (var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true))
			{
				string text = reader.ReadToEnd();
				bool marked = reader.CurrentEncoding.CodePage != Encoding.UTF8.CodePage || bytes.Length > 2 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
				if (marked) return text;
				foreach (var meta in Html.Document(text).Find("meta"))
				{
					string name = meta["charset"];
					if (name == "" && meta["http-equiv"].Same("content-type")) name = Regex.Match(meta["content"], "charset=\\s*[\"']?([^\\s;\"']+)", RegexOptions.IgnoreCase).Groups[1].Value;
					if (name == "") continue;
					try { return Encoding.GetEncoding(name.Trim()).GetString(bytes); }
					catch (ArgumentException) { return text; }
				}
				return text;
			}
		}

		static string Extension(string name) { return name.Substring(name.LastIndexOf('.') + 1).ToLowerInvariant(); }
	}
}
