using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace DIMDesk
{
	/// <summary>스마트 링크. 웹 주소 또는 다른 문서 하나</summary>
	[Kind("link")]
	class LinkEditor : BoardEditor
	{
		bool editing;

		public LinkEditor(Shell shell) : base(shell)
		{
			// 탭을 옮긴 사이 가리키는 문서의 이름이 바뀔 수 있다
			Loaded += (s, e) => { if (Page != null) Draw(); };
		}

		protected override void Draw()
		{
			// 쓰고 있는 주소를 지우지 않는다
			if (editing && !Locked && Content != null) return;
			if (Data == null) Edit();
			else Show();
		}

		/// <summary>문서 주소이면 그 문서, 아니거나 볼 수 없으면 null</summary>
		Page Linked(string url)
		{
			var m = Regex.Match(url, @"^/(?:pages|spaces)/(\d{1,18})\z");
			return m.Success ? Shell.Index.Find(long.Parse(m.Groups[1].Value)) : null;
		}

		/// <summary>저장할 주소. 쓸 수 없으면 null</summary>
		internal static string Read(string text)
		{
			string url = text.Trim();
			if (Regex.IsMatch(url, @"^/(pages|spaces)/\d+\z")) return url;
			if (!Regex.IsMatch(url, "^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)) url = "https://" + url;
			Uri uri;
			return Uri.TryCreate(url, UriKind.Absolute, out uri) && (uri.Scheme == "http" || uri.Scheme == "https") && uri.Host != "" ? uri.AbsoluteUri : null;
		}

		string Title()
		{
			string name = Json.Str(Data, "name"), url = Json.Str(Data, "url");
			if (name != "") return name;
			var page = Linked(url);
			if (page != null) return PageIndex.Name(page);
			Uri uri;
			return Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Host != "" ? uri.Host : "DIMPage 문서";
		}

		void Edit()
		{
			editing = false;
			if (Locked)
			{
				Content = Theme.Empty("아직 주소를 넣지 않았습니다.");
				return;
			}
			editing = true;
			string old = Json.Str(Data, "url"), body = Html.Fragment(Page.Content ?? "").InnerText().Trim();
			// 예전에는 본문에 주소를 적었다
			if (old == "" && Regex.IsMatch(body, @"^https?://\S+\z")) old = body;
			var url = Theme.Input("주소", "https:// 또는 DIMPage 문서 주소", old);
			var name = Theme.Input("보일 이름", "보일 이름(선택)", Json.Str(Data, "name"));
			url.Margin = name.Margin = new Thickness(0, 0, 0, 8);
			name.MaxLength = 200;
			Action submit = () =>
			{
				string next = Read(url.Text);
				if (url.Text.Blank() || next == null)
				{
					Dialogs.Message(Shell, "http, https 주소 또는 DIMPage 문서 주소를 입력하세요.");
					url.Focus();
					return;
				}
				Data = new Dictionary<string, object> { { "type", "link" }, { "url", next }, { "name", name.Text.Trim() } };
				editing = false;
				if (Naming != null) Naming(Title());
				Show();
				OnChanged();
			};
			var save = Theme.Primary("저장", submit);
			save.HorizontalAlignment = HorizontalAlignment.Left;
			var form = Kit.Form(submit, url, name, save);
			form.MaxWidth = 520;
			form.HorizontalAlignment = HorizontalAlignment.Left;
			form.Width = 520;
			Content = form;
			// 새 문서는 주소부터 넣는다
			if (Data != null || Page.Title == "") Kit.Focus(url);
		}

		void Show()
		{
			string url = Json.Str(Data, "url");
			bool inside = url.StartsWith("/");
			var page = Linked(url);
			var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
			if (!inside || page != null) tools.Children.Add(Theme.Button("열기", () => Shell.OpenLink(url)));
			if (!Locked) tools.Children.Add(Theme.Flat("수정", Edit));
			DockPanel.SetDock(tools, Dock.Right);
			Content = Theme.Card(new DockPanel
			{
				Children = { tools, Theme.Stack(Theme.Label(Title(), 14, true), Theme.Note(!inside ? url : page == null ? "삭제됐거나 볼 권한이 없습니다" : Shell.Index.Path(page.Id))) }
			});
		}
	}
}
