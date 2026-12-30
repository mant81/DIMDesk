using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DIMDesk
{
	/// <summary>댓글, 답글, 멘션. 읽을 수 있으면 누구나 쓴다</summary>
	class CommentPanel
	{
		public const string Name_ = "댓글";
		static readonly Regex Word = new Regex(@"@([^\s@]*)$");

		readonly PageView view;
		readonly Shell shell;
		readonly List<Reader> people;
		readonly StackPanel list = new StackPanel { Margin = new Thickness(16, 14, 16, 16) };
		Border opened;

		/// <summary>패널을 연다. 본문에서 고른 글을 댓글에 붙인다. focus 는 보일 댓글의 번호</summary>
		public CommentPanel(PageView view, long? focus)
		{
			this.view = view;
			shell = view.Shell;
			people = view.Readers();
			string quote = view.Editor.Quote;
			Draw(quote.Length > 500 ? quote.Substring(0, 500) : quote, focus);
			shell.ShowPanel(Name_, new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
		}

		void Draw(string quote, long? focus)
		{
			var all = shell.Session.Read(() => Comments.List(view.Id));
			list.Children.Clear();
			opened = null;
			int open = all.Count(c => !c.Deleted && !c.Resolved);
			if (open > 0) list.Children.Add(Theme.Note("열린 댓글 " + open));
			list.Children.Add(Form(null, quote, null));
			foreach (var thread in all.Where(c => c.ParentId == null).OrderBy(c => c.Resolved).ThenBy(c => c.Id))
			{
				list.Children.Add(Card(thread, focus));
				foreach (var reply in all.Where(c => c.ParentId == thread.Id)) list.Children.Add(Card(reply, focus));
			}
			if (all.Count == 0) list.Children.Add(Theme.Empty("아직 댓글이 없습니다. 본문을 선택하고 댓글을 누르면 그 문장에 답니다."));
		}

		void Change(Action job) { shell.Try(() => { shell.Session.Write(job); Draw("", null); view.CountComments(); }); }

		UIElement Card(Comment comment, long? focus)
		{
			var head = Theme.Row(Theme.Label(comment.Deleted ? "" : comment.Author ?? "미상", 13, true),
				Theme.Note(Theme.Stamp(comment.CreatedAt) + (comment.UpdatedAt != comment.CreatedAt && !comment.Deleted && !comment.Resolved ? " (수정됨)" : "")));
			var body = Theme.Stack(head);
			if (!comment.Quote.Blank())
			{
				var find = Kit.Link(comment.Quote, () => { if (!view.FindQuote(comment.Quote)) Dialogs.Message(shell, "본문에서 이 문장을 찾을 수 없습니다. 원문이 바뀌었거나 삭제됐습니다."); });
				find.ToolTip = "본문에서 찾기";
				body.Children.Add(new Border { BorderBrush = Theme.SoftLine, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(8, 0, 0, 0), Margin = new Thickness(0, 0, 0, 6), Child = find });
			}
			body.Children.Add(Theme.Label(comment.Deleted ? "삭제된 댓글입니다." : comment.Content, 13, false, comment.Deleted || comment.Resolved ? Theme.Muted : null));
			var card = Theme.Card(body, 11);
			AutomationProperties.SetName(card, "댓글 " + comment.Id);
			if (comment.ParentId != null) card.Margin = new Thickness(22, 0, 0, 8);
			if (comment.Resolved) card.Background = Theme.Gray;
			if (focus == comment.Id)
			{
				card.BorderBrush = Theme.Accent;
				card.Loaded += (s, e) => card.BringIntoView();
			}
			if (comment.Deleted) return card;
			bool mine = comment.AuthorId == shell.Session.User.Id;
			var tools = new WrapPanel { Margin = new Thickness(-6, 6, 0, 0) };
			if (comment.ParentId == null) tools.Children.Add(Theme.Flat("답글", () => Open(card, body, Form(comment.Id, "", null))));
			if (comment.ParentId == null && (mine || view.Writable)) tools.Children.Add(Theme.Flat(comment.Resolved ? "다시 열기" : "해결", () => Change(() => Comments.Resolve(comment.Id, !comment.Resolved))));
			if (mine) tools.Children.Add(Theme.Flat("수정", () => Open(card, body, Form(null, "", comment))));
			if (mine || view.Page.Role == Role.MANAGER) tools.Children.Add(Kit.Danger("삭제", () => { if (Dialogs.Confirm(shell, "댓글을 삭제할까요?")) Change(() => Comments.Delete(comment.Id)); }));
			if (tools.Children.Count > 0) body.Children.Add(tools);
			return card;
		}

		void Open(Border card, StackPanel body, StackPanel form)
		{
			// 답글이나 수정 칸은 하나만 연다
			if (opened != null) ((StackPanel)opened.Child).Children.RemoveAt(((StackPanel)opened.Child).Children.Count - 1);
			opened = card;
			body.Children.Add(form);
			Kit.Focus(form.Children.OfType<TextBox>().First());
		}

		StackPanel Form(long? parent, string quote, Comment edit)
		{
			var form = new StackPanel { Margin = new Thickness(0, 6, 0, 14) };
			if (quote != "") form.Children.Add(new Border { BorderBrush = Theme.SoftLine, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(8, 0, 0, 0), Margin = new Thickness(0, 0, 0, 8), Child = Theme.Note(quote) });
			var text = Theme.Memo("댓글", "댓글을 입력하세요. @로 사람을 부릅니다", edit == null ? "" : edit.Content);
			text.MaxLength = 5000;
			var menu = new StackPanel();
			AutomationProperties.SetName(menu, "멘션할 사람");
			var called = new Dictionary<long, string>();
			text.TextChanged += (s, e) =>
			{
				menu.Children.Clear();
				var word = Word.Match(text.Text.Substring(0, text.SelectionStart));
				if (!word.Success) return;
				foreach (var found in people.Where(p => (p.Name + p.LoginId).IndexOf(word.Groups[1].Value, StringComparison.OrdinalIgnoreCase) >= 0).Take(6))
				{
					var person = found;
					menu.Children.Add(Theme.Flat(person.Name + " (" + person.LoginId + ")", () =>
					{
						string name = "@" + person.Name + " ";
						text.Select(word.Index, word.Length);
						text.SelectedText = name;
						text.Select(word.Index + name.Length, 0);
						called[person.UserId] = person.Name;
						menu.Children.Clear();
						text.Focus();
					}));
				}
			};
			form.Children.Add(text);
			form.Children.Add(menu);
			var submit = Theme.Primary(edit == null ? "등록" : "수정", () =>
			{
				// 고른 뒤 지운 이름은 부르지 않는다
				var mentions = called.Where(p => text.Text.Contains("@" + p.Value)).Select(p => p.Key).ToList();
				if (edit != null) Change(() => Comments.Edit(edit.Id, text.Text, mentions));
				else Change(() => Comments.Add(view.Id, parent, text.Text, quote == "" ? null : quote, mentions));
			});
			submit.HorizontalAlignment = HorizontalAlignment.Left;
			submit.Margin = new Thickness(0, 8, 0, 0);
			form.Children.Add(submit);
			return form;
		}
	}
}
