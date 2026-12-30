using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace DIMDesk
{
	/// <summary>로그인 자동 저장과 유지</summary>
	class SavedLoginTests
	{
		static string Saved { get { return Path.Combine(Paths.Data, "login.dat"); } }

		static void Close() { foreach (var shell in Shell.All.ToList()) shell.Close(); }

		[Test]
		public void WrongFirstLoginKeepsTheDatabaseEmpty()
		{
			string before = Paths.Data;
			Work.Close();
			Environment.SetEnvironmentVariable("DIMDESK_DATA", Path.Combine(before, "first-" + Guid.NewGuid().ToString("N")));
			try
			{
				Work.Open(Paths.Database);
				var made = Work.Read(() => Work.Db.Scalar<string>("select created_at from page where id = 1"));
				Assert.True(Math.Abs((DateTime.Parse(made) - DateTime.UtcNow).TotalMinutes) < 5, "처음 페이지의 시각이 UTC 가 아닙니다: " + made);
				var login = new Login();
				Ui.One<TextBox>(login, "아이디").Text = "admin";
				Ui.One<PasswordBox>(login, "비밀번호").Password = "wrong";
				Ui.Press(login, "로그인");
				Assert.True(login.Result == null);
				Assert.Equal(0, Work.Read(() => Work.Db.Scalar<long>("select count(*) from app_user")));
				Ui.One<PasswordBox>(login, "비밀번호").Password = "root";
				Ui.Press(login, "로그인");
				Assert.Equal("admin", login.Result.LoginId);
			}
			finally
			{
				Work.Close();
				Environment.SetEnvironmentVariable("DIMDESK_DATA", before);
				Work.Open(Paths.Database);
			}
		}

		[Test]
		public void LoginIsKeptUntilLogout()
		{
			File.Delete(Saved);
			Assert.True(SavedLogin.Resume() == null, "저장한 것이 없으면 로그인 창이 나와야 합니다");
			var shell = Ui.SignIn("admin", "root");
			try
			{
				string raw = Encoding.UTF8.GetString(File.ReadAllBytes(Saved));
				Assert.False(raw.Contains("root") || raw.Contains("admin"), "암호화하지 않고 저장했습니다");
				Close();
				// 여러 번 껐다 켜도 그대로다
				for (int i = 0; i < 3; i++) Assert.Equal("admin", SavedLogin.Resume().LoginId);

				shell = Ui.SignIn("admin", "root");
				Dialogs.Expect("로그인", false);
				Program.Logout(shell);
				Dialogs.Done();
				Assert.True(SavedLogin.Resume() == null, "로그아웃한 뒤에는 저절로 들어가지 않아야 합니다");
				var login = new Login();
				Assert.Equal("admin", Ui.One<TextBox>(login, "아이디").Text);
				Assert.Equal("root", Ui.One<PasswordBox>(login, "비밀번호").Password);
				Assert.Equal(true, Ui.One<CheckBox>(login, "자동 로그인").IsChecked);
				Ui.Press(login, "로그인");
				Assert.Equal("admin", SavedLogin.Resume().LoginId);

				// 자동 로그인을 끄면 아이디와 비밀번호만 채운다
				login = new Login();
				Ui.One<CheckBox>(login, "자동 로그인").IsChecked = false;
				Ui.Press(login, "로그인");
				Assert.True(SavedLogin.Resume() == null, "자동 로그인을 껐는데 들어갔습니다");
				login = new Login();
				Assert.Equal("root", Ui.One<PasswordBox>(login, "비밀번호").Password);
				Assert.Equal(false, Ui.One<CheckBox>(login, "자동 로그인").IsChecked);
			}
			finally { Close(); }
		}

		[Test]
		public void PasswordChangeKeepsTheLogin()
		{
			File.Delete(Saved);
			var admin = Session.Login("admin", "root");
			var user = admin.Write(() => Users.Create("keeper", "유지", "pass1234"));
			var shell = Ui.SignIn("keeper", "pass1234");
			try
			{
				shell.Open("settings");
				Ui.Lay(shell);
				Ui.One<PasswordBox>(shell, "현재 비밀번호").Password = "pass1234";
				Ui.One<PasswordBox>(shell, "새 비밀번호").Password = "한글비번!2";
				Dialogs.Expect("비밀번호를 바꿨습니다");
				Ui.Press(shell, "변경");
				Dialogs.Done();
				Assert.Equal("keeper", SavedLogin.Resume().LoginId);

				// 다른 계정의 창에서 로그아웃해도 저장한 로그인은 그대로다
				SavedLogin.Stop("admin");
				Assert.Equal("keeper", SavedLogin.Resume().LoginId);
			}
			finally { Close(); }
			admin.Write(() => Users.Update(user.Id, null, null, "reset123"));
			Assert.True(SavedLogin.Resume() == null, "바뀌기 전 비밀번호로 들어갔습니다");
			var login = new Login();
			Assert.Equal("keeper", Ui.One<TextBox>(login, "아이디").Text);
			Assert.Equal("", Ui.One<PasswordBox>(login, "비밀번호").Password);
		}

		[Test]
		public void BrokenFileAndSecondAccountAreSafe()
		{
			File.WriteAllText(Saved, "깨진 파일");
			Assert.True(SavedLogin.Load() == null && SavedLogin.Resume() == null);
			SavedLogin.Save("admin", "root", true);
			// 다른 계정으로 새 창을 열 때는 채우지도 바꾸지도 않는다
			var login = new Login(false);
			Assert.Equal("", Ui.One<TextBox>(login, "아이디").Text);
			Session.Login("admin", "root").Write(() => Users.Create("second", "둘째", "pass1234"));
			Ui.One<TextBox>(login, "아이디").Text = "second";
			Ui.One<PasswordBox>(login, "비밀번호").Password = "pass1234";
			Ui.Press(login, "로그인");
			Assert.Equal("second", login.Result.LoginId);
			Assert.Equal("admin", SavedLogin.Resume().LoginId);
		}
	}
}
