using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace DIMDesk
{
	/// <summary>내보내기와 가져오기, 마크다운, 관리, 보존 기간, 백업과 복구</summary>
	class OperationTests
	{
		[Test]
		public void DataSitsInLocalAppData()
		{
			string before = Environment.GetEnvironmentVariable("DIMDESK_DATA");
			Environment.SetEnvironmentVariable("DIMDESK_DATA", null);
			try
			{
				string home = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), "DIMDesk");
				Assert.Equal(home, Paths.Data);
				Assert.Equal(Path.Combine(home, "dimdesk.db"), Paths.Database);
				Assert.Equal(Path.Combine(home, "files"), Paths.Files);
				Assert.Equal(Path.Combine(home, "backups"), Paths.Backups);
			}
			finally { Environment.SetEnvironmentVariable("DIMDESK_DATA", before); }
		}

		[Test]
		public void OldDataInUseIsNotCopied()
		{
			string root = Path.Combine(Paths.Data, "busy"), old = Path.Combine(root, "SoonPage"), now = Path.Combine(root, "data");
			Directory.CreateDirectory(old);
			using (var used = new FileStream(Path.Combine(old, "soonpage.db"), FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite))
			{
				bool stopped = false;
				try { Paths.Adopt(old, now); }
				catch (IOException) { stopped = true; }
				Assert.True(stopped, "쓰는 중인 DB 를 복사했습니다");
			}
			Assert.False(Directory.Exists(now));
			Paths.Adopt(old, now);
			Assert.True(File.Exists(Path.Combine(now, "dimdesk.db")));
		}

		[Test]
		public void OldNameDataIsAdopted()
		{
			string root = Path.Combine(Paths.Data, "adopt"), old = Path.Combine(root, "SoonPage"), now = Path.Combine(root, "DIMDesk");
			Directory.CreateDirectory(Path.Combine(old, "files"));
			foreach (string name in new[] { "soonpage.db", "soonpage.db-wal", "login.dat", "files/a" }) File.WriteAllText(Path.Combine(old, name), name);
			Paths.Adopt(old, now);
			Assert.Equal("soonpage.db", File.ReadAllText(Path.Combine(old, "soonpage.db")));
			Assert.Equal("soonpage.db", File.ReadAllText(Path.Combine(now, "dimdesk.db")));
			Assert.Equal("soonpage.db-wal", File.ReadAllText(Path.Combine(now, "dimdesk.db-wal")));
			Assert.True(File.Exists(Path.Combine(now, "login.dat")) && File.Exists(Path.Combine(now, "files/a")));
			// 새 자료가 있으면 옛 폴더를 건드리지 않는다
			File.WriteAllText(Path.Combine(old, "soonpage.db"), "둘째");
			Paths.Adopt(old, now);
			Assert.Equal("둘째", File.ReadAllText(Path.Combine(old, "soonpage.db")));
			Assert.Equal("soonpage.db", File.ReadAllText(Path.Combine(now, "dimdesk.db")));
		}

		readonly Actor admin = Actor.Admin(), bob;
		readonly long space;

		public OperationTests()
		{
			space = admin.Write(() => Pages.CreateSpace("팀" + Guid.NewGuid())).Id;
			bob = Actor.Member(admin, "bob", space, Role.VIEWER);
		}

		static long Count(string from, params object[] args) { return Work.Read(() => Work.Db.Scalar<long>("select count(*) from " + from, args)); }

		// ---- 내보내기와 가져오기 ----

		byte[] Export(Actor who, long id, bool children)
		{
			var zip = new MemoryStream();
			who.Read(() => { Exporter.Write(Exporter.Collect(id, children), zip); return 0; });
			return zip.ToArray();
		}

		static List<Importer.Result> Import(Actor who, long parent, string name, byte[] content)
		{
			return who.As(() => Importer.Run(parent, new[] { new Importer.Source { Name = name, Content = new MemoryStream(content) } }));
		}

		static List<Importer.Result> Import(Actor who, long parent, string name, string text) { return Import(who, parent, name, Encoding.UTF8.GetBytes(text)); }

		Page Imported(string name, string text)
		{
			var result = Import(admin, space, name, text)[0];
			Assert.True(result.Ok, result.Reason);
			return admin.Get(result.PageId.Value);
		}

		static byte[] Zip(params string[] nameAndText)
		{
			var stream = new MemoryStream();
			using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true, Encoding.UTF8))
			{
				for (int i = 0; i < nameAndText.Length; i += 2)
				{
					using (var writer = new StreamWriter(zip.CreateEntry(nameAndText[i]).Open())) writer.Write(nameAndText[i + 1]);
				}
			}
			return stream.ToArray();
		}

		static Dictionary<string, string> Unzip(byte[] bytes)
		{
			using (var zip = new ZipArchive(new MemoryStream(bytes)))
			{
				return zip.Entries.ToDictionary(e => e.FullName, e => { using (var reader = new StreamReader(e.Open())) return reader.ReadToEnd(); });
			}
		}

		[Test]
		public void ExportRoundTripKeepsStructureAndHidesRestricted()
		{
			long top = admin.Page(space, "내보낼 문서");
			string file = admin.Upload(top, "그림.txt", "hello").Id;
			admin.Put(top, "내보낼 문서", "<h2>제목</h2><p>본문 <img src=\"/api/files/" + file + "\"></p><div data-macro=\"toc\"></div>", "[{\"title\":\"일\",\"status\":1,\"owner\":\"bob\",\"date\":\"\"}]");
			admin.Save(top);
			admin.Save(admin.Page(top, "딸린 문서"));
			long secret = admin.Page(top, "제한 문서");
			admin.Save(secret);
			admin.Write(() => { Pages.Restrict(secret, "VIEW", null); });
			byte[] zip = Export(admin, top, true);
			var entries = Unzip(zip);
			string all = string.Concat(entries.Values);
			Assert.True(all.Contains("딸린 문서") && all.Contains("hello") && all.Contains("진행 중") && all.Contains("<li>제목</li>"), all);
			Assert.False(all.Contains("제한 문서"), all);
			Assert.True(entries["index.html"].Contains("보기나 편집을 제한한 문서 1개는 넣지 않았습니다."));
			long target = admin.Page(space, "가져올 곳");
			var result = Import(admin, target, "a.zip", zip);
			Assert.Equal(2, result.Count);
			long copy = result[0].PageId.Value;
			Assert.Equal(copy, admin.Get(result[1].PageId.Value).ParentId);
			var page = admin.Get(copy);
			Assert.True(page.Content.Contains("<img src=\"/api/files/") && !page.Content.Contains(file) && page.Content.Contains("<div data-macro=\"toc\"></div>"), page.Content);
			Assert.Equal(admin.Get(top).Board, page.Board);
			Assert.Equal("hello", admin.Content(admin.FilesOf(copy).Single().Id));
			Assert.Equal("가져오기", admin.History(copy)[0].Reason);
			var md = Imported("메모.md", "# 큰 제목\n\n본문 **굵게**<script>x</script>\n\n|a|b|\n|-|-|\n|1|2|");
			Assert.Equal("큰 제목", md.Title);
			Assert.True(md.Content.Contains("<table") && md.Content.Contains("<strong>굵게</strong>") && !md.Content.Contains("script"), md.Content);
			Assert.Equal("html, md, txt, zip 파일만 가져올 수 있습니다.", Import(admin, target, "x.exe", new byte[3])[0].Reason);
			Assert.Equal("ZIP 파일을 읽을 수 없습니다.", Import(admin, target, "x.zip", new byte[3])[0].Reason);
			Assert.Equal("ZIP 안에 가져올 문서(html, md, txt)가 없습니다.", Import(admin, target, "x.zip", Zip("a.png", ""))[0].Reason);
			Assert.Fails(403, () => Import(bob, target, "a.md", "a"));
			// 뷰어는 저장 전 초안을 내보내지 못한다
			admin.Put(top, "아직 비밀", "<p>비밀 초안</p>");
			Assert.False(string.Concat(Unzip(Export(bob, top, false)).Values).Contains("비밀"));
		}

		[Test]
		public void ImportReadsTextAndForeignHtml()
		{
			Assert.Equal("<p>가<br>나</p><p>다 &lt;b&gt;</p>", Imported("글.txt", "\uFEFF가\r\n나\r\n\r\n다 <b>\r\n\r\n").Content);
			Assert.Equal("글", Imported("폴더/글.txt", "x").Title);
			byte[] korean = Encoding.GetEncoding("euc-kr").GetBytes("<html><head><meta charset='euc-kr'><title>한글 제목</title></head><body><p>본문</p><a href='b.html'>옆</a><a href='https://a.b'>밖</a></body></html>");
			var page = admin.Get(Import(admin, space, "k.html", korean)[0].PageId.Value);
			Assert.Equal("한글 제목", page.Title);
			Assert.Equal("<p>본문</p><a>옆</a><a href=\"https://a.b\">밖</a>", page.Content);
			// 폴더가 있는 ZIP. 그림의 상대 주소를 따라가고, ZIP 밖을 가리키면 뺀다
			var results = Import(admin, space, "z.zip", Zip("docs/a.html", "<h1>A</h1><h1>둘</h1><img src='../img/%EA%B7%B8%EB%A6%BC.png?x'><img src='../../etc'><img src='data:image/png;base64," + new string('A', 70000) + "'>",
				"docs/b.md", "B 글", "img/그림.png", "png"));
			Assert.Equal(new[] { "docs/a.html", "docs/b.md" }, results.Select(r => r.Name));
			var pages = results.Select(r => admin.Get(r.PageId.Value)).ToList();
			Assert.Equal(space, pages[1].ParentId, "서로 관계없는 문서는 나란히 둔다");
			var image = admin.FilesOf(pages[0].Id).Single();
			Assert.Equal("image/png", image.ContentType);
			Assert.Equal("<h2>둘</h2><img src=\"/api/files/" + image.Id + "\">", pages[0].Content);
		}

		[Test]
		public void MarkdownMatchesCommonMark()
		{
			// 결과는 DIMPage 가 쓰는 commonmark-java 0.24 로 만들었다
			foreach (string[] pair in new[]
			{
				new[] { "- 가\n- 나\n  - 다\n\n  둘째", "<ul>\n<li>\n<p>가</p>\n</li>\n<li>\n<p>나</p>\n<ul>\n<li>다</li>\n</ul>\n<p>둘째</p>\n</li>\n</ul>\n" },
				new[] { "3. 셋\n4. 넷", "<ol start=\"3\">\n<li>셋</li>\n<li>넷</li>\n</ol>\n" },
				new[] { "```js x\na < b\n```", "<pre><code class=\"language-js\">a &lt; b\n</code></pre>\n" },
				new[] { "|a|b|\n|:-|-:|\n|1\\|2|", "<table>\n<thead>\n<tr>\n<th align=\"left\">a</th>\n<th align=\"right\">b</th>\n</tr>\n</thead>\n<tbody>\n<tr>\n<td align=\"left\">1|2</td>\n<td align=\"right\"></td>\n</tr>\n</tbody>\n</table>\n" },
				new[] { "***둘*** a_b_c **한글**은", "<p><em><strong>둘</strong></em> a_b_c <strong>한글</strong>은</p>\n" },
				new[] { "[가][r] ![*나*](x.png \"t\")\n\n[r]: /u", "<p><a href=\"/u\">가</a> <img src=\"x.png\" alt=\"나\" title=\"t\" /></p>\n" },
				new[] { "제목\n---\n> 인용\n이어짐", "<h2>제목</h2>\n<blockquote>\n<p>인용\n이어짐</p>\n</blockquote>\n" }
			}) Assert.Equal(pair[1], Markdown.ToHtml(pair[0]), pair[0]);
			// 악의적으로 겹쳐도 끝난다
			foreach (string text in new[] { "[", "![", "*a_", ">", "- ", "<!--", "`a``" }) Markdown.ToHtml(string.Concat(Enumerable.Repeat(text, 20000)));
		}

		// ---- 관리 ----

		[Test]
		public void AuditHasNoSecretsAndIsForAdminsOnly()
		{
			var reads = new Func<object>[] { () => Admin.Stats(), () => Admin.Audit(null, null), () => Admin.Settings(), () => Admin.BackupList() };
			foreach (var read in reads)
			{
				bob.Denied(403, read);
				admin.Read(read);
			}
			Assert.Fails(403, () => bob.As(() => Admin.Backup()));
			Assert.Fails(403, () => bob.As(() => Admin.Verify("x")));
			long secret = admin.Page(space, "감사비밀제목");
			admin.Write(() => { Pages.Restrict(secret, "VIEW", null); });
			admin.Write(() => { Users.Update(bob.Id, null, null, "newpass99"); });
			string log = Json.Write(admin.Read(() => Admin.Audit(null, null)));
			Assert.True(log.Contains("페이지 제한 변경") && log.Contains("팀 멤버 변경") && log.Contains("사용자 추가"), log);
			Assert.False(log.Contains("감사비밀제목") || log.Contains("newpass99") || log.Contains("pass1234"), log);
			var found = admin.Read(() => Admin.Audit(" 비밀번호 ", null));
			Assert.True(found.Count > 0 && found.All(a => a.Action == "비밀번호 재설정"));
			Assert.True(admin.Read(() => Admin.Audit(null, found[0].Id)).All(a => a.Id < found[0].Id));
			Assert.Equal(Count("page where space = 0 and deleted = 0"), admin.Read(() => Admin.Stats())["문서"]);
		}

		[Test]
		public void LogsAreDailyAndOldOnesGoAfterThreeMonths()
		{
			Logs.Write("기록 확인");
			Func<string> read = () => { using (var file = new FileStream(Logs.Today, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var reader = new StreamReader(file)) return reader.ReadToEnd(); };
			Assert.True(System.Text.RegularExpressions.Regex.IsMatch(read(), @"\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}  INFO \d+ --- \[.*\] DIMDesk    : 기록 확인"), "Spring 과 같은 모양");
			// 화면 이동과 SQL 은 DEBUG 로, 넣은 값 없이 적는다
			Logs.Verbose = true;
			try { admin.Write(() => Work.Db.Execute("update page set title = ? where id = -1", "비밀 제목")); }
			finally { Logs.Verbose = false; }
			string log = read();
			Assert.True(log.Contains("DEBUG") && log.Contains("update page set title = ? where id = -1 [값 1개] -> 0행"), "SQL 을 적는다");
			Assert.False(log.Contains("비밀 제목"), "넣은 값은 적지 않는다");
			Assert.Equal(DateTime.Now.ToString("yyyy-MM-dd") + ".log", Path.GetFileName(Logs.Today));
			var now = DateTime.Now;
			Func<DateTime, string> named = day => Path.Combine(Logs.Folder, day.ToString("yyyy-MM-dd") + ".log");
			string old = named(now.Date.AddMonths(-3).AddDays(-1)), edge = named(now.Date.AddMonths(-3)), other = Path.Combine(Logs.Folder, "메모.log");
			foreach (string file in new[] { old, edge, other }) File.WriteAllText(file, "x");
			try
			{
				Assert.Equal(1, Logs.Clean(now));
				Assert.False(File.Exists(old), "석 달이 지난 파일은 지운다");
				Assert.True(File.Exists(edge) && File.Exists(other) && File.Exists(Logs.Today));
			}
			finally { foreach (string file in new[] { old, edge, other }) File.Delete(file); }
		}

		[Test]
		public void RetentionErasesOnlyWhatIsOldAndChosen()
		{
			long old = admin.Page(space, "오래됨"), fresh = admin.Page(space, "최근");
			admin.Write(() => Pages.MoveToTrash(old));
			admin.Write(() => Pages.MoveToTrash(fresh));
			Work.Write(() => Work.Db.Execute("update page set deleted_at = ? where id = ?", Clock.Now().AddDays(-40), old));
			Nightly.Run();
			Assert.Equal(1, Count("page where id = ?", old));
			admin.Refused(400, () => Admin.Save(new AdminSettings { TrashDays = 30, AuditDays = 5 }));
			admin.Refused(400, () => Admin.Save(new AdminSettings { TrashDays = 30 }), "백업 없이 자동으로 비우지 않는다");
			// 옮겨 온 자료에 그런 설정이 있어도 지우지 않는다
			Work.Write(() => Work.Db.Execute("insert or replace into app_setting (name, setting) values ('trashDays', '30')"));
			Nightly.Run();
			Assert.Equal(1, Count("page where id = ?", old));
			Assert.Equal(null, Nightly.Damage());
			admin.Write(() => { Admin.Save(new AdminSettings { TrashDays = 30, BackupKeep = 1 }); });
			Nightly.Run();
			Assert.Equal(0, Count("page where id = ?", old));
			Assert.Equal(1, Count("page where id = ?", fresh));
			Assert.True(admin.Read(() => Admin.Audit(null, null)).Any(a => a.Action == "보존 기간 경과 삭제" && a.Actor == "system"));
			Assert.True(admin.Read(() => Admin.Audit(null, null)).Any(a => a.Action == "운영 설정 변경" && a.AfterValue == "휴지통 30일, 감사 0일, 백업 1개"));
			Assert.Equal(1, admin.Read(() => Admin.BackupList()).Count(b => b.Name.EndsWith("-auto.zip")));
			admin.Write(() => { Admin.Save(new AdminSettings()); });
		}

		[Test]
		public void NightlyCatchesUpOnce()
		{
			string mark = Path.Combine(Paths.Data, "nightly.txt");
			File.Delete(mark);
			var day = new DateTime(2027, 1, 5);
			Assert.False(Nightly.RunIfDue(Clock.Utc(day.AddHours(10))), "처음 켠 날");
			Assert.False(Nightly.RunIfDue(Clock.Utc(day.AddHours(26))), "3시 전");
			Assert.True(Nightly.RunIfDue(Clock.Utc(day.AddHours(27))), "3시");
			Assert.False(Nightly.RunIfDue(Clock.Utc(day.AddHours(27.1))), "이미 했다");
			Assert.True(Nightly.RunIfDue(Clock.Utc(day.AddDays(9))), "꺼져 있던 동안의 것");
			Assert.False(Nightly.RunIfDue(Clock.Utc(day.AddDays(9).AddHours(1))), "밀린 것은 한 번만");
			File.Delete(mark);
		}

		// ---- 백업과 복구 ----

		/// <summary>빈 데이터 폴더로 바꿔 실행하고 되돌린다</summary>
		static void Elsewhere(Action job)
		{
			string data = Paths.Data;
			Work.Close();
			Environment.SetEnvironmentVariable("DIMDESK_DATA", Path.Combine(data, "restore-" + Guid.NewGuid().ToString("N")));
			try
			{
				Work.Open(Paths.Database);
				job();
			}
			finally
			{
				Work.Close();
				Environment.SetEnvironmentVariable("DIMDESK_DATA", data);
				Work.Open(Paths.Database);
			}
		}

		static string Dump(string table)
		{
			return Work.Read(() => string.Join("\n", Work.Db.Rows("select * from " + table).Select(r => Json.Write(r)).OrderBy(r => r, StringComparer.Ordinal)));
		}

		[Test]
		public void BackupRestoresIntoAnEmptyDatabase()
		{
			// 새 테이블을 백업에서 빠뜨리지 않는다
			var tables = Work.Read(() => Work.Db.Column<string>("select name from sqlite_master where type = 'table' and name not like 'sqlite_%' order by name"));
			Assert.Equal(tables, Backups.Tables.OrderBy(t => t, StringComparer.Ordinal));
			long id = admin.Page(space, "백업 문서");
			string file = admin.Upload(id, "a.txt", "백업내용").Id;
			admin.Put(id, "백업 문서", "<p>한글 😀</p>");
			admin.Save(id);
			string name = admin.As(() => Admin.Backup()).Name;
			Assert.Fails(404, () => admin.As(() => Admin.Verify("none.zip")));
			Assert.Fails(404, () => admin.As(() => Admin.Verify("../" + name)));
			var checks = admin.As(() => Admin.Verify(name));
			Assert.Equal(Backups.Tables.Length + 5, checks.Count);
			foreach (var check in checks) Assert.True(check.Ok, Json.Write(check));
			string path = Path.Combine(Paths.Backups, name);
			var entries = Unzip(File.ReadAllBytes(path));
			Assert.True(entries["db/app_user.ndjson"].Contains("\"enabled\":true"), "참거짓 형식");
			Assert.Equal("8", Json.Str(Json.Parse(entries["manifest.json"]), "schema"));
			// 백업했다는 기록은 백업 뒤에 남는다
			var before = Backups.Tables.Where(t => t != "audit_log").ToDictionary(t => t, Dump);
			Elsewhere(() =>
			{
				Work.Write(() => Backups.Restore(path));
				foreach (var table in before) Assert.Equal(table.Value, Dump(table.Key), table.Key);
				Assert.Equal("백업내용", File.ReadAllText(Path.Combine(Paths.Files, file)));
				Assert.True(Work.Read(() => Passwords.Matches("root", Users.ByLogin("admin").Password)));
				Assert.True(Actor.Admin().Page(space, "새 글") > id);
				Assert.Fails(409, () => Work.Write(() => Backups.Restore(path)));
			});
			// 손상된 백업은 확인에서 드러난다
			byte[] bytes = File.ReadAllBytes(path);
			string broken = "dimpage-20200101-000000.zip";
			File.WriteAllBytes(Path.Combine(Paths.Backups, broken), bytes.Take(bytes.Length / 2).ToArray());
			Assert.Fails(400, () => Backups.Verify(broken));
		}

		[Test]
		public void RestoreAcceptsJavaTimesAndRejectsOtherFiles()
		{
			var parts = Backups.Tables.SelectMany(t => new[] { "db/" + t + ".ndjson", "" }).ToList();
			parts[1] = "{\"id\":7,\"login_id\":\"old\",\"name\":\"옛\",\"password\":\"{bcrypt}$2a$10$N9qo8uLOickgx2ZMRZoMyeIjZAgcfl7p92ldGxad68LJZdL17lhWy\",\"role\":\"ADMIN\",\"created_at\":\"2026-12-30T08:50\",\"enabled\":true,\"unknown\":1}\n";
			parts[3] = "{\"id\":40,\"parent_id\":null,\"space\":true,\"title\":\"공간\",\"kind\":\"페이지\",\"content\":\"\",\"created_at\":\"2026-12-30T08:50:12.12\",\"updated_at\":\"2026-12-30T08:50:12\",\"owner_id\":7,\"deleted\":false}\n";
			Func<string, string> manifest = schema => "{\"createdAt\":\"\",\"schema\":\"" + schema + "\",\"tables\":{},\"files\":{},\"missing\":[]}";
			string path = Path.Combine(Paths.Data, "java.zip");
			Action<string[]> write = more => File.WriteAllBytes(path, Zip(parts.Concat(more).ToArray()));
			Elsewhere(() =>
			{
				write(new string[0]);
				Assert.Fails(400, () => Work.Write(() => Backups.Restore(path)), "다른 ZIP");
				write(new[] { "manifest.json", manifest("7") });
				Assert.Fails(400, () => Work.Write(() => Backups.Restore(path)), "다른 버전");
				Assert.Equal(1, Count("page"));
				write(new[] { "manifest.json", "{\"schema\":\"8\",\"files\":{\"../x\":\"\"}}", "files/../x", "나쁨" });
				Assert.Fails(400, () => Work.Write(() => Backups.Restore(path)), "저장소 밖");
				Assert.Equal(0, Count("app_user"));
				write(new[] { "manifest.json", manifest("8") });
				Work.Write(() => Backups.Restore(path));
				// DIMPage 의 현지 시각을 UTC 로 바꿔 넣는다
				Assert.Equal(Clock.Text(Clock.Utc(new DateTime(2026, 12, 30, 8, 50, 0))), Work.Read(() => Work.Db.Scalar<string>("select created_at from app_user")));
				Assert.Equal(new[] { Clock.Text(Clock.Utc(new DateTime(2026, 12, 30, 8, 50, 12, 120))) + "|" + Clock.Text(Clock.Utc(new DateTime(2026, 12, 30, 8, 50, 12))) }, Work.Read(() => Work.Db.Column<string>("select created_at || '|' || updated_at from page")));
				Assert.True(new Actor("old").Page(40, "새 글") > 40);
			});
		}
	}
}
