using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DIMDesk
{
	/// <summary>양식 목록. 미리보기, 검색, 즐겨찾기, 내 템플릿</summary>
	class TemplatePanel
	{
		public const string Name_ = "템플릿", BoardId = "board";
		const string Mine = "내 템플릿", Stars = "즐겨찾기", Author = "DIMDesk";

		class Sample
		{
			public string Id, Title, Author, Html;
			public bool Block;
			/// <summary>내 템플릿의 번호</summary>
			public long? Own;
		}

		readonly PageView view;
		readonly Shell shell;
		readonly bool block;
		readonly List<Form> forms = Forms.List();
		readonly TextBox query = Theme.Input("양식 검색", "양식 이름, 내용, 작성자 검색");
		readonly ComboBox order;
		readonly WrapPanel filters = new WrapPanel(), shelf = new WrapPanel();
		List<Sample> samples;
		List<string> stars;
		string filter = "";

		public TemplatePanel(PageView view, bool block)
		{
			this.view = view;
			this.block = block;
			shell = view.Shell;
			Action draw = Draw;
			query.TextChanged += (s, e) => draw();
			order = Theme.Select("정렬 기준", new[] { Theme.Option("", "기본 순서"), Theme.Option("name", "이름순"), Theme.Option("new", "최근 추가순") }, "", v => draw());
			foreach (var pair in new[] { Theme.Option("", "모두"), Theme.Option(Mine, Mine), Theme.Option(Stars, Stars) })
			{
				string name = pair.Key;
				var button = Theme.Flat(pair.Value, () => { filter = name; Draw(); });
				button.Tag = name;
				filters.Children.Add(button);
			}
			query.Margin = order.Margin = new Thickness(0, 0, 0, 8);
			filters.Margin = new Thickness(0, 0, 0, 8);
			var store = Theme.Button("＋ 현재 본문을 내 템플릿으로 저장", () => shell.Try(Store));
			store.Margin = new Thickness(0, 0, 0, 12);
			var tabs = Kit.Tabs("페이지", "블록", block, second => { if (second != block) new TemplatePanel(view, second); });
			Read();
			Kit.Panel(shell, Name_, tabs, query, filters, order, block ? null : store, shelf);
			Draw();
		}

		void Read()
		{
			var library = shell.Session.Read(() => Templates.Library());
			stars = library.Favorites;
			samples = new List<Sample>();
			if (!view.Special) samples.Add(new Sample { Id = BoardId, Title = "프로젝트 보드", Author = Author, Html = "<h2>프로젝트 보드</h2><table><tbody><tr><th>시작 전</th><th>진행 중</th><th>완료</th></tr><tr><td>＋ 항목 추가</td><td>＋ 항목 추가</td><td>＋ 항목 추가</td></tr></tbody></table>" });
			samples.AddRange(forms.Select(f => new Sample { Id = f.Id, Title = f.Title, Author = Author, Html = f.Html, Block = f.Block }));
			samples.AddRange(library.Templates.Select(t => new Sample { Id = "mine-" + t.Id, Title = t.Title, Author = shell.Session.User.Name, Html = t.Html, Own = t.Id }));
		}

		void Draw()
		{
			foreach (Button button in filters.Children) button.Background = Equals(button.Tag, filter) ? Theme.Soft : Brushes.Transparent;
			string word = query.Text.Trim();
			var found = samples.Where(s => s.Block == block && (word == "" || (s.Title + s.Author + Html.Fragment(s.Html).InnerText()).IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0)
				&& (filter == "" || (filter == Mine ? s.Own != null : stars.Contains(s.Id)))).ToList();
			string by = Theme.Chosen(order);
			if (by == "name") found = found.OrderBy(s => s.Title, StringComparer.Create(new CultureInfo("ko-KR"), true)).ToList();
			if (by == "new") found.Reverse();
			shelf.Children.Clear();
			foreach (var sample in found) shelf.Children.Add(Card(sample));
			if (found.Count == 0) shelf.Children.Add(Theme.Empty("해당하는 템플릿이 없습니다."));
		}

		/// <summary>본문을 작게 그린 그림</summary>
		static UIElement Preview(string html)
		{
			var document = new FlowDocument { PagePadding = new Thickness(26), FontFamily = Theme.Font, FontSize = 16, LineHeight = 28, Foreground = Theme.Text };
			document.Blocks.AddRange(new FlowReader { Paper = true, Macro = n => new Border { Height = 50, Background = Theme.Gray } }.Read(Sanitizer.Clean(html)));
			var box = new RichTextBox(document) { Width = 640, Height = 520, IsReadOnly = true, Focusable = false, IsHitTestVisible = false, BorderThickness = new Thickness(), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
			AutomationProperties.SetName(box, "미리보기");
			return new Viewbox { Width = 134, Height = 109, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Left, Child = box };
		}

		UIElement Card(Sample sample)
		{
			var card = new Grid { Width = 140, Margin = new Thickness(0, 0, 6, 12) };
			var body = Theme.Stack(new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(1), ClipToBounds = true, Child = Preview(sample.Html) }, Theme.Label(sample.Title, 13, true), Theme.Note(sample.Author));
			((FrameworkElement)body.Children[1]).Margin = new Thickness(0, 6, sample.Own == null ? 26 : 50, 0);
			var apply = new Button { Style = Theme.Named("Flat"), Content = body, Padding = new Thickness(2), HorizontalContentAlignment = HorizontalAlignment.Left };
			AutomationProperties.SetName(apply, sample.Title);
			apply.Click += (s, e) => shell.Try(() =>
			{
				if (sample.Id != BoardId) { view.Apply(sample.Html, block); return; }
				view.AddBoard();
				shell.ClosePanel();
			});
			card.Children.Add(apply);
			bool on = stars.Contains(sample.Id);
			var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 16) };
			if (sample.Own != null) tools.Children.Add(Theme.IconButton("\uE74D", sample.Title + " 삭제", () => Remove(sample), 12));
			var star = Theme.IconButton(on ? "\uE735" : "\uE734", sample.Title + (on ? " 즐겨찾기 해제" : " 즐겨찾기"), () => shell.Try(() =>
			{
				shell.Session.Write(() => Templates.Favorite(sample.Id, !on));
				Read();
				Draw();
			}), 12);
			tools.Children.Add(star);
			card.Children.Add(tools);
			return card;
		}

		void Remove(Sample sample)
		{
			if (!Dialogs.Confirm(shell, sample.Title + " 템플릿을 삭제할까요?")) return;
			shell.Try(() =>
			{
				shell.Session.Write(() => Templates.Delete(sample.Own.Value));
				Read();
				Draw();
			});
		}

		void Store()
		{
			// 그림은 이 문서의 첨부라 다른 문서에서 쓰면 권한이 맞지 않는다
			var body = Html.Fragment(view.Editor.Html);
			foreach (var image in body.Find("img")) image.Remove();
			shell.Session.Write(() => Templates.Add(view.Title.Blank() ? "제목 없음" : view.Title, body.InnerHtml()));
			filter = Mine;
			query.Text = "";
			Read();
			Draw();
		}
	}
}
