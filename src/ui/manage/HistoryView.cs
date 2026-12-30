using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DIMDesk
{
	/// <summary>저장 이력. 지난 버전을 보고, 두 버전을 나란히 비교하고, 복원하고, 지운다. ?v=번호 또는 ?from=번호&amp;to=번호 로 연다</summary>
	[View("history")]
	class HistoryView : View
	{
		static readonly string[] Phases = { "시작 전", "진행 중", "완료" };

		readonly Shell shell;
		readonly long pageId;
		readonly ListBox list = new ListBox { BorderThickness = new Thickness(), Background = Theme.Window, Padding = new Thickness(6) };
		readonly StackPanel pick = new StackPanel { Margin = new Thickness(12, 10, 12, 8) };
		readonly ContentControl host = new ContentControl { Focusable = false };
		List<PageVersion> versions = new List<PageVersion>();
		ComboBox from, to;
		/// <summary>보고 있는 비교. 한 버전만 보면 null</summary>
		int[] pair;

		public HistoryView(Shell shell, string argument)
		{
			this.shell = shell;
			long.TryParse(argument, out pageId);
			AutomationProperties.SetName(list, "저장 이력");
			var back = Theme.Link("문서로 돌아가기", () => shell.Open("page:" + pageId));
			back.HorizontalAlignment = HorizontalAlignment.Left;
			back.Margin = new Thickness(4, 10, 4, 0);
			DockPanel.SetDock(back, Dock.Top);
			DockPanel.SetDock(pick, Dock.Top);
			var side = new Border { Width = 260, Background = Theme.Window, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = new DockPanel { Children = { back, pick, list } } };
			Content = new DockPanel { Children = { side, host } };
			list.SelectionChanged += (s, e) =>
			{
				if (list.SelectedItem != null) shell.Try(() => ShowVersion(Chosen));
			};
			Refresh();
		}

		public override string Title
		{
			get
			{
				var page = shell.Index.Find(pageId);
				return "이력" + (page == null ? "" : " - " + PageIndex.Name(page));
			}
		}

		Page Page_()
		{
			var page = shell.Index.Find(pageId);
			if (page == null || page.Space) throw ApiException.NotFound("페이지가 없습니다.");
			return page;
		}

		int Chosen { get { return (int)((ListBoxItem)list.SelectedItem).Tag; } }

		public override void Arrive(string query)
		{
			var v = Regex.Match(query, @"^v=(\d{1,9})\z");
			var both = Regex.Match(query, @"^from=(\d{1,9})&to=(\d{1,9})\z");
			if (both.Success) ShowCompare(int.Parse(both.Groups[1].Value), int.Parse(both.Groups[2].Value));
			else if (v.Success) Select(int.Parse(v.Groups[1].Value));
		}

		/// <summary>보던 버전을 다시 연다. 지워졌으면 최신 버전을 연다</summary>
		public override void Refresh()
		{
			Page_();
			int before = list.SelectedItem == null ? 0 : Chosen;
			var compared = pair;
			versions = shell.Session.Read(() => Versions.List(pageId));
			list.Items.Clear();
			foreach (var version in versions)
			{
				var row = new ListBoxItem { Tag = version.VersionNo, Content = Theme.Stack(Theme.Label("v" + version.VersionNo + "  " + Label(version), 13, true), Theme.Note(Info(version))) };
				AutomationProperties.SetName(row, "v" + version.VersionNo + " " + Label(version));
				list.Items.Add(row);
			}
			DrawPick();
			if (versions.Count == 0) host.Content = Theme.Sheet(Theme.Empty("아직 저장한 이력이 없습니다.\n저장(Ctrl+S)을 누르거나 다른 페이지로 이동하면 남습니다."));
			else if (compared != null && compared.All(no => versions.Any(v => v.VersionNo == no))) ShowCompare(compared[0], compared[1]);
			else Select(versions.Any(v => v.VersionNo == before) ? before : versions[0].VersionNo);
		}

		void Select(int versionNo)
		{
			var row = list.Items.Cast<ListBoxItem>().FirstOrDefault(i => (int)i.Tag == versionNo);
			if (row == null) throw ApiException.NotFound("버전이 없습니다.");
			if (list.SelectedItem == row) ShowVersion(versionNo);
			else list.SelectedItem = row;
			list.ScrollIntoView(row);
		}

		void DrawPick()
		{
			pick.Children.Clear();
			if (versions.Count < 2) return;
			var numbers = versions.Select(v => Theme.Option(v.VersionNo, "v" + v.VersionNo)).ToList();
			from = Theme.Select("비교할 이전 버전", numbers, numbers[1].Key);
			to = Theme.Select("비교할 다음 버전", numbers, numbers[0].Key);
			from.MinWidth = to.MinWidth = 66;
			pick.Children.Add(Theme.Row(from, Theme.Label("→"), to, Theme.Button("비교", () =>
			{
				if (Theme.Chosen(from) == Theme.Chosen(to)) Dialogs.Message(shell, "같은 버전을 선택했습니다.");
				else shell.Try(() => ShowCompare(int.Parse(Theme.Chosen(from)), int.Parse(Theme.Chosen(to))));
			})));
		}

		static string Label(PageVersion version) { return version.Reason + (version.FromNo == null ? "" : " (v" + version.FromNo + ")"); }

		static string Info(PageVersion version)
		{
			string by = string.Join(", ", new[] { version.Author.Blank() ? "미상" : version.Author, version.CoAuthors }.Where(t => !t.Blank()));
			return string.Join("  ·  ", new[] { Theme.Stamp(version.CreatedAt), by, version.Note }.Where(t => !t.Blank()));
		}

		static string TitleOf(PageVersion version) { return version.Title == "" ? "제목 없음" : version.Title; }

		PageVersion Read(int versionNo) { return shell.Session.Read(() => Versions.Get(pageId, versionNo)); }

		// ---- 한 버전 ----

		void ShowVersion(int versionNo)
		{
			var version = Read(versionNo);
			pair = null;
			var page = Page_();
			var bar = Theme.Row();
			bar.Margin = new Thickness(0, 10, 0, 14);
			if (PageIndex.Writable(page))
			{
				bar.Children.Add(Theme.Button("이 버전으로 복원", () => Restore(versionNo)));
				// 최신 버전은 독자가 보는 내용이라 지울 수 없다
				if (page.Role == Role.MANAGER && versions[0].VersionNo != versionNo)
				{
					var erase = Theme.Button("이 버전 삭제", () => Erase(versionNo));
					erase.Margin = new Thickness(8, 0, 0, 0);
					bar.Children.Add(erase);
				}
			}
			var title = Theme.Heading(TitleOf(version));
			title.Margin = new Thickness(0, 0, 0, 4);
			var body = Theme.Stack(title, Theme.Note("v" + versionNo + "  ·  " + Label(version) + "  ·  " + Info(version)), bar);
			Draw(body, version, null);
			host.Content = Theme.Sheet(body);
		}

		void Restore(int versionNo)
		{
			if (!Dialogs.Confirm(shell, "v" + versionNo + "(으)로 복원할까요? 지금 내용은 이력에 남습니다.")) return;
			if (!shell.Commit(() => Versions.Restore(pageId, versionNo))) return;
			// 다음에 이 탭으로 돌아오면 새로 생긴 버전을 보여 준다
			list.SelectedItem = null;
			shell.Open("page:" + pageId);
			// 이미 열려 있던 문서는 복원하기 전 내용을 들고 있다
			shell.RefreshTab();
		}

		void Erase(int versionNo)
		{
			if (!Dialogs.Confirm(shell, "v" + versionNo + " 버전을 삭제할까요? 되돌릴 수 없으며, 이 버전에만 있는 첨부 파일도 지워집니다.")) return;
			if (shell.Commit(() => Versions.Erase(pageId, versionNo))) shell.RefreshTab();
		}

		// ---- 비교 ----

		void ShowCompare(int before, int after)
		{
			PageVersion a = Read(before), b = Read(after);
			list.SelectedItem = null;
			pair = new[] { before, after };
			from.SelectedValue = before.ToString();
			to.SelectedValue = after.ToString();
			var left = new List<DiffLine>();
			var right = new List<DiffLine>();
			StackPanel first = Side(a, b, left), second = Side(b, a, right);
			var grid = new Grid { Children = { first, second } };
			grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			grid.ColumnDefinitions.Add(new ColumnDefinition());
			grid.ColumnDefinitions.Add(new ColumnDefinition());
			// 좁으면 위아래로 놓는다
			grid.SizeChanged += (s, e) =>
			{
				bool narrow = grid.ActualWidth < 560;
				Grid.SetColumnSpan(first, narrow ? 2 : 1);
				Grid.SetColumnSpan(second, narrow ? 2 : 1);
				Grid.SetColumn(second, narrow ? 0 : 1);
				Grid.SetRow(second, narrow ? 1 : 0);
				first.Margin = new Thickness(0, 16, narrow ? 0 : 12, 0);
				second.Margin = new Thickness(narrow ? 0 : 12, 16, 0, 0);
			};
			DiffLine.Mark(left, right);
			var changed = Changed(a, b);
			host.Content = Theme.Sheet(Theme.Stack(Theme.Heading("버전 비교"), Theme.Label(changed.Count > 0 ? "변경: " + string.Join(", ", changed) : "두 버전의 내용이 같습니다."), grid), 1500);
		}

		static List<string> Changed(PageVersion a, PageVersion b)
		{
			var changed = new List<string>();
			if (a.Title != b.Title) changed.Add("제목");
			if (a.Content != b.Content) changed.Add("본문");
			if (a.Board != b.Board) changed.Add((a.Board ?? b.Board).StartsWith("[", StringComparison.Ordinal) ? "보드" : "편집기 내용");
			if (a.FileIds != b.FileIds) changed.Add("첨부");
			return changed;
		}

		StackPanel Side(PageVersion version, PageVersion other, List<DiffLine> units)
		{
			var title = Theme.Label(TitleOf(version), 19, true);
			title.Margin = new Thickness(0, 4, 0, 10);
			if (version.Title != other.Title) title.Background = Theme.Yellow;
			var body = Theme.Stack(Theme.Note("v" + version.VersionNo + "  ·  " + Label(version) + "  ·  " + Theme.Stamp(version.CreatedAt)), title);
			Draw(body, version, units);
			return body;
		}

		// ---- 내용 ----

		/// <summary>보드, 본문, 첨부를 차례로 그린다. units 가 있으면 비교할 줄을 모은다</summary>
		void Draw(StackPanel body, PageVersion version, List<DiffLine> units)
		{
			object board = version.Board == null ? null : Json.Parse(version.Board);
			if (board is List<object>)
			{
				body.Children.Add(Theme.Section("프로젝트 보드"));
				var rows = new List<string[]> { new[] { "이름", "상태", "담당자", "기한" } };
				rows.AddRange(Json.Items(board).Select(t => new[] { Json.Str(t, "title"), Phases.ElementAtOrDefault(Json.Int(t, "status")), Json.Str(t, "owner"), Json.Str(t, "date") }));
				body.Children.Add(Sheet(rows, units));
			}
			else if (board != null) body.Children.Add(Sheet(KindRows(board), units));
			body.Children.Add(Body(version.Content, units));
			if (version.Files.Count == 0) return;
			body.Children.Add(Theme.Section("첨부파일 " + version.Files.Count));
			foreach (var file in version.Files)
			{
				string id = file.Id;
				var line = Parts.Line(Theme.Stack(Theme.Label(file.Name), Theme.Note(Theme.Size(file.SizeBytes))), Theme.Button("저장...", () => Download(id)));
				body.Children.Add(line);
				if (units != null) units.Add(new DiffLine(id, () => line.Background = Theme.Yellow));
			}
		}

		void Download(string id)
		{
			shell.Try(() =>
			{
				var file = shell.Session.Read(() => Files.Get(id));
				string source = Files.Content(file);
				string path = Dialogs.SaveFile(shell, "첨부 저장", file.Name, "모든 파일|*.*");
				if (path == null) return;
				try { File.Copy(source, path, true); }
				catch (IOException e) { throw ApiException.BadRequest(e.Message); }
				catch (UnauthorizedAccessException e) { throw ApiException.BadRequest(e.Message); }
				shell.Status("저장했습니다: " + path);
			});
		}

		/// <summary>화이트보드, 데이터베이스, 스마트 링크의 지난 내용을 표로 보여 준다</summary>
		static List<string[]> KindRows(object data)
		{
			var rows = new List<string[]>();
			string type = Json.Str(data, "type");
			if (type == "whiteboard")
			{
				rows.Add(new[] { "메모", "효과", "노력", "결정", "사유" });
				foreach (object note in Json.Items(Json.Get(data, "notes")))
					rows.Add(new[] { Json.Str(note, "text"), Json.Str(note, "effect"), Json.Str(note, "effort"), Json.Str(note, "decision") + (Equals(Json.Get(note, "review"), true) ? " · 재검토" : ""), Json.Str(note, "reason") });
			}
			else if (type == "database")
			{
				var columns = Json.Items(Json.Get(data, "columns"));
				rows.Add(columns.Select(c => Json.Str(c, "name")).ToArray());
				foreach (object row in Json.Items(Json.Get(data, "rows")))
				{
					object values = Json.Get(row, "values");
					rows.Add(columns.Select(c => Json.Str(c, "type") == "check" ? Equals(Json.Get(values, Json.Str(c, "id")), true) ? "예" : "아니요" : Json.Str(values, Json.Str(c, "id"))).ToArray());
				}
			}
			else
			{
				rows.Add(new[] { "주소", "보일 이름" });
				rows.Add(new[] { Json.Str(data, "url"), Json.Str(data, "name") });
			}
			return rows;
		}

		/// <summary>첫 줄이 제목인 표</summary>
		static UIElement Sheet(List<string[]> rows, List<DiffLine> units)
		{
			var table = new StackPanel();
			for (int i = 0; i < rows.Count; i++)
			{
				var line = new Grid { Background = i == 0 ? Theme.Gray : Theme.Panel };
				foreach (string text in rows[i])
				{
					var cell = Theme.Label(text, 13, i == 0);
					var box = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(8, 5, 8, 5), Child = cell };
					Grid.SetColumn(box, line.ColumnDefinitions.Count);
					line.ColumnDefinitions.Add(new ColumnDefinition());
					line.Children.Add(box);
				}
				table.Children.Add(line);
				if (units != null) units.Add(new DiffLine(string.Join("\t", rows[i]), () => line.Background = Theme.Yellow));
			}
			return new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(1, 1, 0, 0), Margin = new Thickness(0, 0, 0, 14), Child = table };
		}

		UIElement Body(string html, List<DiffLine> units, bool nested = false)
		{
			if (Flow.IsBlank(html)) return Theme.Empty("본문 없음");
			// 할 일의 네모와 행 번호를 글자로 넣는다
			var blocks = new FlowReader { Paper = true, Picture = Picture, Macro = node => Macro(node, html, nested) }.Read(html);
			// 넣은 글자는 비교하지 않는다. 행을 하나 끼우면 아래 번호가 모두 달라지기 때문이다
			if (units != null) units.AddRange(Lines(blocks).Zip(Lines(new FlowReader().Read(html)), (shown, plain) => new DiffLine(plain.Key, shown.Value)));
			var document = new FlowDocument { PagePadding = new Thickness(), FontFamily = Theme.Font, FontSize = 15, LineHeight = 24, Foreground = Theme.Text };
			document.Blocks.AddRange(blocks);
			document.AddHandler(Hyperlink.ClickEvent, new RoutedEventHandler((s, e) =>
			{
				var link = e.OriginalSource as Hyperlink;
				if (link != null) shell.OpenLink(Mark.Of(link).Shape["href"]);
			}));
			var box = new RichTextBox(document) { IsReadOnly = true, IsDocumentEnabled = true, BorderThickness = new Thickness(), Padding = new Thickness(), Margin = new Thickness(-5, 0, -5, 0), Background = Brushes.Transparent, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
			AutomationProperties.SetName(box, "본문");
			// 휠이 본문에서 멈추지 않고 화면을 굴린다
			Kit.PassWheel(box, up => false);
			return box;
		}

		/// <summary>첨부 그림. 없거나 Windows 가 읽지 못하는 형식이면 null</summary>
		ImageSource Picture(string src)
		{
			try
			{
				var image = new BitmapImage();
				image.BeginInit();
				image.CacheOption = BitmapCacheOption.OnLoad;
				image.UriSource = new Uri(shell.Session.Read(() => Files.Content(Files.Get(src.Substring(src.LastIndexOf('/') + 1)))));
				image.EndInit();
				return image;
			}
			catch (ApiException) { return null; }
			catch (IOException) { return null; }
			catch (NotSupportedException) { return null; }
			catch (ArgumentException) { return null; }
		}

		/// <summary>목차, 하위 문서, 문서 삽입. 읽는 사람이 볼 수 있는 문서만 채운다. nested 면 삽입한 문서의 안이다</summary>
		UIElement Macro(Node node, string html, bool nested)
		{
			var box = new StackPanel();
			string kind = node["data-macro"];
			if (kind == "toc")
			{
				foreach (var head in Html.Fragment(html).Find("h2", "h3").Where(h => h.InnerText().Trim() != ""))
				{
					var line = Theme.Label(head.InnerText().Trim(), 14);
					line.Margin = new Thickness(head.Name == "h3" ? 20 : 0, 2, 0, 2);
					box.Children.Add(line);
				}
				return Theme.Card(box.Children.Count > 0 ? box : (UIElement)Theme.Note("제목을 쓰면 목차가 여기에 나옵니다."));
			}
			if (kind == "children")
			{
				foreach (var child in shell.Index.Children(pageId)) box.Children.Add(LinkTo(child));
				return Theme.Card(box.Children.Count > 0 ? box : (UIElement)Theme.Note("하위 문서가 없습니다."));
			}
			long id;
			var page = long.TryParse(node["data-page"], out id) ? shell.Index.Find(id) : null;
			if (page == null || page.Space) return Theme.Card(Theme.Note("삽입한 문서가 삭제됐거나 볼 권한이 없습니다."));
			box.Children.Add(LinkTo(page));
			// 문서가 서로를 삽입해도 끝나도록 안쪽 문서의 삽입은 링크만 보인다
			if (!nested && id != pageId) box.Children.Add(Body(shell.Session.Read(() => Pages.Get(id)).Content, null, true));
			return Theme.Card(box);
		}

		UIElement LinkTo(Page page)
		{
			var link = Theme.Link(PageIndex.Name(page), () => shell.Open("page:" + page.Id));
			link.HorizontalAlignment = HorizontalAlignment.Left;
			return link;
		}

		/// <summary>비교할 단위: 문단, 목록 항목, 표의 행. 안에 문단이나 목록이 더 있으면 그 안에서 나눈다</summary>
		static IEnumerable<KeyValuePair<string, Action>> Lines(IEnumerable<Block> blocks)
		{
			foreach (var block in blocks)
			{
				var list = block as System.Windows.Documents.List;
				var table = block as Table;
				var section = block as Section;
				if (list != null)
				{
					foreach (var item in list.ListItems)
					{
						if (item.Blocks.Count == 1 && item.Blocks.FirstBlock is Paragraph) yield return Line(new FlowWriter().Write(item), item);
						else foreach (var line in Lines(item.Blocks)) yield return line;
					}
				}
				else if (table != null)
				{
					foreach (var row in table.RowGroups.SelectMany(g => g.Rows))
					{
						// 셀에 칠한 배경색보다 위에 보이게 셀마다 칠한다
						if (row.Cells.All(c => c.Blocks.Count == 1 && c.Blocks.FirstBlock is Paragraph)) yield return Line(string.Concat(row.Cells.Select(c => new FlowWriter().Write(c))), row.Cells.ToArray());
						else foreach (var line in row.Cells.SelectMany(c => Lines(c.Blocks))) yield return line;
					}
				}
				else if (section != null) foreach (var line in Lines(section.Blocks)) yield return line;
				else if (Place.Text(block).Trim() != "" || block is BlockUIContainer) yield return Line(new FlowWriter().Write(block, "in"), block);
			}
		}

		static KeyValuePair<string, Action> Line(string sign, params TextElement[] shown)
		{
			return new KeyValuePair<string, Action>(sign, () => { foreach (var element in shown) element.Background = Theme.Yellow; });
		}
	}

	/// <summary>비교하는 한 줄: 문단, 표의 행, 첨부. 한쪽에만 있으면 칠한다</summary>
	class DiffLine
	{
		readonly string sign;
		readonly Action mark;

		public DiffLine(string sign, Action mark)
		{
			this.sign = sign;
			this.mark = mark;
		}

		public static void Mark(List<DiffLine> left, List<DiffLine> right)
		{
			Only(left, right);
			Only(right, left);
		}

		static void Only(List<DiffLine> mine, List<DiffLine> other)
		{
			var rest = other.GroupBy(u => u.sign).ToDictionary(g => g.Key, g => g.Count());
			foreach (var unit in mine)
			{
				int count;
				if (rest.TryGetValue(unit.sign, out count) && count > 0) rest[unit.sign] = count - 1;
				else unit.mark();
			}
		}
	}
}
