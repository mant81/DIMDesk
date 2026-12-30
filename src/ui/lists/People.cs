using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DIMDesk
{
	/// <summary>사람: 찾기, 팔로우, 팔로우한 사람의 활동</summary>
	[View("people")]
	class PeopleView : ListScreen
	{
		readonly TextBox word = Theme.Input("사람 검색", "이름 또는 아이디");
		readonly StackPanel list = new StackPanel { Margin = new Thickness(0, 6, 0, 0) }, feed = new StackPanel();
		List<Person> people;

		public PeopleView(Shell shell, string argument) : base(shell, "사람")
		{
			word.TextChanged += (s, e) => Draw();
			Content = Theme.Sheet(Theme.Stack(Theme.Heading("사람"), word, list, Theme.Section("팔로우한 사람의 활동"), feed));
			Refresh();
		}

		public override void Refresh()
		{
			var activity = Read(() =>
			{
				people = People.List();
				return People.Feed();
			});
			Draw();
			if (people.Any(p => p.Following)) Activities(feed, activity, people.ToDictionary(p => p.Id, p => p.Name));
			else Fill(feed, new List<Activity>(), null, "사람을 팔로우하면 저장한 문서와 댓글이 여기에 모입니다.");
		}

		void Draw()
		{
			string text = word.Text.Trim().ToLowerInvariant();
			Fill(list, people.Where(p => (p.Name + " " + p.LoginId).ToLowerInvariant().Contains(text)).OrderByDescending(p => p.Following).ToList(), p =>
			{
				var follow = p.Id == Shell.Session.User.Id ? null : Theme.Button(p.Following ? "팔로잉" : "팔로우", () => { if (Shell.Try(() => Shell.Session.Write(() => People.Follow(p.Id, !p.Following)))) Refresh(); });
				if (follow != null)
				{
					AutomationProperties.SetName(follow, p.Name + " " + (p.Following ? "팔로잉" : "팔로우"));
					if (p.Following) follow.Background = Theme.Soft;
				}
				var mark = Theme.Initial(p.Name, 26);
				mark.Margin = new Thickness(0, 0, 10, 0);
				var name = Kit.Link(p.Name + " (" + p.LoginId + ")", () => Shell.Open("person:" + p.Id));
				return Line(new DockPanel { Children = { mark, name } }, follow);
			}, "찾는 사람이 없습니다.");
		}
	}

	/// <summary>한 사람의 프로필. 내가 볼 수 있는 문서의 활동만 나온다</summary>
	[View("person")]
	class PersonView : ListScreen
	{
		readonly long id;
		readonly StackPanel box = new StackPanel();
		Person person;

		public PersonView(Shell shell, string argument) : base(shell, "프로필")
		{
			long.TryParse(argument, out id);
			Content = Theme.Sheet(box);
			Refresh();
		}

		public override string Title { get { return person == null ? base.Title : person.Name; } }

		public override void Refresh()
		{
			var data = Read(() => People.Profile(id));
			person = data.Person;
			box.Children.Clear();
			box.Children.Add(Theme.Heading(person.Name));
			box.Children.Add(Theme.Note(person.LoginId + (person.Enabled ? "" : " · 사용 중지")));
			if (id != Shell.Session.User.Id)
			{
				bool on = !person.Following;
				var follow = Theme.Button(on ? "팔로우" : "팔로우 해제", () => { if (Shell.Try(() => Shell.Session.Write(() => People.Follow(id, on)))) Refresh(); });
				follow.HorizontalAlignment = HorizontalAlignment.Left;
				follow.Margin = new Thickness(0, 12, 0, 0);
				box.Children.Add(follow);
			}
			var list = new StackPanel();
			Activities(list, data.Activity, null);
			box.Children.Add(Theme.Section("최근 활동"));
			box.Children.Add(list);
		}
	}

	/// <summary>댓글, 답글, 멘션, 문서 변경, 작업 지정 알림</summary>
	[View("notifications")]
	class NotificationsView : ListScreen
	{
		static readonly Dictionary<string, string> Texts = new Dictionary<string, string>
		{
			{ NoticeType.Mention, "님이 나를 멘션했습니다" }, { NoticeType.Reply, "님이 내 댓글에 답했습니다" }, { NoticeType.Comment, "님이 내 문서에 댓글을 남겼습니다" },
			{ NoticeType.Update, "님이 구독한 문서를 고쳤습니다" }, { NoticeType.Assign, "님이 작업을 맡겼습니다" }
		};
		readonly StackPanel list = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
		readonly Button all;

		public NotificationsView(Shell shell, string argument) : base(shell, "알림")
		{
			all = Theme.Button("모두 읽음", () => Seen(null));
			all.HorizontalAlignment = HorizontalAlignment.Left;
			Content = Theme.Sheet(Theme.Stack(Theme.Heading("알림"), all, list));
			Refresh();
		}

		void Seen(long? id)
		{
			if (!Shell.Try(() => Shell.Session.Write(() => Notifications.Seen(id)))) return;
			Shell.RefreshTree();
			Refresh();
		}

		public override void Refresh()
		{
			var notices = Read(() => Notifications.List());
			all.Visibility = notices.Any(n => !n.Seen) ? Visibility.Visible : Visibility.Collapsed;
			Fill(list, notices, n =>
			{
				string text = (n.Actor ?? "미상") + Texts[n.Type], content = string.IsNullOrEmpty(n.Content) ? n.CommentId != null ? "삭제된 댓글입니다." : "" : n.Content;
				var card = Theme.CardButton(text, null, () =>
				{
					if (!n.Seen) Seen(n.Id);
					OpenPage(n.PageId, n.CommentId);
				});
				card.Content = Theme.Stack(Theme.Label(text, 14, !n.Seen), content == "" ? null : Theme.Note(content), Theme.Note((n.PageTitle == "" ? "제목 없음" : n.PageTitle) + "　·　" + Theme.Stamp(n.CreatedAt)));
				if (!n.Seen)
				{
					card.BorderThickness = new Thickness(3, 1, 1, 1);
					card.BorderBrush = Theme.Accent;
					AutomationProperties.SetName(card, "읽지 않음, " + text);
				}
				return card;
			}, "알림이 없습니다.");
		}
	}
}
