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
	/// <summary>본문의 첨부 그림과 매크로(목차, 하위 문서, 삽입한 문서). 읽는 사람이 볼 수 있는 것만 채운다</summary>
	class Macros
	{
		readonly Shell shell;
		readonly long pageId;
		readonly Dictionary<string, ImageSource> pictures = new Dictionary<string, ImageSource>();
		/// <summary>목차를 눌렀을 때</summary>
		public Action<Block> Go = block => { };

		public Macros(Shell shell, long pageId)
		{
			this.shell = shell;
			this.pageId = pageId;
		}

		/// <summary>첨부 주소의 그림. 없거나 볼 수 없거나 그림이 아니면 null</summary>
		public ImageSource Picture(string src)
		{
			ImageSource picture;
			if (pictures.TryGetValue(src, out picture)) return picture;
			var match = Regex.Match(src, "^/api/files/([0-9a-f-]{36})$");
			if (!match.Success) return null;
			try
			{
				string path = shell.Session.Read(() => Files.Content(Files.Get(match.Groups[1].Value)));
				var bitmap = new BitmapImage();
				bitmap.BeginInit();
				// 파일을 잡고 있지 않게 바로 읽는다
				bitmap.CacheOption = BitmapCacheOption.OnLoad;
				bitmap.UriSource = new Uri(path);
				bitmap.EndInit();
				bitmap.Freeze();
				picture = bitmap;
			}
			catch (ApiException) { }
			catch (NotSupportedException) { }
			catch (IOException) { }
			// 깨진 그림
			catch (ArgumentException) { }
			catch (System.Runtime.InteropServices.COMException) { }
			catch (OverflowException) { }
			return pictures[src] = picture;
		}

		/// <summary>빈 상자. 내용은 Fill 이 채운다</summary>
		public UIElement Make(Node node)
		{
			var box = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Background = Theme.Window, Padding = new Thickness(14, 9, 14, 11), Tag = node };
			AutomationProperties.SetName(box, Caption(node));
			return box;
		}

		static string Caption(Node node) { return node["data-macro"] == "toc" ? "목차" : node["data-macro"] == "children" ? "하위 문서" : "삽입한 문서"; }

		static IEnumerable<Block> All(IEnumerable<Block> blocks)
		{
			foreach (var block in blocks)
			{
				yield return block;
				var inner = block is Section ? ((Section)block).Blocks : block is List ? ((List)block).ListItems.SelectMany(i => i.Blocks)
					: block is Table ? ((Table)block).RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells).SelectMany(c => c.Blocks) : Enumerable.Empty<Block>();
				foreach (var child in All(inner)) yield return child;
			}
		}

		/// <summary>본문의 매크로를 채운다. again 이 거짓이면 이미 채운 것은 목차만 다시 읽는다</summary>
		public void Fill(FlowDocument document, bool again) { Fill(document, pageId, again, false); }

		void Fill(FlowDocument document, long page, bool again, bool nested)
		{
			var boxes = All(document.Blocks).OfType<BlockUIContainer>().Select(b => b.Child).OfType<Border>().Where(b => b.Tag is Node).ToList();
			if (boxes.Count == 0) return;
			var heads = All(document.Blocks).OfType<Paragraph>().Where(p => p.Tag is Mark && (Mark.Of(p).Name == "h2" || Mark.Of(p).Name == "h3") && Place.Text(p).Trim() != "").ToList();
			foreach (var box in boxes)
			{
				var node = (Node)box.Tag;
				string kind = node["data-macro"], state = kind == "toc" ? string.Join("\n", heads.Select(h => Mark.Of(h).Name + Place.Text(h))) : "filled";
				if (!again && box.Child != null && Equals(((FrameworkElement)box.Child).Tag, state)) continue;
				var body = Theme.Stack(Theme.Note(Caption(node)));
				if (kind == "toc")
				{
					foreach (var head in heads)
					{
						var target = head;
						var link = Theme.Link(Place.Text(head).Trim(), () => Go(target));
						link.HorizontalAlignment = HorizontalAlignment.Left;
						link.Margin = new Thickness(Mark.Of(head).Name == "h3" ? 18 : 0, 5, 0, 0);
						body.Children.Add(link);
					}
					if (heads.Count == 0) body.Children.Add(Theme.Empty("제목을 쓰면 목차가 여기에 나옵니다."));
				}
				else if (kind == "children")
				{
					var children = shell.Index.Find(page) == null ? new List<Page>() : shell.Index.Children(page);
					foreach (var child in children) body.Children.Add(Open(child));
					if (children.Count == 0) body.Children.Add(Theme.Empty("하위 문서가 없습니다."));
				}
				else Include(body, node, page, nested);
				body.Tag = state;
				box.Child = body;
			}
		}

		Button Open(Page page)
		{
			var link = Theme.Link(PageIndex.Name(page), () => shell.Open("page:" + page.Id));
			link.HorizontalAlignment = HorizontalAlignment.Left;
			link.Margin = new Thickness(0, 5, 0, 0);
			return link;
		}

		void Include(StackPanel body, Node node, long page, bool nested)
		{
			long id;
			Page source = null;
			if (long.TryParse(node["data-page"], out id))
			{
				try { source = shell.Session.Read(() => Pages.Document(id)); }
				catch (ApiException) { }
			}
			if (source == null)
			{
				body.Children.Add(Theme.Empty("삽입한 문서가 삭제됐거나 볼 권한이 없습니다."));
				return;
			}
			body.Children.Add(Open(source));
			// 문서가 서로를 삽입해도 끝나도록 안쪽 문서의 삽입은 링크만 보인다
			if (nested || id == page || Flow.IsBlank(source.Content ?? "")) return;
			var document = new FlowDocument { PagePadding = new Thickness(), FontFamily = Theme.Font, FontSize = 15, LineHeight = 26, Foreground = Theme.Text };
			document.Blocks.AddRange(new FlowReader { Picture = Picture, Macro = Make, Paper = true }.Read(source.Content));
			Fill(document, id, true, true);
			document.AddHandler(Hyperlink.ClickEvent, new RoutedEventHandler((s, e) =>
			{
				var link = e.OriginalSource as Hyperlink;
				if (link == null) return;
				e.Handled = true;
				shell.OpenLink(Mark.Of(link).Shape["href"]);
			}));
			var box = new RichTextBox(document) { IsReadOnly = true, IsDocumentEnabled = true, BorderThickness = new Thickness(), Padding = new Thickness(), Background = Brushes.Transparent, Margin = new Thickness(0, 8, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
			AutomationProperties.SetName(box, "삽입한 문서 " + PageIndex.Name(source));
			body.Children.Add(box);
		}
	}
}
