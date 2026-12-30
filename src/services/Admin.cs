using System.Collections.Generic;

namespace DIMDesk
{
	/// <summary>0 이면 하지 않는다</summary>
	class AdminSettings
	{
		public int TrashDays { get; set; }
		public int AuditDays { get; set; }
		/// <summary>날마다 만든 백업을 남길 개수</summary>
		public int BackupKeep { get; set; }

		public override string ToString() { return "휴지통 " + TrashDays + "일, 감사 " + AuditDays + "일, 백업 " + BackupKeep + "개"; }
	}

	/// <summary>시스템 관리자 화면: 통계, 감사 기록, 보존 기간, 백업. 문서의 제목과 내용은 보여 주지 않는다</summary>
	static class Admin
	{
		static Db Db { get { return Work.Db; } }

		/// <summary>이름과 값. 보여 줄 순서대로 들어 있다</summary>
		public static Dictionary<string, long> Stats()
		{
			Users.RequireAdmin();
			var month = Clock.Now().AddDays(-30);
			return new Dictionary<string, long>
			{
				{ "사용 중인 계정", Count("app_user where enabled = 1") },
				{ "30일 안에 문서를 저장한 사람", Db.Scalar<long>("select count(distinct author_id) from page_version where created_at > ?", month) },
				{ "팀스페이스", Count("page where space = 1 and owner_id is null and deleted = 0") },
				{ "문서", Count("page where space = 0 and deleted = 0") },
				{ "보관한 문서", Count("page where archived = 1 and deleted = 0") },
				{ "휴지통에 직접 넣은 항목", Count("page where deleted = 1") },
				{ "저장 이력", Count("page_version") },
				{ "30일 안의 저장", Count("page_version where created_at > ?", month) },
				{ "댓글", Count("page_comment where deleted = 0") },
				{ "첨부 파일(이력 포함)", Count("attachment") },
				{ "첨부 크기(MB)", Db.Scalar<long>("select coalesce(sum(size_bytes), 0) from attachment") / 1048576 }
			};
		}

		static long Count(string from, params object[] args) { return Db.Scalar<long>("select count(*) from " + from, args); }

		/// <summary>최신순 100건. before 가 있으면 그 번호보다 앞선 기록</summary>
		public static List<AuditLog> Audit(string word, long? before)
		{
			Users.RequireAdmin();
			string text = word.Blank() ? null : word.Trim().ToLowerInvariant();
			return Db.Query<AuditLog>("select * from audit_log where (?1 is null or id < ?1) and (?2 is null or lower(actor) like '%' || ?2 || '%' "
				+ "or lower(action) like '%' || ?2 || '%' or lower(target) like '%' || ?2 || '%') order by id desc limit 100", before, text);
		}

		public static AdminSettings Settings()
		{
			Users.RequireAdmin();
			return ReadSettings();
		}

		/// <summary>권한을 보지 않는다. 날마다 하는 정리가 쓴다</summary>
		public static AdminSettings ReadSettings()
		{
			return new AdminSettings { TrashDays = Number("trashDays"), AuditDays = Number("auditDays"), BackupKeep = Number("backupKeep") };
		}

		static int Number(string name)
		{
			string value = Db.Scalar<string>("select setting from app_setting where name = ?", name);
			return value == null ? 0 : int.Parse(value);
		}

		public static AdminSettings Save(AdminSettings next)
		{
			Users.RequireAdmin();
			if (next.TrashDays < 0 || next.TrashDays > 3650 || next.AuditDays < 0 || next.AuditDays > 3650 || next.AuditDays > 0 && next.AuditDays < 30
				|| next.BackupKeep < 0 || next.BackupKeep > 365)
			{
				throw ApiException.BadRequest("휴지통은 0~3650일, 감사 기록은 0 또는 30~3650일, 백업은 0~365개로 입력하세요.");
			}
			if (next.TrashDays > 0 && next.BackupKeep == 0) throw ApiException.BadRequest("휴지통을 자동으로 비우려면 자동 백업을 1개 이상 남기세요. 백업 없이 영구 삭제하지 않습니다.");
			string before = ReadSettings().ToString();
			Put("trashDays", next.TrashDays);
			Put("auditDays", next.AuditDays);
			Put("backupKeep", next.BackupKeep);
			if (before != next.ToString()) DIMDesk.Audit.Record("운영 설정 변경", "보존 기간과 백업", before, next);
			return next;
		}

		static void Put(string name, int value) { Db.Execute("insert or replace into app_setting (name, setting) values (?, ?)", name, value.ToString()); }

		public static List<Backups.Backup> BackupList()
		{
			Users.RequireAdmin();
			return Backups.List();
		}

		/// <summary>오래 걸리므로 트랜잭션 밖에서 부른다</summary>
		public static Backups.Backup Backup()
		{
			Work.Read(() => Users.RequireAdmin());
			return Backups.Create(false);
		}

		/// <summary>오래 걸리므로 트랜잭션 밖에서 부른다</summary>
		public static List<Backups.Check> Verify(string name)
		{
			Work.Read(() => Users.RequireAdmin());
			return Backups.Verify(name);
		}
	}
}
