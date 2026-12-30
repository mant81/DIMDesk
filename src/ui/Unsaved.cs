using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DIMDesk
{
	/// <summary>
	/// DB 에 저장하지 못한 문서 내용을 이 PC 의 파일로 남긴다. 그 문서를 다시 열 때 되살린다.
	/// 자료 폴더의 unsaved 아래에 사용자와 문서마다 하나씩 둔다. DB 와 백업에는 넣지 않는다
	/// </summary>
	static class Unsaved
	{
		static string Location(long userId, long pageId) { return Path.Combine(Paths.Data, "unsaved", userId + "-" + pageId + ".json"); }

		/// <summary>남기지 못해도 오류를 내지 않는다. 남겼으면 true</summary>
		public static bool Keep(long userId, long pageId, PageDraft draft)
		{
			string path = Location(userId, pageId), part = path + ".part";
			var bytes = new UTF8Encoding(false).GetBytes(Json.Write(new Dictionary<string, object>
			{
				{ "at", Clock.Text(Clock.Now()) }, { "title", draft.Title }, { "content", draft.Content }, { "board", draft.Board == null ? null : Json.Write(draft.Board) }
			}));
			try
			{
				Directory.CreateDirectory(Path.GetDirectoryName(path));
				// 쓰다 꺼져도 앞서 남긴 것이 깨지지 않게 다 쓴 뒤에 바꾼다
				using (var file = new FileStream(part, FileMode.Create))
				{
					file.Write(bytes, 0, bytes.Length);
					file.Flush(true);
				}
				if (File.Exists(path)) File.Replace(part, path, null);
				else File.Move(part, path);
				return true;
			}
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
			return false;
		}

		/// <summary>없거나 읽을 수 없으면 null. at 은 남긴 시각(UTC)</summary>
		public static PageDraft Load(long userId, long pageId, out DateTime at)
		{
			at = DateTime.MinValue;
			try
			{
				string path = Location(userId, pageId);
				if (!File.Exists(path)) return null;
				var node = Json.Parse(File.ReadAllText(path, Encoding.UTF8));
				string board = Json.Get(node, "board") as string;
				at = Clock.Parse(Json.Str(node, "at"));
				return new PageDraft { Title = Json.Str(node, "title"), Content = Json.Str(node, "content"), Board = board == null ? null : Json.Parse(board) };
			}
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
			catch (FormatException) { }
			return null;
		}

		public static void Drop(long userId, long pageId)
		{
			try { File.Delete(Location(userId, pageId)); }
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
		}
	}
}
