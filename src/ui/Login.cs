using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace DIMDesk
{
	/// <summary>로그인 창. 로그인하면 Result 가 생기고 닫힌다</summary>
	class Login : Window
	{
		public Session Result { get; private set; }

		readonly TextBox loginId = Theme.Input("아이디", "아이디");
		readonly PasswordBox password = Theme.Secret("비밀번호");
		readonly TextBlock error = Theme.Label("", 13, false, Theme.Danger);
		readonly CheckBox auto = Theme.Check("자동 로그인", true);
		readonly bool first, keep;

		/// <summary>keep 이면 저장한 로그인을 채우고, 로그인하면 저장한다. 다른 계정으로 새 창을 열 때는 끈다</summary>
		public Login(bool keep = true)
		{
			this.keep = keep;
			Theme.Prepare(this);
			Title = "DIMDesk 로그인";
			Width = 380;
			SizeToContent = SizeToContent.Height;
			ResizeMode = ResizeMode.CanMinimize;
			WindowStartupLocation = WindowStartupLocation.CenterScreen;
			using (var icon = Assets.Open("dimdesk.ico")) Icon = BitmapFrame.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
			first = Work.Read(() => Work.Db.Scalar<long>("select count(*) from app_user")) == 0;

			var logo = new Image { Source = ((BitmapFrame)Icon).Decoder.Frames.OrderBy(f => f.PixelWidth).Last(), Width = 44, Height = 44, Margin = new Thickness(0, 0, 0, 10) };
			var name = Theme.Label("DIMDesk", 24, true);
			name.HorizontalAlignment = HorizontalAlignment.Center;
			name.Margin = new Thickness(0, 0, 0, 22);
			var idLabel = Theme.Label("아이디");
			var passwordLabel = Theme.Label("비밀번호");
			idLabel.Margin = new Thickness(0, 0, 0, 5);
			passwordLabel.Margin = new Thickness(0, 12, 0, 5);
			error.Margin = new Thickness(0, 10, 0, 0);
			System.Windows.Automation.AutomationProperties.SetLiveSetting(error, System.Windows.Automation.AutomationLiveSetting.Assertive);
			var enter = Theme.Primary("로그인", Enter);
			enter.IsDefault = true;
			enter.MinHeight = 36;
			enter.Margin = new Thickness(0, 12, 0, 0);
			var body = Theme.Stack(logo, name, idLabel, loginId, passwordLabel, password, error, enter);
			auto.Margin = new Thickness(0, 12, 0, 0);
			if (keep) body.Children.Insert(body.Children.IndexOf(error), auto);
			if (first)
			{
				var note = Theme.Note("처음 실행했습니다. 아이디 " + Users.FirstLogin + ", 비밀번호 " + Users.FirstPassword + " 로 로그인한 뒤 설정에서 비밀번호를 바꾸세요.");
				note.Margin = new Thickness(0, 16, 0, 4);
				body.Children.Add(note);
				body.Children.Add(Theme.Link("백업에서 복구...", Restore));
			}
			body.Margin = new Thickness(36, 30, 36, 30);
			Content = body;
			var saved = keep && !first ? SavedLogin.Load() : null;
			if (saved != null)
			{
				loginId.Text = saved.LoginId;
				password.Password = saved.Password;
				auto.IsChecked = saved.Auto;
			}
			Loaded += (s, e) => (loginId.Text == "" ? (Control)loginId : password).Focus();
		}

		void Enter()
		{
			Cursor = Cursors.Wait;
			try
			{
				string id = loginId.Text.Trim();
				// 다른 값을 넣어 거절될 때 계정을 만들면 백업에서 복구할 수 없게 된다
				if (first && id == Users.FirstLogin && password.Password == Users.FirstPassword) Work.Write(() => Users.Prepare(Users.FirstPassword));
				Result = Session.Login(id, password.Password);
				if (keep) SavedLogin.Save(Result.LoginId, password.Password, auto.IsChecked == true);
			}
			catch (ApiException e)
			{
				error.Text = e.Message;
				password.Clear();
				password.Focus();
				return;
			}
			finally { Cursor = null; }
			Close();
		}

		void Restore()
		{
			string file = Dialogs.OpenFiles(this, "백업에서 복구", "백업 파일|*.zip", false).FirstOrDefault();
			if (file == null) return;
			Cursor = Cursors.Wait;
			try { Program.Restore(file); }
			catch (Exception e)
			{
				Cursor = null;
				Dialogs.Message(this, "복구하지 못했습니다.\n" + e.Message);
				return;
			}
			Cursor = null;
			Dialogs.Message(this, "복구했습니다. 백업한 곳에서 쓰던 아이디와 비밀번호로 로그인하세요.");
		}
	}
}
