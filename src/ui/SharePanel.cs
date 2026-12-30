using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DIMDesk
{
	/// <summary>공유 및 권한: 링크, 페이지 제한, 팀 멤버와 그룹. 공간이면 멤버와 그룹만 보인다</summary>
	class SharePanel
	{
		public const string Name_ = "공유 및 권한";
		static readonly KeyValuePair<string, string>[] Roles = { Theme.Option("MANAGER", "팀 관리자"), Theme.Option("EDITOR", "편집자"), Theme.Option("VIEWER", "뷰어") };

		readonly View view;
		readonly Shell shell;
		readonly long id;

		public SharePanel(Shell shell, View view, long id)
		{
			this.view = view;
			this.shell = shell;
			this.id = id;
			Draw();
		}

		static string NameOf(Role role) { return Roles.First(r => r.Key == role.ToString()).Value; }

		static Role RoleOf(string name) { return (Role)Enum.Parse(typeof(Role), name); }

		void Draw()
		{
			var page = shell.Index.Find(id);
			var space = shell.Index.Root(id);
			if (page == null)
			{
				shell.ClosePanel();
				return;
			}
			if (space == shell.Index.Mine)
			{
				Kit.Panel(shell, Name_, Theme.Note(shell.Index.Path(id)), Theme.Section("나만 접근"), Theme.Label("개인 페이지는 다른 사람이 볼 수 없습니다. 함께 보려면 팀스페이스로 옮기세요."));
				return;
			}
			var content = new List<UIElement>();
			if (!page.Space) Limits(content, page);
			Team(content, space);
			Kit.Panel(shell, Name_, content.ToArray());
		}

		void Change(Action job)
		{
			if (shell.Commit(job)) Again();
			// 바꾸지 못했으면 고른 값을 원래대로 돌려 보인다
			else shell.Try(Draw);
		}

		void Again()
		{
			// 내 권한이 달라졌을 수 있다
			if (!shell.Try(view.Refresh)) return;
			shell.Try(Draw);
		}

		static DockPanel Line(string name, params UIElement[] tools)
		{
			var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
			foreach (var tool in tools.Reverse())
			{
				DockPanel.SetDock(tool, Dock.Right);
				row.Children.Add(tool);
			}
			row.Children.Add(Theme.Label(name));
			return row;
		}

		void Limits(List<UIElement> content, Page page)
		{
			var access = shell.Session.Read(() => Pages.Access(id));
			var link = Theme.Button("링크 복사", () => shell.Actions.CopyLink(page));
			link.HorizontalAlignment = HorizontalAlignment.Left;
			content.Add(link);
			content.Add(Theme.Section("이 페이지 제한"));
			if (PageIndex.Writable(page))
			{
				// 팀 관리자와 나는 항상 고칠 수 있으므로 고르지 않는다
				var people = access.People.Where(p => p.UserId != shell.Session.User.Id && p.Role != Role.MANAGER).ToList();
				var grants = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
				var choices = new Dictionary<long, ComboBox>();
				foreach (var person in people)
				{
					var grant = access.Grants.FirstOrDefault(g => g.UserId == person.UserId);
					var choice = Theme.Select(person.Name + " 권한", new[] { Theme.Option("", "없음"), Theme.Option("view", "보기"), Theme.Option("edit", "편집") }, grant == null ? "" : grant.CanEdit ? "edit" : "view");
					choice.Width = 90;
					choices[person.UserId] = choice;
					grants.Children.Add(Line(person.Name + " (" + person.LoginId + ")", choice));
				}
				Action<string> show = kind => grants.Visibility = string.IsNullOrEmpty(kind) ? Visibility.Collapsed : Visibility.Visible;
				var limit = Theme.Select("페이지 제한", new[] { Theme.Option("", "제한 없음"), Theme.Option("EDIT", "지정한 사람만 편집"), Theme.Option("VIEW", "지정한 사람만 보기") }, access.Restriction ?? "", show);
				show(access.Restriction);
				content.Add(limit);
				content.Add(grants);
				var apply = Theme.Primary("제한 적용", () =>
				{
					string kind = Theme.Chosen(limit);
					var chosen = choices.Where(c => Theme.Chosen(c.Value) != "").Select(c => new Grant { UserId = c.Key, CanEdit = Theme.Chosen(c.Value) == "edit" }).ToList();
					Change(() => Pages.Restrict(id, kind == "" ? null : kind, chosen));
				});
				apply.HorizontalAlignment = HorizontalAlignment.Left;
				apply.Margin = new Thickness(0, 10, 0, 8);
				content.Add(apply);
				content.Add(Theme.Note("하위 페이지에도 적용됩니다. 팀 관리자는 항상 볼 수 있습니다."));
			}
			else content.Add(Theme.Label(access.Restriction == null ? "제한 없음" : access.Restriction == PageTree.View ? "지정한 사람만 보기" : "지정한 사람만 편집"));
			content.Add(Theme.Section("링크를 받아도 볼 수 없는 사람"));
			var blocked = access.People.Where(p => p.Role == null).ToList();
			content.Add(Theme.Label(blocked.Count == 0 ? "없습니다. 모든 사용자가 볼 수 있습니다." : string.Join(", ", blocked.Select(p => p.Name + " (" + p.LoginId + ")"))));
		}

		void Team(List<UIElement> content, Page space)
		{
			var me = shell.Session.User;
			bool manage = space.Role == Role.MANAGER || me.Role == AppUser.Admin;
			var members = shell.Session.Read(() => Members.List(space.Id));
			var groups = shell.Session.Read(() => Members.GroupsOf(space.Id));
			content.Add(Theme.Section("팀 멤버"));
			content.Add(Theme.Note(PageIndex.Name(space) + " 멤버의 기본 권한입니다."));
			foreach (var item in members)
			{
				var member = item;
				content.Add(Row(manage, member.Name + " (" + member.LoginId + ")", member.Role, "이 멤버를 제거할까요?", role => Change(() => Members.Set(space.Id, member.UserId, role))));
			}
			foreach (var item in groups)
			{
				var group = item;
				content.Add(Row(manage, "그룹 · " + group.Name, group.Role, "이 그룹을 제거할까요?", role => Change(() => Members.SetGroup(space.Id, group.GroupId, role))));
			}
			if (!manage) return;
			var users = shell.Session.Read(() => Users.All()).Where(u => u.Enabled && members.All(m => m.UserId != u.Id)).Select(u => Theme.Option(u.Id, u.Name + " (" + u.LoginId + ")")).ToList();
			var rest = shell.Session.Read(() => Groups.All()).Where(g => groups.All(t => t.GroupId != g.Id)).Select(g => Theme.Option(g.Id, g.Name)).ToList();
			Add(content, "멤버 추가", "사용자", users, (id, role) => Members.Set(space.Id, id, role));
			Add(content, "그룹 추가", "그룹", rest, (id, role) => Members.SetGroup(space.Id, id, role));
		}

		UIElement Row(bool manage, string name, Role role, string question, Action<Role?> change)
		{
			if (!manage)
			{
				var plain = Line(name, Theme.Note(NameOf(role)));
				plain.Margin = new Thickness(0, 6, 0, 0);
				return plain;
			}
			var choice = Theme.Select(name + " 역할", Roles, role.ToString(), value => change(RoleOf(value)));
			choice.Width = 104;
			choice.Margin = new Thickness(6, 0, 0, 0);
			var row = Line(name, choice, Kit.Danger("제거", () => { if (Dialogs.Confirm(shell, question)) change(null); }));
			row.Margin = new Thickness(0, 6, 0, 0);
			return row;
		}

		void Add(List<UIElement> content, string title, string what, List<KeyValuePair<string, string>> choices, Action<long, Role?> add)
		{
			content.Add(Theme.Section(title));
			var who = Theme.Select(what, choices);
			who.Width = 118;
			var role = Theme.Select(what + " 역할", Roles, "EDITOR");
			role.Width = 104;
			var button = Theme.Primary("추가", () => Change(() => add(long.Parse(Theme.Chosen(who)), RoleOf(Theme.Chosen(role)))));
			button.IsEnabled = choices.Count > 0;
			AutomationProperties.SetName(button, title);
			content.Add(Theme.Row(who, role, button));
		}
	}
}
