using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows.Controls;

namespace DIMDesk
{
	/// <summary>UTC 로 저장하고 고른 타임존으로 보인다</summary>
	class ZoneTests
	{
		const string Korea = "Korea Standard Time", NewYork = "Eastern Standard Time";
		static readonly DateTime Noon = new DateTime(2027, 1, 5, 12, 0, 0);

		static string Raw() { return Work.Read(() => Work.Db.Scalar<string>("select created_at from page where id = 1")); }

		static void SetRaw(string text) { Work.Write(() => Work.Db.Execute("update page set created_at = ? where id = 1", text)); }

		static void Elsewhere(Action job)
		{
			string data = Paths.Data;
			Work.Close();
			Environment.SetEnvironmentVariable("DIMDESK_DATA", Path.Combine(data, "zone-" + Guid.NewGuid().ToString("N")));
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

		[Test]
		public void FollowsWindowsUntilChosen()
		{
			Clock.Choose("");
			Assert.Equal(TimeZoneInfo.Local.Id, Clock.Zone.Id);
			Assert.True(Math.Abs((Clock.Now() - DateTime.UtcNow).TotalSeconds) < 5);
			Assert.True(Math.Abs((Clock.Local(Clock.Now()) - DateTime.Now).TotalSeconds) < 5);
			try
			{
				Clock.Choose(Korea);
				Assert.Equal("2027-01-05 21:00", Theme.Stamp(Noon));
				Clock.Choose(NewYork);
				Assert.Equal("2027-01-05 07:00", Theme.Stamp(Noon));
				// 서머타임
				Assert.Equal("2027-07-05 08:00", Theme.Stamp(new DateTime(2027, 7, 5, 12, 0, 0)));
				Assert.Equal(Noon, Clock.Utc(Clock.Local(Noon)));
				Clock.Utc(new DateTime(2027, 3, 14, 2, 30, 0));
				// 다시 켜도 그대로다
				Clock.LoadZone();
				Assert.Equal(NewYork, Clock.Chosen);
				File.WriteAllText(Path.Combine(Paths.Data, "timezone.txt"), "없는 곳");
				Clock.LoadZone();
				Assert.Equal("", Clock.Chosen);
			}
			finally { Clock.Choose(""); }
		}

		[Test]
		public void SettingChangesEveryScreen()
		{
			var shell = Ui.SignIn("admin", "root");
			try
			{
				string before = Raw();
				shell.Open("settings");
				Ui.Lay(shell);
				Ui.One<ComboBox>(shell, "타임존").SelectedValue = Korea;
				string korea = Theme.Stamp(Noon);
				Ui.One<ComboBox>(shell, "타임존").SelectedValue = NewYork;
				Assert.Equal(NewYork, Clock.Zone.Id);
				Assert.NotEqual(korea, Theme.Stamp(Noon));
				Assert.Equal(before, Raw());
				var saved = Work.Read(() => Work.Db.Scalar<string>("select created_at from app_user where login_id = 'admin'"));
				Assert.True(Math.Abs((DateTime.Parse(saved) - DateTime.UtcNow).TotalMinutes) < 10);
				Ui.One<ComboBox>(shell, "타임존").SelectedValue = "";
				Assert.Equal("", Clock.Chosen);
				Dialogs.Done();
			}
			finally
			{
				Clock.Choose("");
				foreach (var each in Shell.All.ToList()) each.Close();
			}
		}

		[Test]
		public void BackupCarriesLocalTimes()
		{
			string name, path;
			string original = Raw();
			try
			{
				Clock.Choose(Korea);
				SetRaw("2027-01-05T12:00:00.000");
				name = Session.Login("admin", "root").Read(() => Backups.Create(false)).Name;
				path = Path.Combine(Path.GetTempPath(), "dimdesk-zone-" + Guid.NewGuid().ToString("N") + ".zip");
				File.Copy(Path.Combine(Paths.Backups, name), path);
			}
			finally { SetRaw(original); Clock.Choose(""); }
			try
			{
				using (var zip = ZipFile.OpenRead(path))
				using (var reader = new StreamReader(zip.GetEntry("db/page.ndjson").Open())) Assert.True(reader.ReadToEnd().Contains("2027-01-05T21:00:00.000"), "DIMPage 가 읽을 현지 시각");
				// 다른 타임존의 PC 에서 되살려도 같은 순간이다
				Elsewhere(() =>
				{
					Clock.Choose(NewYork);
					Work.Write(() => Backups.Restore(path));
					Assert.Equal("2027-01-05T12:00:00.000", Raw());
				});
				// DIMPage 의 백업에는 타임존이 없다. 고른 타임존의 시각으로 읽는다
				using (var zip = ZipFile.Open(path, ZipArchiveMode.Update)) zip.GetEntry("timezone.txt").Delete();
				Elsewhere(() =>
				{
					Clock.Choose(Korea);
					Work.Write(() => Backups.Restore(path));
					Assert.Equal("2027-01-05T12:00:00.000", Raw());
				});
			}
			finally { File.Delete(path); }
		}

		[Test]
		public void OldLocalTimesBecomeUtcOnce()
		{
			Elsewhere(() =>
			{
				SetRaw("2027-01-05T12:00:00.000");
				Work.Write(() => Work.Db.Execute("pragma user_version = 0"));
				for (int i = 0; i < 2; i++)
				{
					Work.Close();
					Work.Open(Paths.Database);
					Assert.Equal(Clock.Text(Clock.Utc(Noon, TimeZoneInfo.Local)), Raw());
				}
			});
		}
	}
}
