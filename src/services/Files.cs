using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace DIMDesk
{
	/// <summary>첨부. 내용은 Paths.Files 아래에 ID 를 이름으로 둔다</summary>
	static class Files
	{
		public const long Limit = 50L * 1024 * 1024;

		static Db Db { get { return Work.Db; } }

		public static List<Attachment> List(long pageId)
		{
			Pages.Document(pageId);
			return ByPage(pageId);
		}

		/// <summary>권한을 보지 않고 문서의 첨부를 읽는다</summary>
		public static List<Attachment> ByPage(long pageId)
		{
			return Db.Query<Attachment>("select * from attachment where page_id = ? and deleted = 0 order by created_at, id", pageId);
		}

		/// <summary>권한을 보지 않고 읽는다. 없으면 null</summary>
		public static Attachment Row(string id) { return Db.One<Attachment>("select * from attachment where id = ?", id); }

		public static void UpdateDeleted(string id, bool deleted) { Db.Execute("update attachment set deleted = ? where id = ?", deleted, id); }

		/// <summary>휴지통 페이지를 포함한 전체 첨부. 복원한 페이지에서 바로 보이게 한다</summary>
		public static List<Attachment> Everything()
		{
			var list = Of(Pages.All());
			list.Reverse();
			return list;
		}

		/// <summary>휴지통에 없는 페이지의 전체 첨부. 새것이 앞에 온다</summary>
		public static List<Attachment> All() { return Of(Pages.Tree()); }

		static List<Attachment> Of(List<Page> pages)
		{
			var ids = new HashSet<long>(pages.Select(p => p.Id));
			return Db.Query<Attachment>("select * from attachment where deleted = 0 order by created_at desc, id").Where(f => ids.Contains(f.PageId)).ToList();
		}

		public static Attachment Upload(long pageId, string name, Stream content, string contentType = null)
		{
			Pages.Editable(pageId);
			if (content.Length > Limit) throw ApiException.BadRequest("50 MB를 넘는 파일은 첨부할 수 없습니다.");
			return Store(pageId, name, contentType, content);
		}

		/// <summary>권한을 확인한 페이지에 파일을 넣는다. 올린 파일 이름은 경로에 쓰이지 않는다</summary>
		public static Attachment Store(long pageId, string name, string contentType, Stream content)
		{
			var file = new Attachment
			{
				Id = Guid.NewGuid().ToString(),
				PageId = pageId,
				Name = DisplayName(name),
				ContentType = contentType == null || contentType.Length > 200 ? "application/octet-stream" : contentType,
				CreatedAt = Clock.Now()
			};
			Directory.CreateDirectory(Paths.Files);
			using (var target = new FileStream(PathOf(file.Id), FileMode.CreateNew))
			{
				content.CopyTo(target);
				file.SizeBytes = target.Length;
				// DB 에는 있는데 전원이 꺼져 파일이 비는 일이 없게 한다
				target.Flush(true);
			}
			Insert(file);
			return file;
		}

		static void Insert(Attachment file)
		{
			Db.Insert("insert into attachment (id, page_id, name, content_type, size_bytes, created_at) values (?, ?, ?, ?, ?, ?)",
				file.Id, file.PageId, file.Name, file.ContentType, file.SizeBytes, file.CreatedAt);
		}

		static string PathOf(string id) { return Path.Combine(Paths.Files, id); }

		/// <summary>지난 버전에서도 저장할 수 있도록 삭제한 첨부도 돌려준다</summary>
		public static Attachment Get(string id)
		{
			var file = Row(id);
			if (file == null) throw ApiException.NotFound("파일이 없습니다.");
			Pages.Document(file.PageId);
			return file;
		}

		/// <summary>내용이 있는 파일의 경로</summary>
		public static string Content(Attachment file)
		{
			string path = PathOf(file.Id);
			if (!File.Exists(path)) throw ApiException.NotFound("파일 내용이 없습니다.");
			return path;
		}

		static Attachment Living(string id)
		{
			var file = Get(id);
			if (file.Deleted) throw ApiException.NotFound("파일이 없습니다.");
			Pages.Editable(file.PageId);
			return file;
		}

		/// <summary>삭제 전 상태를 이력에 남기고 목록에서만 뺀다. 내용은 복원을 위해 보관한다</summary>
		public static void Delete(string id)
		{
			var file = Living(id);
			Versions.Snapshot(file.PageId, Reason.BeforeDelete, null, null);
			UpdateDeleted(id, true);
		}

		/// <summary>이전 파일은 이력에 남기고 새 파일로 바꾼다. 본문에 넣은 그림도 새 파일을 가리키게 한다</summary>
		public static Attachment Replace(string id, string name, Stream content, string contentType = null)
		{
			var old = Living(id);
			Versions.Snapshot(old.PageId, Reason.BeforeReplace, null, null);
			UpdateDeleted(id, true);
			var next = Upload(old.PageId, name, content, contentType);
			var page = Pages.Row(old.PageId);
			if (page.Content.Contains(id))
			{
				page.Content = page.Content.Replace(id, next.Id);
				Pages.UpdateDraft(page);
			}
			// 바로 앞에서 교체 전 상태를 남겼으므로 달라진 것은 이 파일뿐이다
			Versions.Snapshot(old.PageId, Reason.Replace, null, null);
			return next;
		}

		/// <summary>다른 페이지에 같은 파일을 하나 더 만든다</summary>
		public static Attachment Duplicate(Attachment source, long pageId)
		{
			var copy = new Attachment
			{
				Id = Guid.NewGuid().ToString(),
				PageId = pageId,
				Name = source.Name,
				ContentType = source.ContentType,
				SizeBytes = source.SizeBytes,
				CreatedAt = Clock.Now()
			};
			using (var from = File.OpenRead(Content(source)))
			using (var target = new FileStream(PathOf(copy.Id), FileMode.CreateNew))
			{
				from.CopyTo(target);
				target.Flush(true);
			}
			Insert(copy);
			return copy;
		}

		/// <summary>저장소에서 파일 내용을 지운다. 이미 없으면 넘어간다</summary>
		public static void Erase(List<string> ids)
		{
			foreach (string id in ids)
			{
				try { File.Delete(PathOf(id)); }
				catch (IOException e) { Trace.TraceWarning("첨부 파일을 지우지 못했습니다. id=" + id + " " + e.Message); }
				catch (UnauthorizedAccessException e) { Trace.TraceWarning("첨부 파일을 지우지 못했습니다. id=" + id + " " + e.Message); }
			}
		}

		static string DisplayName(string original)
		{
			string name = (original ?? "").Replace('\\', '/');
			name = name.Substring(name.LastIndexOf('/') + 1).Trim();
			if (name == "" || name.Length > 300) throw ApiException.BadRequest("파일 이름이 올바르지 않습니다.");
			return name;
		}
	}
}
