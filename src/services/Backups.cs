using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DIMDesk
{
	/// <summary>DB 전체와 첨부를 ZIP 하나로 만든다. DIMPage 와 형식이 같아 서로 옮길 수 있다</summary>
	static class Backups
	{
		public class Backup
		{
			public string Name { get; set; }
			public long Size { get; set; }
		}

		public class Check
		{
			public string Name { get; set; }
			public string Expected { get; set; }
			public string Actual { get; set; }
			public bool Ok { get; set; }
		}

		class Manifest
		{
			public string CreatedAt { get; set; }
			public string Schema { get; set; }
			public Dictionary<string, object> Tables { get; set; }
			/// <summary>첨부 ID 와 SHA-256</summary>
			public Dictionary<string, object> Files { get; set; }
			public List<object> Missing { get; set; }
		}

		public static readonly string[] Tables = { "app_user", "page", "page_version", "attachment", "space_member", "favorite", "page_permission",
			"page_label", "user_group", "user_group_member", "space_group", "page_comment", "notification", "user_template", "template_favorite",
			"page_watch", "page_editor", "page_reaction", "follow", "audit_log", "app_setting", "api_token", "webhook", "webhook_delivery" };
		/// <summary>res/schema.sql 과 같은 DIMPage 의 DB 구조 버전</summary>
		const string Schema = "8", ManifestName = "manifest.json", ZoneName = "timezone.txt";
		static readonly Regex NameShape = new Regex(@"^dimpage-[0-9]{8}-[0-9]{6}(-auto)?\.zip\z"), FileId = new Regex(@"^[0-9a-f-]{36}\z");
		static readonly object Writing = new object();
		/// <summary>검증 항목의 이름. 백업은 온전하지만 원본에 첨부 파일이 없었다</summary>
		public const string MissingFiles = "백업할 때 없던 첨부 파일";

		public static List<Backup> List()
		{
			if (!Directory.Exists(Paths.Backups)) return new List<Backup>();
			return new DirectoryInfo(Paths.Backups).GetFiles().Where(f => NameShape.IsMatch(f.Name)).OrderByDescending(f => f.Name, StringComparer.Ordinal)
				.Select(f => new Backup { Name = f.Name, Size = f.Length }).ToList();
		}

		/// <summary>한 시점의 내용을 읽는다. 그동안 다른 저장을 막지 않도록 트랜잭션 밖에서 부른다. 다 쓴 뒤에 이름을 바꿔 쓰다 만 파일이 백업으로 보이지 않게 한다</summary>
		public static Backup Create(bool auto)
		{
			lock (Writing)
			{
				Directory.CreateDirectory(Paths.Backups);
				// 쓰는 도중에 꺼졌을 때 남은 것
				foreach (string old in Directory.GetFiles(Paths.Backups, "writing*.tmp")) File.Delete(old);
				string name = "dimpage-" + Clock.Local(Clock.Now()).ToString("yyyyMMdd-HHmmss") + (auto ? "-auto" : "") + ".zip";
				string path = Path.Combine(Paths.Backups, name), temp = Path.Combine(Paths.Backups, "writing" + Guid.NewGuid().ToString("N") + ".tmp");
				try
				{
					using (var file = new FileStream(temp, FileMode.CreateNew))
					{
						Work.Read(() => { Write(file); return 0; });
						file.Flush(true);
					}
					File.Delete(path);
					File.Move(temp, path);
				}
				finally { File.Delete(temp); }
				Work.Write(() => Audit.Record("백업", name, null, null));
				return new Backup { Name = name, Size = new FileInfo(path).Length };
			}
		}

		static void Write(Stream output)
		{
			var manifest = new Manifest { CreatedAt = Clock.Text(Clock.Local(Clock.Now())), Schema = Schema, Tables = new Dictionary<string, object>(), Files = new Dictionary<string, object>(), Missing = new List<object>() };
			using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true, Encoding.UTF8))
			{
				foreach (string table in Tables)
				{
					var types = Types(Work.Db, table);
					long count = 0;
					using (var writer = new StreamWriter(zip.CreateEntry(Entry(table)).Open(), new UTF8Encoding(false)))
					{
						Work.Db.Each("select * from " + table, row =>
						{
							// SQLite 는 참거짓을 0 과 1 로 준다
							foreach (string name in types.Keys.Where(n => types[n] == "boolean" && row[n] is long)) row[name] = (long)row[name] != 0;
							// DIMPage 는 서버의 현지 시각을 적는다. 우리도 고른 타임존의 시각으로 적어 그대로 옮겨지게 한다
							foreach (string name in types.Keys.Where(n => IsTime(types[n]) && row[n] is string)) row[name] = Clock.Text(Clock.Local(Clock.Parse((string)row[name])));
							writer.Write(Json.Write(row) + "\n");
							count++;
						});
					}
					manifest.Tables[table] = count;
				}
				foreach (string id in Work.Db.Column<string>("select id from attachment order by id"))
				{
					string path = Path.Combine(Paths.Files, id);
					if (!File.Exists(path)) { manifest.Missing.Add(id); continue; }
					using (var source = File.OpenRead(path))
					using (var target = zip.CreateEntry("files/" + id).Open()) manifest.Files[id] = Copy(source, target);
				}
				// DIMPage 는 모르는 항목을 읽지 않는다
				using (var writer = new StreamWriter(zip.CreateEntry(ZoneName).Open(), new UTF8Encoding(false))) writer.Write(Clock.Zone.Id);
				using (var writer = new StreamWriter(zip.CreateEntry(ManifestName).Open(), new UTF8Encoding(false))) writer.Write(Json.Write(manifest));
			}
		}

		static bool IsTime(string type) { return type.StartsWith("datetime", StringComparison.Ordinal); }

		/// <summary>모든 시각을 바꾼다</summary>
		public static void Shift(Db db, Func<DateTime, DateTime> change)
		{
			foreach (string table in Tables)
			{
				foreach (string name in Types(db, table).Where(t => IsTime(t.Value)).Select(t => t.Key))
				{
					foreach (var row in db.Rows("select rowid as row_no, " + name + " as at from " + table + " where " + name + " is not null").ToList())
						db.Execute("update " + table + " set " + name + " = ? where rowid = ?", change(Clock.Parse((string)row["at"])), row["row_no"]);
				}
			}
		}

		static string Entry(string table) { return "db/" + table + ".ndjson"; }

		/// <summary>날마다 만든 백업만 최근 것부터 남긴다. 직접 만든 백업은 지우지 않는다</summary>
		public static void KeepAuto(int count)
		{
			foreach (var old in List().Where(b => b.Name.EndsWith("-auto.zip", StringComparison.Ordinal)).Skip(count)) File.Delete(Path.Combine(Paths.Backups, old.Name));
		}

		/// <summary>메모리에 만든 빈 DB 에 되살려 보고 건수, 관계, 첨부 해시를 백업할 때와 비교한다. 쓰던 DB 는 건드리지 않는다</summary>
		public static List<Check> Verify(string name)
		{
			string path = name != null && NameShape.IsMatch(name) ? Path.Combine(Paths.Backups, name) : null;
			if (path == null || !File.Exists(path)) throw ApiException.NotFound("백업이 없습니다.");
			var checks = new List<Check>();
			Open(path, (zip, manifest) =>
			{
				checks.Add(Compare("DB 구조 버전", manifest.Schema, Schema));
				if (manifest.Schema != Schema) return;
				using (var target = new Db(":memory:"))
				{
					target.Script(Assets.Text("schema.sql"));
					target.Transaction(true, () => { Load(zip, target); return 0; });
					foreach (string table in Tables) checks.Add(Compare(table, Json.Str(manifest.Tables, table), target.Scalar<long>("select count(*) from " + table)));
					checks.Add(Compare("주인 없는 이력", 0, target.Scalar<long>("select count(*) from page_version v left join page p on p.id = v.page_id where p.id is null")));
					checks.Add(Compare("주인 없는 권한", 0, target.Scalar<long>("select count(*) from page_permission v left join page p on p.id = v.page_id where p.id is null")));
				}
				int same = 0;
				foreach (var file in manifest.Files)
				{
					var entry = zip.GetEntry("files/" + file.Key);
					if (entry == null) continue;
					using (var source = entry.Open()) if (Copy(source, Stream.Null) == Json.Str(file.Value)) same++;
				}
				checks.Add(Compare("첨부 내용(해시)", manifest.Files.Count, same));
				checks.Add(Compare(MissingFiles, 0, manifest.Missing.Count));
			});
			return checks;
		}

		/// <summary>처음 설치한 빈 DB 에만 되살린다. 쓰던 DB 를 덮어쓰지 않는다. Work.Write 안에서 부른다</summary>
		public static void Restore(string path)
		{
			if (Work.Db.Scalar<long>("select count(*) from app_user") != 0 || Work.Db.Scalar<long>("select count(*) from page") > 1)
				throw ApiException.Conflict("복구는 한 번도 실행하지 않은 빈 DB 에만 할 수 있습니다.");
			Open(path, (zip, manifest) =>
			{
				if (manifest.Schema != Schema) throw ApiException.BadRequest("백업의 DB 구조 버전(" + manifest.Schema + ")이 지금(" + Schema + ")과 다릅니다. 백업을 만든 버전의 프로그램으로 복구하세요.");
				Load(zip, Work.Db);
				Directory.CreateDirectory(Paths.Files);
				foreach (string id in manifest.Files.Keys)
				{
					// 이름은 UUID 뿐이다. 조작한 백업이 저장소 밖에 쓰지 못하게 한다
					var entry = FileId.IsMatch(id) ? zip.GetEntry("files/" + id) : null;
					if (entry == null) throw ApiException.BadRequest("백업의 첨부 이름이 올바르지 않습니다.");
					using (var source = entry.Open())
					using (var target = File.Create(Path.Combine(Paths.Files, id)))
					{
						source.CopyTo(target);
						target.Flush(true);
					}
				}
			});
			Audit.Record("복구", Path.GetFileName(path), null, null);
		}

		static void Open(string path, Action<ZipArchive, Manifest> job)
		{
			try
			{
				using (var file = File.OpenRead(path))
				using (var zip = new ZipArchive(file, ZipArchiveMode.Read, false, Encoding.UTF8))
				{
					var entry = zip.GetEntry(ManifestName);
					if (entry == null) throw ApiException.BadRequest("DIMPage 백업 파일이 아닙니다.");
					object json;
					using (var reader = new StreamReader(entry.Open(), Encoding.UTF8)) json = Json.Parse(reader.ReadToEnd());
					job(zip, new Manifest
					{
						Schema = Json.Str(json, "schema"),
						Tables = Json.Get(json, "tables") as Dictionary<string, object> ?? new Dictionary<string, object>(),
						Files = Json.Get(json, "files") as Dictionary<string, object> ?? new Dictionary<string, object>(),
						Missing = Json.Items(Json.Get(json, "missing"))
					});
				}
			}
			catch (InvalidDataException e) { throw Broken(e); }
			catch (FormatException e) { throw Broken(e); }
			catch (DbException e) { throw Broken(e); }
		}

		static ApiException Broken(Exception e) { return ApiException.BadRequest("백업 파일을 읽을 수 없습니다. " + e.Message); }

		static void Load(ZipArchive zip, Db target)
		{
			// 백업한 곳의 타임존. DIMPage 의 백업에는 없으므로 지금 고른 타임존으로 본다
			TimeZoneInfo zone = null;
			if (zip.GetEntry(ZoneName) != null) using (var reader = new StreamReader(zip.GetEntry(ZoneName).Open(), Encoding.UTF8)) zone = Clock.Find(reader.ReadToEnd());
			// 처음에 넣은 개인 페이지를 비운다
			target.Execute("delete from page");
			foreach (string table in Tables)
			{
				var types = Types(target, table);
				var entry = zip.GetEntry(Entry(table));
				if (entry == null) throw ApiException.BadRequest("백업에 " + table + " 이(가) 없습니다.");
				using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
				{
					for (string line; (line = reader.ReadLine()) != null;)
					{
						var row = Json.Parse(line) as Dictionary<string, object>;
						if (row == null) throw new FormatException(table);
						// 열 이름은 지금 DB 의 것만 쓴다
						var names = types.Keys.Where(row.ContainsKey).ToList();
						// DIMPage 는 시각의 끝자리 0 을 줄여 쓴다. 글자로 비교하므로 늘 같은 형식으로 맞춘다
						var values = names.Select(n => IsTime(types[n]) && row[n] is string ? Clock.Utc(Clock.Parse((string)row[n]), zone) : row[n]).ToArray();
						target.Execute("insert into " + table + " (" + string.Join(", ", names) + ") values (" + string.Join(", ", names.Select(n => "?")) + ")", values);
					}
				}
			}
		}

		/// <summary>열 이름과 스키마에 적은 자료형</summary>
		static Dictionary<string, string> Types(Db db, string table)
		{
			return db.Rows("pragma table_info(" + table + ")").ToDictionary(c => (string)c["name"], c => ((string)c["type"]).ToLowerInvariant());
		}

		static Check Compare(string name, object expected, object actual)
		{
			string left = Convert.ToString(expected), right = Convert.ToString(actual);
			return new Check { Name = name, Expected = left, Actual = right, Ok = left == right };
		}

		/// <summary>옮기면서 SHA-256 을 구한다</summary>
		static string Copy(Stream source, Stream target)
		{
			using (var sha = new SHA256Cng())
			using (var hashing = new CryptoStream(target, sha, CryptoStreamMode.Write))
			{
				source.CopyTo(hashing);
				hashing.FlushFinalBlock();
				return Passwords.Hex(sha.Hash);
			}
		}
	}
}
