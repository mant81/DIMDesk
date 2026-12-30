using System;
using System.IO;
using System.Linq;

namespace DIMDesk
{
	/// <summary>자료나 백업에 이상이 있어 사용자가 알아야 하는 일</summary>
	class HealthException : Exception
	{
		public HealthException(string message) : base(message) { }
	}

	/// <summary>날마다 새벽 3시에 하는 정리. 그때 꺼져 있었으면 다음에 켰을 때 한 번 한다. 트랜잭션 밖에서 부른다</summary>
	static class Nightly
	{
		const int Hour = 3;

		/// <summary>마지막으로 한 시각. DB 는 DIMPage 와 구조가 같아야 해서 파일에 둔다</summary>
		static string LastFile { get { return Path.Combine(Paths.Data, "nightly.txt"); } }

		public static bool RunIfDue() { return RunIfDue(Clock.Now()); }

		/// <summary>할 때가 되어 실행했으면 true</summary>
		public static bool RunIfDue(DateTime now)
		{
			DateTime last, local = Clock.Local(now), due = local.Date.AddHours(Hour);
			if (due > local) due = due.AddDays(-1);
			due = Clock.Utc(due);
			if (!File.Exists(LastFile) || !DateTime.TryParse(File.ReadAllText(LastFile), out last))
			{
				// 처음 쓰는 PC 다. 다음 3시부터 한다
				Mark(now);
				return false;
			}
			if (last >= due && last <= now) return false;
			try { Run(); }
			catch (Exception)
			{
				// 실패하면 5초마다 되풀이하지 않고 내일 다시 한다. 도중에 꺼지면 적지 않으므로 다시 켰을 때 한다
				Mark(now);
				throw;
			}
			Mark(now);
			return true;
		}

		static void Mark(DateTime time) { File.WriteAllText(LastFile, Clock.Text(time)); }

		/// <summary>자료 파일이 상했으면 이유, 아니면 null</summary>
		public static string Damage() { return Work.Use(() => Work.Db.Check()); }

		/// <summary>
		/// 지우기 전에 백업하고 그 백업을 되살려 본다. 자료 파일이 상했거나 백업이 온전하지 않으면
		/// 옛 백업도 휴지통도 지우지 않는다. 상한 자료가 멀쩡한 백업을 밀어내지 않게 한다
		/// </summary>
		public static void Run()
		{
			string damage = Damage();
			if (damage != null) throw new HealthException("자료 파일(dimdesk.db)에 이상이 있습니다. 자동 백업과 정리를 멈췄습니다.\n지금 있는 백업을 다른 곳에 복사해 두고 백업에서 복구하세요.\n\n" + damage);
			var settings = Work.Read(() => Admin.ReadSettings());
			string warning = null;
			if (settings.BackupKeep > 0)
			{
				var backup = Backups.Create(true);
				var bad = Backups.Verify(backup.Name).Where(c => !c.Ok).ToList();
				if (bad.Any(c => c.Name != Backups.MissingFiles))
					throw new HealthException("자동 백업 " + backup.Name + " 이(가) 검증을 통과하지 못했습니다. 옛 백업과 휴지통을 지우지 않았습니다.\n\n" + string.Join("\n", bad.Select(c => c.Name + ": 기대 " + c.Expected + ", 실제 " + c.Actual)));
				if (bad.Count > 0) warning = "첨부 파일 " + bad[0].Actual + "개의 내용이 자료 폴더에 없습니다. 백업에도 들어가지 않았습니다.";
				Backups.KeepAuto(settings.BackupKeep);
			}
			var now = Clock.Now();
			// 백업 없이 영구 삭제하지 않는다
			if (settings.TrashDays > 0 && settings.BackupKeep > 0) Work.Write(() => Trash.EraseBefore(now.AddDays(-settings.TrashDays)));
			if (settings.AuditDays > 0) Work.Write(() => Work.Db.Execute("delete from audit_log where created_at < ?", now.AddDays(-settings.AuditDays)));
			Work.Write(() => Work.Db.Execute("delete from webhook_delivery where status <> 'PENDING' and created_at < ?", now.AddDays(-30)));
			if (warning != null) throw new HealthException(warning);
		}
	}
}
