using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace DIMDesk
{
	/// <summary>내 비밀번호와 사용자 관리</summary>
	[View("settings")]
	class SettingsView : View
	{
		readonly Shell shell;
		readonly TextBlock me = Theme.Label("");
		readonly StackPanel users = new StackPanel(), groups = new StackPanel();
		/// <summary>펼쳐 둔 그룹</summary>
		readonly HashSet<long> open = new HashSet<long>();

		public SettingsView(Shell shell, string argument)
		{
			this.shell = shell;
			var logout = Theme.Button("로그아웃", () => Program.Logout(shell));
			logout.HorizontalAlignment = HorizontalAlignment.Left;
			logout.Margin = new Thickness(0, 10, 0, 0);
			var body = Theme.Stack(Theme.Heading("설정"), me, logout, Theme.Section("비밀번호 변경"), PasswordForm(), Theme.Section("타임존"), ZoneForm());
			// 관리자 영역은 관리자에게만 그린다
			if (IsAdmin)
			{
				foreach (var part in new UIElement[] { Theme.Section("사용자"), users, Theme.Section("사용자 추가"), UserForm(), Theme.Section("그룹"),
					Theme.Note("그룹을 만들고 사람을 넣으면 팀스페이스의 공유에서 한 번에 권한을 줄 수 있습니다."), groups, GroupForm() }) body.Children.Add(part);
			}
			Content = Theme.Sheet(body, 760);
			Refresh();
		}

		public override string Title { get { return "설정"; } }

		bool IsAdmin { get { return shell.Session.User.Role == AppUser.Admin; } }

		public override void Refresh()
		{
			shell.Session.Reload();
			me.Text = shell.Session.User.Name + " (" + shell.Session.LoginId + ")";
			if (!IsAdmin) return;
			var everyone = shell.Session.Read(() => Users.All());
			users.Children.Clear();
			foreach (var user in everyone) users.Children.Add(UserRow(user));
			groups.Children.Clear();
			foreach (var group in shell.Session.Read(() => Groups.All())) groups.Children.Add(GroupRow(group, everyone));
		}

		/// <summary>저장하고 다시 그린다. 실패하면 이유를 알린다</summary>
		bool Save(Action job)
		{
			if (!shell.Try(() => shell.Session.Write(job))) return false;
			Refresh();
			return true;
		}

		UIElement PasswordForm()
		{
			var current = Theme.Secret("현재 비밀번호");
			var next = Theme.Secret("새 비밀번호");
			return Parts.Form(Theme.Primary("변경", () =>
			{
				if (!shell.Try(() => shell.Session.Write(() => Users.ChangePassword(current.Password, next.Password)))) return;
				SavedLogin.Changed(shell.Session.LoginId, next.Password);
				current.Clear();
				next.Clear();
				Dialogs.Message(shell, "비밀번호를 바꿨습니다.");
			}), Parts.Named("현재 비밀번호", current), Parts.Named("새 비밀번호(4자 이상)", next));
		}

		UIElement ZoneForm()
		{
			var options = new List<KeyValuePair<string, string>> { Theme.Option("", "Windows 설정 따름 - " + TimeZoneInfo.Local.DisplayName) };
			options.AddRange(TimeZoneInfo.GetSystemTimeZones().Select(z => Theme.Option(z.Id, z.DisplayName)));
			var box = Theme.Select("타임존", options, Clock.Chosen, id =>
			{
				Clock.Choose(id);
				Shell.Redraw();
			});
			box.MaxWidth = 480;
			box.HorizontalAlignment = HorizontalAlignment.Left;
			var note = Theme.Note("이 PC의 모든 계정에 적용합니다. 시각은 UTC로 저장하므로 언제 바꿔도 자료는 그대로입니다. DIMPage와 자료를 옮길 때는 DIMPage 서버와 같은 타임존을 고르세요.");
			note.Margin = new Thickness(0, 8, 0, 0);
			return Theme.Stack(box, note);
		}

		UIElement UserForm()
		{
			var loginId = Theme.Input("아이디");
			var name = Theme.Input("이름");
			var password = Theme.Secret("비밀번호");
			return Parts.Form(Theme.Primary("사용자 추가", () =>
			{
				if (!Save(() => Users.Create(loginId.Text, name.Text, password.Password))) return;
				loginId.Clear();
				name.Clear();
				password.Clear();
			}), Parts.Named("아이디", loginId), Parts.Named("이름", name), Parts.Named("비밀번호(4자 이상)", password));
		}

		UIElement GroupForm()
		{
			var name = Theme.Input("그룹 이름");
			var form = Parts.Form(Theme.Primary("그룹 추가", () => { if (Save(() => Groups.Create(name.Text))) name.Clear(); }), Parts.Named("그룹 이름", name));
			form.Margin = new Thickness(0, 12, 0, 0);
			return form;
		}

		static string Both(AppUser user) { return user.Name + " (" + user.LoginId + ")"; }

		UIElement UserRow(AppUser user)
		{
			var actions = new List<UIElement>
			{
				Theme.Button("이름", () =>
				{
					string next = Dialogs.Prompt(shell, "이름 바꾸기", "이름", user.Name);
					if (!string.IsNullOrEmpty(next)) Save(() => Users.Update(user.Id, next, null, null));
				}),
				Theme.Button("비밀번호", () =>
				{
					var next = new Field("새 비밀번호(4자 이상)") { Secret = true };
					if (!Dialogs.Form(shell, Both(user) + " 비밀번호", "변경", null, () => shell.Session.Write(() => Users.Update(user.Id, null, null, next.Value)), next)) return;
					// 이 PC 에 저장한 계정이면 새 비밀번호로 이어 간다
					SavedLogin.Changed(user.LoginId, next.Value);
					Dialogs.Message(shell, "비밀번호를 바꿨습니다.");
				})
			};
			if (user.Id != shell.Session.User.Id) actions.Add(Theme.Button(user.Enabled ? "중지" : "사용", () => Save(() => Users.Update(user.Id, null, !user.Enabled, null))));
			return Parts.Line(Theme.Label(Both(user) + (user.Enabled ? "" : " · 중지"), 13, false, user.Enabled ? Theme.Text : Theme.Muted), actions.ToArray());
		}

		UIElement GroupRow(UserGroup group, List<AppUser> everyone)
		{
			var checks = everyone.Select(u => new KeyValuePair<long, CheckBox>(u.Id, Theme.Check(Both(u), group.UserIds.Contains(u.Id)))).ToList();
			var people = new StackPanel { Margin = new Thickness(24, 8, 0, 0) };
			foreach (var check in checks)
			{
				check.Value.Margin = new Thickness(0, 0, 0, 6);
				people.Children.Add(check.Value);
			}
			people.Children.Add(Theme.Row(
				Theme.Button("저장", () => Save(() => Groups.SetUsers(group.Id, checks.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToList()))),
				Theme.Button("그룹 삭제", () => { if (Dialogs.Confirm(shell, group.Name + " 그룹을 삭제할까요? 그룹으로 받은 권한도 사라집니다.")) Save(() => Groups.Delete(group.Id)); })));
			var fold = Parts.Fold(group.Name + "  " + group.UserIds.Count + "명", people);
			fold.IsExpanded = open.Contains(group.Id);
			fold.Expanded += (s, e) => open.Add(group.Id);
			fold.Collapsed += (s, e) => open.Remove(group.Id);
			return Parts.Line(fold);
		}
	}
}
