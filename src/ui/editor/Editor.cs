using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DIMDesk
{
	/// <summary>본문 편집기. 저장하는 HTML 을 받아 문단과 표로 보이고, 고친 것을 HTML 로 돌려준다</summary>
	class Editor : Grid
	{
		class Step
		{
			public string Before, After;
		}

		public new class Cursor
		{
			public int Block;
			public string Name;
			public Brush Color;
		}

		/// <summary>이만큼 입력을 쉬면 실행 취소의 한 단계로 묶는다</summary>
		static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(700);
		const int MaxSteps = 100;
		// 저장하지 않는 모양을 만드는 기본 단축키
		static readonly HashSet<ICommand> Blocked = new HashSet<ICommand>
		{
			EditingCommands.AlignCenter, EditingCommands.AlignJustify, EditingCommands.AlignLeft, EditingCommands.AlignRight, EditingCommands.IncreaseFontSize, EditingCommands.DecreaseFontSize,
			EditingCommands.ToggleBullets, EditingCommands.ToggleNumbering, EditingCommands.ToggleSubscript, EditingCommands.ToggleSuperscript, EditingCommands.IncreaseIndentation, EditingCommands.DecreaseIndentation
		};

		public readonly RichTextBox Box;
		public readonly TableTools Tables;
		/// <summary>본문 위에 겹쳐 놓는 도구</summary>
		public readonly Canvas Over = new Canvas();
		readonly Marks marks;
		readonly TextBlock hint = Theme.Label("", 16, false, Theme.Muted);
		readonly ScrollViewer side;
		readonly Grid stage = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
		readonly FlowReader reader = new FlowReader();
		readonly DispatcherTimer rest = new DispatcherTimer { Interval = Rest };
		readonly List<Step> undo = new List<Step>(), redo = new List<Step>();
		/// <summary>마지막으로 기록한 본문</summary>
		string last = "";
		string cache, source = "", written = "";
		bool busy, recording, queued;
		int arranged;

		/// <summary>내용이 바뀌었다</summary>
		public event Action Changed;
		/// <summary>커서를 옮겼다</summary>
		public event Action Moved;
		/// <summary>파일을 놓거나 붙여 넣었다</summary>
		public event Action<string[]> Dropped;
		/// <summary>화면 캡처를 붙여 넣었다</summary>
		public event Action<System.Windows.Media.Imaging.BitmapSource> Pictured;
		/// <summary>빈 본문에서 / 를 눌렀다</summary>
		public event Action Slashed;
		/// <summary>링크를 눌렀다</summary>
		public event Action<string> Linked;
		/// <summary>되돌릴 수 있는 일을 알린다</summary>
		public Action<string> Say = text => { };
		public Action<string> Warn = text => { };
		public List<Cursor> Cursors = new List<Cursor>();
		/// <summary>테스트에서 복사한 것. 사용자의 클립보드를 건드리지 않는다</summary>
		internal IDataObject Copied;

		public Editor(Func<string, ImageSource> picture, Func<Node, UIElement> macro)
		{
			reader.Picture = picture;
			reader.Macro = macro;
			Box = new RichTextBox
			{
				BorderThickness = new Thickness(), Padding = new Thickness(), Background = Brushes.Transparent, FocusVisualStyle = null, IsUndoEnabled = false, IsDocumentEnabled = true, AcceptsTab = true, AllowDrop = true,
				VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, CaretBrush = Theme.Accent, SelectionBrush = Theme.SoftLine
			};
			AutomationProperties.SetName(Box, "본문");
			Box.Document = new FlowDocument { PagePadding = new Thickness(5, 0, 5, 0), FontFamily = Theme.Font, FontSize = 16, LineHeight = 28, Foreground = Theme.Text, TextAlignment = TextAlignment.Left };
			marks = new Marks(this);
			hint.Margin = new Thickness(5, 8, 0, 0);
			hint.IsHitTestVisible = false;
			hint.HorizontalAlignment = HorizontalAlignment.Left;
			hint.VerticalAlignment = VerticalAlignment.Top;
			foreach (UIElement part in new UIElement[] { hint, Box, marks, Over }) stage.Children.Add(part);
			side = new ScrollViewer { Content = stage, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
			Kit.PassWheel(side, up => false);
			Children.Add(side);
			Tables = new TableTools(this);

			rest.Tick += (s, e) => Commit();
			SizeChanged += (s, e) => { if (e.WidthChanged) { Arrange(); Refresh(); } };
			side.ScrollChanged += (s, e) => Refresh();
			Box.SizeChanged += (s, e) => Refresh();
			Box.TextChanged += (s, e) => { if (!busy) Touched(); };
			Box.SelectionChanged += (s, e) => { if (!busy) Select(); };
			Box.PreviewKeyDown += (s, e) => { if (e.ImeProcessedKey == Key.None || e.Key != Key.ImeProcessed) e.Handled = Press(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers); };
			Box.PreviewTextInput += (s, e) => e.Handled = Type(e.Text);
			TextCompositionManager.AddPreviewTextInputStartHandler(Box, (s, e) => { Tables.Type(); Composing = true; });
			TextCompositionManager.AddPreviewTextInputHandler(Box, (s, e) => Composing = false);
			Box.LostKeyboardFocus += (s, e) => Composing = false;
			CommandManager.AddPreviewExecutedHandler(Box, OnCommand);
			CommandManager.AddPreviewCanExecuteHandler(Box, (s, e) =>
			{
				if (e.Command != ApplicationCommands.Paste && e.Command != ApplicationCommands.Copy && e.Command != ApplicationCommands.Cut) return;
				e.CanExecute = e.Command == ApplicationCommands.Copy || !ReadOnly;
				e.Handled = true;
			});
			Box.PreviewDragOver += OnDrag;
			Box.PreviewDrop += OnDrag;
			Box.PreviewMouseLeftButtonDown += (s, e) =>
			{
				var item = CheckAt(e.GetPosition(Box));
				if (item == null) return;
				e.Handled = true;
				Check(item);
			};
			Box.AddHandler(Hyperlink.ClickEvent, new RoutedEventHandler((s, e) =>
			{
				var link = e.OriginalSource as Hyperlink;
				if (link != null && link.Tag is Mark && Linked != null) Linked(Mark.Of(link).Shape["href"]);
			}));
			Load("");
		}

		public string Hint { set { hint.Text = value; } }

		public bool ReadOnly
		{
			get { return Box.IsReadOnly; }
			set
			{
				Box.IsReadOnly = value;
				Refresh();
			}
		}

		/// <summary>한글을 조합하는 중인지</summary>
		public bool Composing { get; private set; }

		BlockCollection Blocks { get { return Box.Document.Blocks; } }

		// ---- 읽기와 쓰기 ----

		/// <summary>저장할 HTML. 고치지 않았으면 읽은 그대로다</summary>
		public string Html
		{
			get
			{
				if (cache != null) return cache;
				string text = new FlowWriter().Write(Blocks, "top");
				return cache = text == written ? source : Flow.IsBlank(text) ? "" : text;
			}
		}

		public bool Blank { get { return Blocks.Count < 4 && Blocks.All(b => b is Paragraph && Place.Text((Paragraph)b).Trim() == ""); } }

		public void Load(string html)
		{
			busy = true;
			Blocks.Clear();
			Blocks.AddRange(reader.Read(html));
			busy = false;
			Ground();
			written = new FlowWriter().Write(Blocks, "top");
			source = html;
			last = html;
			undo.Clear();
			redo.Clear();
			Tables.End();
			Settle();
		}

		/// <summary>커서를 둘 문단이 늘 있게 한다</summary>
		void Ground()
		{
			busy = true;
			foreach (var ghost in Blocks.Where(b => FlowWriter.IsGhost(b) && b != Blocks.LastBlock).ToList()) Blocks.Remove(ghost);
			if (Blocks.Count == 0 || !(Blocks.LastBlock is Paragraph))
			{
				var paragraph = new Paragraph { Tag = new Mark("p") { Ghost = Blocks.Count > 0 } };
				FlowReader.Dress(paragraph, "top");
				Blocks.Add(paragraph);
			}
			busy = false;
		}

		/// <summary>모양을 다시 맞춘다</summary>
		void Settle(bool typed = false)
		{
			cache = null;
			if (Blocks.Count != arranged || recording || !typed) Arrange();
			hint.Visibility = !ReadOnly && Blank ? Visibility.Visible : Visibility.Collapsed;
			Refresh();
		}

		void Touched()
		{
			Tidy();
			if (Blocks.Count == 0 || !(Blocks.LastBlock is Paragraph)) Ground();
			Settle(true);
			rest.Stop();
			if (!recording) rest.Start();
			if (Changed != null) Changed();
		}

		/// <summary>문단을 합칠 때 WPF 가 글자에 옮겨 적는 크기와 색을 지운다. 저장되지 않는 모양이다</summary>
		void Tidy()
		{
			var paragraph = Box.CaretPosition.Paragraph;
			if (paragraph == null || Composing) return;
			busy = true;
			foreach (var run in Place.Leaves(paragraph).OfType<Run>())
			{
				run.ClearValue(TextElement.FontSizeProperty);
				run.ClearValue(TextElement.ForegroundProperty);
				if (run.FontFamily.Source != Theme.Mono.Source || Mark.Of(paragraph) != null && Mark.Of(paragraph).Name == "pre")
				{
					run.ClearValue(TextElement.FontFamilyProperty);
					run.ClearValue(TextElement.BackgroundProperty);
				}
				if (run.FontWeight.ToOpenTypeWeight() < 700) run.ClearValue(TextElement.FontWeightProperty);
			}
			busy = false;
		}

		// ---- 다른 사람의 변경 ----

		/// <summary>커서 자리를 표시한 본문. 병합을 거쳐도 표시가 글과 함께 움직인다</summary>
		public string Marked()
		{
			if (Html == "") return "";
			return new FlowWriter().Point(Box.Selection.Start, Merge.From).Point(Box.Selection.End, Merge.To).Write(Blocks, "top");
		}

		class Plan
		{
			public List<Block> Old;
			public List<string> Next;
			public Dictionary<int, Block> Keep;
			public HashSet<Block> Stay;
		}

		Plan Compare(string html)
		{
			var plan = new Plan { Old = Blocks.Where(b => !FlowWriter.IsGhost(b)).ToList(), Next = Flow.Units(html).Select(u => u.Html).Where(t => Merge.Unmark(t) != "").ToList() };
			var writer = new FlowWriter();
			plan.Keep = Merge.Pairs(plan.Old.Select(writer.Unit).ToList(), plan.Next.Select(Merge.Unmark).ToList()).ToDictionary(p => p.Value, p => plan.Old[p.Key]);
			plan.Stay = new HashSet<Block>(plan.Keep.Values);
			return plan;
		}

		/// <summary>지금 갈아 끼우면 입력이 끊기는지: 조합 중인 문단, 끌고 있는 표</summary>
		public bool Held(string html)
		{
			return Tables.Busy || Composing && !Compare(html).Stay.Contains(Top(Box.CaretPosition));
		}

		/// <summary>다른 사람의 변경을 합친 본문. 실행 취소가 그 변경까지 되돌리지 않게 한다</summary>
		public void Accept(string marked)
		{
			Commit();
			string before = last;
			var hold = Tables.Hold();
			Replace(marked);
			hold();
			string after = last = Html;
			if (before == after) return;
			Func<string, string> move = html => html == before ? after : Merge.Contents(before, html, after);
			foreach (var steps in new[] { undo, redo })
			{
				if (steps.Count > 20) steps.RemoveRange(0, steps.Count - 20);
				foreach (var step in steps)
				{
					step.Before = move(step.Before);
					step.After = move(step.After);
				}
			}
		}

		/// <summary>바뀐 문단만 갈아 끼운다. 그대로인 문단은 요소를 유지해 커서와 한글 조합이 끊기지 않는다. 표시가 없으면 바뀐 자리에 커서를 둔다</summary>
		void Replace(string html)
		{
			var plan = Compare(html);
			TextPointer start = Box.Selection.Start, end = Box.Selection.End;
			Block startTop = Top(start), endTop = Top(end);
			bool startStays = plan.Stay.Contains(startTop), endStays = plan.Stay.Contains(endTop);
			// 표 아래의 빈 줄은 본문에 없어 비교에서 빠진다. 그 줄이 남아 있으면 커서도 그대로 둔다
			bool startGhost = FlowWriter.IsGhost(startTop), endGhost = FlowWriter.IsGhost(endTop);
			var gone = string.Join("\n", plan.Old.Where(b => !plan.Stay.Contains(b)).Select(Place.Text));
			var added = new List<Block>();
			TextPointer from = null, to = null;
			busy = true;
			foreach (var block in plan.Old.Where(b => !plan.Stay.Contains(b))) Blocks.Remove(block);
			Block before = null;
			for (int i = 0; i < plan.Next.Count; i++)
			{
				Block block;
				if (plan.Keep.TryGetValue(i, out block)) { before = block; continue; }
				string plain = Merge.Unmark(plan.Next[i]);
				var unit = Flow.Units(plain).FirstOrDefault();
				if (unit == null) continue;
				block = reader.Read(unit);
				if (before != null) Blocks.InsertAfter(before, block);
				else if (Blocks.FirstBlock != null) Blocks.InsertBefore(Blocks.FirstBlock, block);
				else Blocks.Add(block);
				before = block;
				added.Add(block);
				if (plain != plan.Next[i])
				{
					from = Find(plan.Next[i], block, Merge.From, Merge.To) ?? from;
					to = Find(plan.Next[i], block, Merge.To, Merge.From) ?? to;
				}
			}
			busy = false;
			Ground();
			if (from == null && (startStays || startGhost && startTop.Parent != null)) from = start;
			if (to == null && (endStays || endGhost && endTop.Parent != null)) to = end;
			if (from == null && to == null) from = to = Difference(gone, added) ?? Blocks.LastBlock.ContentEnd;
			busy = true;
			Box.Selection.Select(from ?? to, to ?? from);
			busy = false;
			Settle();
		}

		/// <summary>표시가 있던 자리를 표시 없이 읽은 문단에서 찾는다</summary>
		static TextPointer Find(string marked, Block block, char sign, char other)
		{
			var probe = Flow.Units(marked).Select(new FlowReader().Read).SelectMany(Place.Paragraphs).Select(Place.Text).ToList();
			int at = probe.FindIndex(t => t.IndexOf(sign) >= 0);
			if (at < 0) return null;
			var paragraphs = Place.Paragraphs(block).ToList();
			if (paragraphs.Count == 0) return null;
			string text = probe[at].Substring(0, probe[at].IndexOf(sign)).Replace(other.ToString(), "");
			return Place.At(paragraphs[Math.Min(at, paragraphs.Count - 1)], text.Length);
		}

		/// <summary>지운 글과 넣은 글이 마지막으로 다른 자리</summary>
		static TextPointer Difference(string gone, List<Block> added)
		{
			string text = string.Join("\n", added.Select(Place.Text));
			int same = 0;
			while (same < text.Length && same < gone.Length && text[text.Length - 1 - same] == gone[gone.Length - 1 - same]) same++;
			int left = text.Length - same;
			foreach (var paragraph in added.SelectMany(Place.Paragraphs))
			{
				int length = Place.Length(paragraph);
				if (left <= length) return Place.At(paragraph, left);
				left -= length + 1;
			}
			return null;
		}

		// ---- 실행 취소 ----

		/// <summary>지금까지 쓴 것을 한 단계로 남긴다</summary>
		public void Commit()
		{
			rest.Stop();
			string now = Html;
			if (now == last) return;
			undo.Add(new Step { Before = last, After = now });
			if (undo.Count > MaxSteps) undo.RemoveAt(0);
			redo.Clear();
			last = now;
		}

		/// <summary>한 번에 되돌릴 작업</summary>
		public void Record(Action job)
		{
			if (ReadOnly) return;
			if (recording) { job(); return; }
			Commit();
			recording = true;
			Box.BeginChange();
			try { job(); }
			finally
			{
				Box.EndChange();
				recording = false;
			}
			Ground();
			Settle();
			Commit();
			if (Changed != null) Changed();
		}

		public bool CanUndo { get { return undo.Count > 0 || Html != last; } }
		public bool CanRedo { get { return redo.Count > 0; } }

		public void Undo() { Travel(undo, redo, true); }

		public void Redo() { Travel(redo, undo, false); }

		void Travel(List<Step> from, List<Step> to, bool back)
		{
			if (ReadOnly) return;
			Commit();
			if (from.Count == 0) return;
			var step = from[from.Count - 1];
			from.RemoveAt(from.Count - 1);
			to.Add(step);
			Tables.End();
			Replace(back ? step.Before : step.After);
			last = Html;
			if (Changed != null) Changed();
			Show(Box.CaretPosition);
		}

		// ---- 커서 ----

		/// <summary>본문 바로 아래의 문단이나 표</summary>
		public Block Top(TextPointer at)
		{
			Block top = null;
			for (DependencyObject e = at == null ? null : at.Parent; e is TextElement; e = ((TextElement)e).Parent) if (e is Block) top = (Block)e;
			return top;
		}

		/// <summary>커서가 있는 문단이 몇 번째인지. 쓰는 중이 아니면 null</summary>
		public int? CaretBlock
		{
			get
			{
				if (ReadOnly || !Box.IsKeyboardFocused) return null;
				int at = Blocks.ToList().IndexOf(Top(Box.CaretPosition));
				return at < 0 ? (int?)null : at;
			}
		}

		public void Caret(TextPointer at)
		{
			at = at.GetInsertionPosition(LogicalDirection.Forward) ?? at;
			Box.Selection.Select(at, at);
		}

		/// <summary>자리가 보이게 스크롤한다</summary>
		public void Show(TextPointer at)
		{
			var rect = at.GetCharacterRect(LogicalDirection.Forward);
			if (rect.IsEmpty) return;
			rect.Inflate(20, 50);
			Box.BringIntoView(rect);
		}

		/// <summary>고른 글. 고른 것이 없으면 빈 글자</summary>
		public string Quote
		{
			get
			{
				if (Box.Selection.IsEmpty) return "";
				string html = new FlowWriter(Box.Selection.Start, Box.Selection.End).Write(Blocks, "top");
				return TableGrid.Text(DIMDesk.Html.Fragment(html)).Trim();
			}
		}

		/// <summary>고른 자리 다음에서 글을 찾아 고른다. 끝까지 없으면 처음부터 찾는다</summary>
		public bool Find(string word, bool backward = false)
		{
			if (word == "") return false;
			var paragraphs = Blocks.SelectMany(Place.Paragraphs).ToList();
			var hits = new List<KeyValuePair<Paragraph, int>>();
			foreach (var paragraph in paragraphs)
			{
				string text = Place.Text(paragraph);
				for (int i = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(word, i + word.Length, StringComparison.OrdinalIgnoreCase)) hits.Add(new KeyValuePair<Paragraph, int>(paragraph, i));
			}
			if (hits.Count == 0) return false;
			var start = Box.Selection.Start;
			Func<KeyValuePair<Paragraph, int>, int> side = h => Place.At(h.Key, h.Value).CompareTo(start);
			// 처음 찾을 때는 커서 자리의 글도 찾는다
			int at = backward ? hits.FindLastIndex(h => side(h) < 0) : hits.FindIndex(h => side(h) > 0 || side(h) == 0 && Box.Selection.IsEmpty);
			if (at < 0) at = backward ? hits.Count - 1 : 0;
			var from = Place.At(hits[at].Key, hits[at].Value);
			Box.Selection.Select(from, Place.At(hits[at].Key, hits[at].Value + word.Length));
			Show(from);
			return true;
		}

		void Select()
		{
			Tables.Follow();
			Refresh();
			if (Moved != null) Moved();
		}

		/// <summary>고른 문단들. 고른 셀이 있으면 그 안의 문단</summary>
		List<Paragraph> Selected()
		{
			if (Tables.Ranged) return Tables.Chosen().SelectMany(c => c.Blocks).SelectMany(Place.Paragraphs).ToList();
			TextPointer start = Box.Selection.Start, end = Box.Selection.End;
			if (start.Paragraph != null && start.Paragraph == end.Paragraph) return new List<Paragraph> { start.Paragraph };
			return Blocks.SelectMany(Place.Paragraphs).Where(p => p.ElementEnd.CompareTo(start) > 0 && p.ContentStart.CompareTo(end) < 0).ToList();
		}

		IEnumerable<TextRange> Ranges()
		{
			return Tables.Ranged ? Tables.Chosen().Select(c => new TextRange(c.ContentStart, c.ContentEnd)) : new TextRange[] { Box.Selection };
		}

		/// <summary>문단을 옮기는 동안 커서를 같은 글자에 둔다</summary>
		void Keep(Action job)
		{
			var spots = new[] { Box.Selection.Start, Box.Selection.End }.Where(p => p.Paragraph != null).Select(p => new { p.Paragraph, Offset = Place.Offset(p.Paragraph, p) }).ToList();
			job();
			if (spots.Count == 2) Box.Selection.Select(Place.At(spots[0].Paragraph, spots[0].Offset), Place.At(spots[1].Paragraph, spots[1].Offset));
		}

		static string PlaceOf(Block block) { return block.Parent is ListItem ? "li" : block.Parent is TableCell ? "td" : block.Parent is Section ? "in" : "top"; }

		static void Shape(Paragraph paragraph, string name)
		{
			string place = PlaceOf(paragraph);
			paragraph.Tag = new Mark(name == "p" && (place == "li" || place == "td") ? "" : name);
			FlowReader.Dress(paragraph, place);
		}

		// ---- 서식 ----

		/// <summary>p, h2, h3, pre</summary>
		public string BlockName
		{
			get
			{
				var paragraph = Box.CaretPosition.Paragraph;
				var mark = paragraph == null ? null : Mark.Of(paragraph);
				return mark == null || mark.Name != "h2" && mark.Name != "h3" && mark.Name != "pre" ? "p" : mark.Name;
			}
			set
			{
				Record(() => Keep(() =>
				{
					foreach (var paragraph in Selected())
					{
						Shape(paragraph, value);
						foreach (var line in Place.Leaves(paragraph).OfType<LineBreak>()) line.Tag = null;
					}
				}));
				Tidy();
			}
		}

		static bool Heavy(object weight) { return weight is FontWeight && ((FontWeight)weight).ToOpenTypeWeight() >= 700; }

		static bool Lined(object lines) { return lines is TextDecorationCollection && ((TextDecorationCollection)lines).Any(d => d.Location == TextDecorationLocation.Underline); }

		public bool IsBold { get { return Heavy(Box.Selection.GetPropertyValue(TextElement.FontWeightProperty)); } }
		public bool IsItalic { get { var style = Box.Selection.GetPropertyValue(TextElement.FontStyleProperty); return style is FontStyle && (FontStyle)style != FontStyles.Normal; } }
		public bool IsUnderlined { get { return Lined(Box.Selection.GetPropertyValue(Inline.TextDecorationsProperty)); } }

		void Apply(DependencyProperty property, object value)
		{
			if (ReadOnly) return;
			// 고른 글이 없으면 다음에 쓸 글자의 모양이라 본문은 그대로다
			if (Box.Selection.IsEmpty && !Tables.Ranged) { Box.Selection.ApplyPropertyValue(property, value); return; }
			Record(() => { foreach (var range in Ranges()) range.ApplyPropertyValue(property, value); });
		}

		public void Bold()
		{
			// 제목은 원래 조금 굵다
			var paragraph = Box.CaretPosition.Paragraph;
			Apply(TextElement.FontWeightProperty, !IsBold ? FontWeights.Bold : paragraph == null ? FontWeights.Normal : paragraph.FontWeight);
		}

		public void Italic() { Apply(TextElement.FontStyleProperty, IsItalic ? FontStyles.Normal : FontStyles.Italic); }

		public void Underline() { Apply(Inline.TextDecorationsProperty, IsUnderlined ? new TextDecorationCollection() : TextDecorations.Underline); }

		// ---- 목록 ----

		static bool IsCheck(List list) { return list != null && Mark.Of(list) != null && Mark.Of(list).Name == "ul" && Mark.Of(list).Shape.HasClass("check"); }

		static BlockCollection Around(Block block)
		{
			var parent = block.Parent;
			return parent is ListItem ? ((ListItem)parent).Blocks : parent is TableCell ? ((TableCell)parent).Blocks : parent is Section ? ((Section)parent).Blocks : ((FlowDocument)parent).Blocks;
		}

		/// <summary>name 은 ul 이나 ol</summary>
		public void ToggleList(string name)
		{
			var lists = Selected().Select(p => Place.Up<List>(p)).ToList();
			if (lists.Count == 0) return;
			if (lists.All(l => l != null && Mark.Of(l).Name == name)) Record(() => Keep(() => { foreach (var item in Selected().Select(p => Place.Up<ListItem>(p)).Distinct().ToList()) Unlist(item); }));
			else Record(() => Keep(() => MakeList(new Mark(name))));
		}

		public void ToggleCheck()
		{
			var lists = Selected().Select(p => Place.Up<List>(p)).ToList();
			if (lists.Count == 0) return;
			bool off = lists.All(IsCheck);
			Record(() => Keep(() => MakeList(off ? new Mark("ul") : new Mark(new Node("ul").Set("class", "check")))));
		}

		void MakeList(Mark mark)
		{
			foreach (var paragraph in Selected())
			{
				var list = Place.Up<List>(paragraph);
				if (list != null)
				{
					list.Tag = mark;
					FlowReader.Dress(list);
					if (IsCheck(list)) continue;
					foreach (var item in list.ListItems)
					{
						item.Tag = Mark.Of(item).With("data-done", null);
						FlowReader.Dress(item);
					}
					continue;
				}
				var around = Around(paragraph);
				var before = paragraph.PreviousBlock as List;
				if (before == null || Mark.Of(before).Shape.OuterHtml() != mark.Shape.OuterHtml())
				{
					before = new List { Tag = mark };
					FlowReader.Dress(before);
					around.InsertBefore(paragraph, before);
					FlowReader.Dress(before, PlaceOf(before));
				}
				around.Remove(paragraph);
				var next = new ListItem(paragraph) { Tag = new Mark("li") };
				before.ListItems.Add(next);
				var old = Mark.Of(paragraph);
				Shape(paragraph, old == null || old.Name == "" ? "p" : old.Name);
				// 문단 안의 줄바꿈 글자는 목록 항목에서 공백으로 읽힌다. br 로 써서 줄이 남게 한다
				foreach (var line in Place.Leaves(paragraph).OfType<LineBreak>()) line.Tag = null;
			}
		}

		/// <summary>목록에서 뺀다. 안쪽 목록이면 바깥 목록의 항목이 된다</summary>
		static void Unlist(ListItem item)
		{
			var list = item.List;
			var rest = list.ListItems.SkipWhile(i => i != item).Skip(1).ToList();
			var outer = list.Parent as ListItem;
			list.ListItems.Remove(item);
			List tail = null;
			if (rest.Count > 0)
			{
				tail = new List { Tag = list.Tag };
				FlowReader.Dress(tail);
				foreach (var next in rest)
				{
					list.ListItems.Remove(next);
					tail.ListItems.Add(next);
				}
			}
			if (outer != null)
			{
				outer.List.ListItems.InsertAfter(outer, item);
				if (tail != null) { item.Blocks.Add(tail); FlowReader.Dress(tail, "li"); }
			}
			else
			{
				var around = Around(list);
				Block at = list;
				foreach (var block in item.Blocks.ToList())
				{
					item.Blocks.Remove(block);
					around.InsertAfter(at, block);
					at = block;
					block.ClearValue(Paragraph.TextDecorationsProperty);
					if (block is Paragraph && Mark.Of(block).Name == "") Shape((Paragraph)block, "p");
					else FlowReader.Dress(block, PlaceOf(block));
				}
				if (tail != null) { around.InsertAfter(at, tail); FlowReader.Dress(tail, PlaceOf(tail)); }
			}
			if (list.ListItems.Count == 0) Around(list).Remove(list);
		}

		/// <summary>커서가 있는 할 일. 없으면 null</summary>
		public ListItem CaretCheck
		{
			get
			{
				var item = Place.Around<ListItem>(Box.CaretPosition);
				return item != null && IsCheck(item.List) ? item : null;
			}
		}

		/// <summary>할 일의 완료를 바꾼다</summary>
		public void Check(ListItem item)
		{
			Record(() =>
			{
				var mark = Mark.Of(item);
				item.Tag = mark.With("data-done", mark.Shape["data-done"] == "1" ? "0" : "1");
				FlowReader.Dress(item);
			});
		}

		/// <summary>할 일 끝에 담당자와 기한을 적는다. 이미 적은 것은 바꾼다. names 는 지울 이름</summary>
		public void Assign(ListItem item, IEnumerable<string> names, string person, string due)
		{
			if (item.Parent == null) return;
			Record(() =>
			{
				var paragraph = item.Blocks.OfType<Paragraph>().FirstOrDefault();
				if (paragraph == null) return;
				foreach (var run in Place.Leaves(paragraph).OfType<Run>())
				{
					string text = names.OrderByDescending(n => n.Length).Aggregate(run.Text, (t, n) => t.Replace("@" + n, ""));
					text = Regex.Replace(text, @"\b[0-9]{4}-[0-9]{2}-[0-9]{2}\b", "");
					if (text != run.Text) run.Text = text.TrimEnd();
				}
				string extra = string.Join(" ", new[] { person == "" ? "" : "@" + person, due }.Where(s => s != ""));
				if (extra != "") paragraph.Inlines.Add(new Run(" " + extra));
			});
		}

		/// <summary>보이는 할 일과 네모의 자리</summary>
		public IEnumerable<KeyValuePair<ListItem, Rect>> CheckBoxes()
		{
			foreach (var block in Seen())
			{
				foreach (var item in Items(block).Where(i => IsCheck(i.List)))
				{
					var rect = item.ContentStart.GetCharacterRect(LogicalDirection.Forward);
					if (!rect.IsEmpty) yield return new KeyValuePair<ListItem, Rect>(item, new Rect(rect.X - 24, rect.Y + (rect.Height - 16) / 2, 16, 16));
				}
			}
		}

		static IEnumerable<ListItem> Items(Block block)
		{
			var list = block as List;
			if (list != null) return list.ListItems.SelectMany(i => new[] { i }.Concat(i.Blocks.SelectMany(Items)));
			if (block is Section) return ((Section)block).Blocks.SelectMany(Items);
			if (block is Table) return ((Table)block).RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells).SelectMany(c => c.Blocks).SelectMany(Items);
			return new ListItem[0];
		}

		ListItem CheckAt(Point at)
		{
			if (ReadOnly) return null;
			return CheckBoxes().Where(b => at.X >= b.Value.Left - 4 && at.X <= b.Value.Right + 4 && at.Y >= b.Value.Top - 4 && at.Y <= b.Value.Bottom + 4).Select(b => b.Key).FirstOrDefault();
		}

		// ---- 넣기 ----

		/// <summary>커서가 있는 링크의 주소. 없으면 빈 글자</summary>
		public string Link
		{
			get
			{
				var link = Place.Around<Hyperlink>(Box.CaretPosition) ?? Place.Around<Hyperlink>(Box.Selection.Start);
				return link == null ? "" : Mark.Of(link).Shape["href"];
			}
		}

		/// <summary>고른 글을 링크로 만든다. 고른 것이 없으면 title 을 넣는다</summary>
		public void SetLink(string url, string title)
		{
			var shape = new Mark(new Node("a").Set("href", url));
			Func<Hyperlink, Hyperlink> dress = link =>
			{
				link.Tag = shape;
				link.Foreground = Theme.Accent;
				link.ToolTip = url;
				return link;
			};
			Record(() =>
			{
				var around = Place.Around<Hyperlink>(Box.CaretPosition);
				if (Box.Selection.IsEmpty && around != null) { dress(around); return; }
				if (Box.Selection.IsEmpty)
				{
					var space = new Run("\u00a0", Box.CaretPosition);
					dress(new Hyperlink(new Run(title), space.ElementStart));
					Caret(space.ContentEnd);
					return;
				}
				TextPointer start = Box.Selection.Start, end = Box.Selection.End;
				foreach (var paragraph in Selected())
				{
					foreach (var old in paragraph.Inlines.OfType<Hyperlink>().Where(h => h.ElementEnd.CompareTo(start) > 0 && h.ElementStart.CompareTo(end) < 0).ToList())
					{
						foreach (var inline in old.Inlines.ToList())
						{
							old.Inlines.Remove(inline);
							paragraph.Inlines.InsertBefore(old, inline);
						}
						paragraph.Inlines.Remove(old);
					}
					var from = start.CompareTo(paragraph.ContentStart) > 0 ? start : paragraph.ContentStart;
					var to = end.CompareTo(paragraph.ContentEnd) < 0 ? end : paragraph.ContentEnd;
					if (from.CompareTo(to) < 0) dress(new Hyperlink(from, to));
				}
			});
		}

		/// <summary>고른 글을 지우지 않도록 뒤에 넣는다</summary>
		public void InsertImage(string id, string name)
		{
			Record(() =>
			{
				var made = reader.Image(new Node("img").Set("src", "/api/files/" + id).Set("alt", name));
				var child = made.Child;
				made.Child = null;
				var image = new InlineUIContainer(child, Box.Selection.End.GetInsertionPosition(LogicalDirection.Backward)) { Tag = made.Tag, BaselineAlignment = BaselineAlignment.Bottom };
				Caret(image.ElementEnd);
			});
		}

		public void InsertMacro(string kind, string page)
		{
			var node = new Node("div").Set("data-macro", kind);
			if (page != null) node["data-page"] = page;
			Insert(node.OuterHtml() + "<p><br></p>", true);
		}

		/// <summary>커서가 있는 문단 아래에 넣는다. 빈 문단이면 그 자리에 넣는다. atCaret 이 거짓이면 본문 끝에 넣는다. 넣은 문단을 돌려준다</summary>
		public List<Block> Insert(string html, bool atCaret)
		{
			var added = reader.Read(html);
			if (added.Count == 0) return added;
			Record(() =>
			{
				var at = atCaret ? Top(Box.CaretPosition) ?? Blocks.LastBlock : Blocks.LastBlock;
				var after = at;
				foreach (var block in added)
				{
					Blocks.InsertAfter(after, block);
					after = block;
				}
				if (at is Paragraph && Place.Length((Paragraph)at) == 0) Blocks.Remove(at);
				Ground();
				Arrange();
				var caret = Place.Paragraphs(added.Last()).LastOrDefault() ?? added.Last().NextBlock as Paragraph;
				if (caret != null) Caret(caret.ContentEnd);
			});
			Box.UpdateLayout();
			Show(added[0].ContentStart);
			return added;
		}

		/// <summary>고친 표로 바꾸고 새 표를 돌려준다</summary>
		public Table Swap(Table old, Node node)
		{
			var mark = Mark.Of(old);
			var next = old.Parent is FlowDocument ? (Table)reader.Read(new Unit { Before = mark.Before, After = mark.After, Nodes = { node } }) : reader.Table(node);
			var around = Around(old);
			around.InsertBefore(old, next);
			around.Remove(old);
			if (!(next.Parent is FlowDocument)) FlowReader.Dress(next, PlaceOf(next));
			Arrange();
			return next;
		}

		public void Erase(Table table)
		{
			var next = table.NextBlock ?? table.PreviousBlock;
			var around = Around(table);
			around.Remove(table);
			if (around.Count == 0)
			{
				var paragraph = new Paragraph();
				around.Add(paragraph);
				Shape(paragraph, "p");
				next = paragraph;
			}
			Caret(next.ContentStart);
		}

		public string Source(Table table) { return new FlowWriter().Write(table, PlaceOf(table)); }

		// ---- 키보드 ----

		/// <summary>글자를 쓰기 직전. 처리했으면 참</summary>
		public bool Type(string text)
		{
			if (ReadOnly) return false;
			if (text == "/" && Blank && Slashed != null)
			{
				Slashed();
				return true;
			}
			Tables.Type();
			return false;
		}

		/// <summary>처리했으면 참. 거짓이면 RichTextBox 의 기본 동작을 한다</summary>
		public bool Press(Key key, ModifierKeys mods)
		{
			bool ctrl = mods.HasFlag(ModifierKeys.Control) && !mods.HasFlag(ModifierKeys.Alt), shift = mods.HasFlag(ModifierKeys.Shift);
			if (ctrl && (key == Key.Z || key == Key.Y))
			{
				if (key == Key.Y || shift) Redo();
				else Undo();
				return true;
			}
			if (Tables.Press(key, mods)) return true;
			if (ReadOnly) return false;
			if (mods == ModifierKeys.Control && (key == Key.B || key == Key.I || key == Key.U))
			{
				if (key == Key.B) Bold();
				else if (key == Key.I) Italic();
				else Underline();
				return true;
			}
			if (key == Key.Enter && !ctrl) { Enter(shift); return true; }
			if (key == Key.Back && mods == ModifierKeys.None) return Unwrap();
			// 본문에 탭 글자를 넣지 않는다. 코드에서는 넣는다
			if (key == Key.Tab && BlockName != "pre")
			{
				if (Box.IsKeyboardFocused) Box.MoveFocus(new TraversalRequest(shift ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
				return true;
			}
			return false;
		}

		/// <summary>목록 항목의 맨 앞에서 지우면 목록에서 뺀다</summary>
		bool Unwrap()
		{
			var at = Box.CaretPosition;
			var item = Place.Around<ListItem>(at);
			if (!Box.Selection.IsEmpty || item == null || at.Paragraph != item.Blocks.FirstBlock || Place.Offset(at.Paragraph, at) > 0) return false;
			Record(() => Keep(() => Unlist(item)));
			return true;
		}

		void Enter(bool shift)
		{
			Record(() =>
			{
				if (!Box.Selection.IsEmpty) Box.Selection.Text = "";
				var paragraph = Box.CaretPosition.Paragraph;
				if (paragraph == null) return;
				var mark = Mark.Of(paragraph) ?? new Mark("");
				var item = Place.Around<ListItem>(Box.CaretPosition);
				// 코드에서는 줄만 바꾸고, Shift+Enter 로 빠져나온다
				if (mark.Name == "pre" && shift)
				{
					var next = new Paragraph();
					Around(paragraph).InsertAfter(paragraph, next);
					Shape(next, "p");
					Caret(next.ContentStart);
					return;
				}
				if (mark.Name == "pre" || shift)
				{
					Box.CaretPosition = Box.CaretPosition.InsertLineBreak();
					return;
				}
				if (item != null && item.Blocks.FirstBlock == paragraph && item.Blocks.Count == 1 && Place.Length(paragraph) == 0) { Keep(() => Unlist(item)); return; }
				if (mark.Ghost) Shape(paragraph, "p");
				Box.CaretPosition = Box.CaretPosition.InsertParagraphBreak();
				var made = Box.CaretPosition.Paragraph;
				bool end = Place.Length(made) == 0;
				// 제목 뒤는 본문이다
				if (end && mark.Name.StartsWith("h") || mark.Name == "" && PlaceOf(made) == "top") Shape(made, "p");
				var added = Place.Around<ListItem>(Box.CaretPosition);
				if (added == null || !IsCheck(added.List) || !end) return;
				added.Tag = Mark.Of(added).With("data-done", null);
				FlowReader.Dress(added);
			});
			Show(Box.CaretPosition);
		}

		// ---- 복사와 붙여넣기 ----

		void OnCommand(object sender, ExecutedRoutedEventArgs e)
		{
			var command = e.Command;
			e.Handled = true;
			if (command == ApplicationCommands.Copy) Copy();
			else if (command == ApplicationCommands.Cut) Cut();
			else if (command == ApplicationCommands.Paste) PasteBoard();
			else if (command == ApplicationCommands.Undo) Undo();
			else if (command == ApplicationCommands.Redo) Redo();
			else if (command == EditingCommands.ToggleBold) Bold();
			else if (command == EditingCommands.ToggleItalic) Italic();
			else if (command == EditingCommands.ToggleUnderline) Underline();
			else if (command == EditingCommands.Delete || command == EditingCommands.Backspace) e.Handled = Tables.Press(Key.Delete, ModifierKeys.None);
			else e.Handled = Blocked.Contains(command);
		}

		public void Copy()
		{
			var data = Tables.Copy();
			if (data == null)
			{
				if (Box.Selection.IsEmpty) return;
				string html = new FlowWriter(Box.Selection.Start, Box.Selection.End).Write(Blocks, "top");
				data = Clips.Make(TableGrid.Text(DIMDesk.Html.Fragment(html)).Replace("\n", "\r\n"), html);
			}
			Copied = data;
			if (Dialogs.Quiet) return;
			try { Clipboard.SetDataObject(data, true); }
			// 다른 프로그램이 클립보드를 잡고 있다
			catch (System.Runtime.InteropServices.COMException) { Warn("클립보드를 다른 프로그램이 쓰고 있습니다. 다시 하세요."); }
		}

		public void Cut()
		{
			Copy();
			if (ReadOnly || Tables.Press(Key.Delete, ModifierKeys.None)) return;
			Record(() => Box.Selection.Text = "");
		}

		void PasteBoard()
		{
			IDataObject data = Copied;
			if (!Dialogs.Quiet)
			{
				try { data = Clipboard.GetDataObject(); }
				catch (System.Runtime.InteropServices.COMException) { Warn("클립보드를 다른 프로그램이 쓰고 있습니다. 다시 하세요."); return; }
			}
			if (data != null) Paste(data);
		}

		public void Paste(IDataObject data)
		{
			if (ReadOnly) return;
			string text = Clips.Text(data), html = Clips.Html(data);
			var files = data.GetData(DataFormats.FileDrop) as string[];
			if (files != null && files.Length > 0)
			{
				if (Dropped != null) Dropped(files);
				return;
			}
			// 엑셀 등은 글자와 함께 미리보기 그림도 복사하므로 글자가 있으면 글자를 붙인다
			if (text == "" && html == "")
			{
				var picture = data.GetData(DataFormats.Bitmap, true) as System.Windows.Media.Imaging.BitmapSource;
				if (picture != null && Pictured != null) Pictured(picture);
				return;
			}
			if (BlockName != "pre" && Tables.Paste(html, text)) return;
			var lines = Rows(text);
			// 문단은 본문을 건드리기 전에 만든다. 그동안 얼마나 했는지 보여 줄 수 있다
			bool many = lines.Length > ManyLines && Progress != null && Plain(Box.CaretPosition.Paragraph);
			List<Block> middle = null;
			try
			{
				if (many)
				{
					Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
					middle = Build(lines, true);
					Progress("붙여넣는 중 " + lines.Length + "줄 마무리", 1);
				}
				Record(() => InsertText(text, middle));
			}
			finally
			{
				if (many)
				{
					Mouse.OverrideCursor = null;
					Progress(null, 0);
				}
			}
			if (many && Say != null) Say(lines.Length + "줄을 붙여넣었습니다.");
			Show(Box.CaretPosition);
		}

		/// <summary>이보다 많은 줄을 붙여넣으면 진행 상황을 보인다</summary>
		const int ManyLines = 300;
		/// <summary>오래 걸리는 일의 안내와 한 정도(0~1). 끝나면 글자가 null 이다. 문서 화면이 넣는다</summary>
		public Action<string, double> Progress;

		static string[] Rows(string text) { return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'); }

		/// <summary>본문 바로 아래의 보통 문단인지</summary>
		static bool Plain(Paragraph paragraph)
		{
			var mark = paragraph == null ? null : Mark.Of(paragraph);
			return paragraph != null && paragraph.Parent is FlowDocument && mark != null && (mark.Name == "p" || mark.Name == "");
		}

		/// <summary>첫 줄과 끝 줄 사이의 줄을 문단으로 만든다</summary>
		List<Block> Build(string[] lines, bool tell)
		{
			const int step = 200;
			var blocks = new List<Block>();
			for (int from = 1; from < lines.Length - 1; from += step)
			{
				if (tell) Progress("붙여넣는 중 " + from + " / " + lines.Length + "줄", (double)from / lines.Length);
				var html = new StringBuilder();
				for (int i = from; i < Math.Min(from + step, lines.Length - 1); i++) html.Append("<p>").Append(lines[i] == "" ? "<br>" : Html_(lines[i])).Append("</p>");
				blocks.AddRange(reader.Read(html.ToString()));
			}
			return blocks;
		}

		void InsertText(string text, List<Block> middle = null)
		{
			string url = text.Trim();
			// 주소만 붙여 넣으면 링크로 만든다
			if (Regex.IsMatch(url, @"^https?://\S+\z", RegexOptions.IgnoreCase) && BlockName != "pre") { SetLink(url, url); return; }
			if (!Box.Selection.IsEmpty) Box.Selection.Text = "";
			var lines = Rows(text);
			if (lines.Length > 3 && InsertLines(lines, middle)) return;
			for (int i = 0; i < lines.Length; i++)
			{
				if (i > 0) Enter(false);
				if (lines[i] == "") continue;
				Box.Selection.Text = lines[i];
				Box.CaretPosition = Box.Selection.End;
			}
		}

		/// <summary>
		/// 여러 줄을 한 번에 넣는다. 한 줄씩 Enter 로 넣으면 수백 줄에서 몇 초씩 멈춘다.
		/// 첫 줄과 끝 줄은 커서 자리의 글에 잇고, 사이의 줄은 문단으로 만들어 끼운다. 본문 바로 아래의 보통 문단에서만 하고, 아니면 false
		/// </summary>
		bool InsertLines(string[] lines, List<Block> middle)
		{
			var start = Box.CaretPosition.Paragraph;
			if (!Plain(start)) return false;
			if (lines[0] != "")
			{
				Box.Selection.Text = lines[0];
				Box.CaretPosition = Box.Selection.End;
			}
			Enter(false);
			var tail = Box.CaretPosition.Paragraph;
			if (tail == null || tail == start || !(tail.Parent is FlowDocument)) return true;
			foreach (var block in middle ?? Build(lines, false)) Blocks.InsertBefore(tail, block);
			Caret(tail.ContentStart);
			string last = lines[lines.Length - 1];
			if (last != "")
			{
				Box.Selection.Text = last;
				Box.CaretPosition = Box.Selection.End;
			}
			return true;
		}

		/// <summary>글자를 본문 HTML 로. 이어진 공백과 줄 끝의 공백이 사라지지 않게 한다</summary>
		static string Html_(string line)
		{
			var text = new StringBuilder();
			for (int i = 0; i < line.Length; i++)
			{
				char c = line[i];
				bool edge = i == 0 || i == line.Length - 1 || line[i - 1] == ' ';
				if (c == '\t') text.Append("&nbsp;&nbsp;&nbsp;&nbsp;");
				else if (c == ' ' && edge) text.Append("&nbsp;");
				else if (c == '&') text.Append("&amp;");
				else if (c == '<') text.Append("&lt;");
				else if (c == '>') text.Append("&gt;");
				else if (c >= ' ') text.Append(c);
			}
			return text.ToString();
		}

		/// <summary>파일만 받는다. 글을 끌어 옮기면 저장하지 않는 모양이 섞이므로 막는다</summary>
		void OnDrag(object sender, DragEventArgs e)
		{
			e.Handled = true;
			var files = ReadOnly ? null : e.Data.GetData(DataFormats.FileDrop) as string[];
			e.Effects = files == null ? DragDropEffects.None : DragDropEffects.Copy;
			if (files != null && e.RoutedEvent == PreviewDropEvent && Dropped != null) Dropped(files);
		}

		// ---- 화면 ----

		/// <summary>표의 열 너비를 정한다. 표가 본문보다 넓으면 옆으로 넘긴다</summary>
		void Arrange()
		{
			arranged = Blocks.Count;
			double inner = Math.Max(300, ActualWidth) - 10, wide = inner;
			busy = true;
			foreach (var table in Blocks.OfType<Table>())
			{
				var widths = Columns(table, inner);
				Fit(table, widths);
				wide = Math.Max(wide, widths.Sum() + 1);
			}
			foreach (var block in Blocks)
			{
				if (!(block is Table) && block.Margin.Right != wide - inner) block.Margin = new Thickness(block.Margin.Left, block.Margin.Top, wide - inner, block.Margin.Bottom);
				if (!(block is Table)) Inside(block, inner);
			}
			busy = false;
			stage.Width = wide + 10;
		}

		static void Fit(Table table, double[] widths)
		{
			for (int i = 0; i < widths.Length && i < table.Columns.Count; i++)
			{
				var width = new GridLength(widths[i]);
				if (table.Columns[i].Width != width) table.Columns[i].Width = width;
			}
			foreach (var row in table.RowGroups.SelectMany(g => g.Rows))
			{
				int at = 0;
				foreach (var cell in row.Cells)
				{
					// 위에서 내려온 병합 셀 때문에 열이 어긋나도 그림이 조금 작아질 뿐이다
					double width = widths.Skip(at).Take(cell.ColumnSpan).DefaultIfEmpty(100).Sum() - CellMap.PadX * 2 - 2;
					at += cell.ColumnSpan;
					foreach (var block in cell.Blocks) Inside(block, Math.Max(20, width));
				}
			}
		}

		/// <summary>안쪽 표와 그림을 자리에 맞춘다</summary>
		static void Inside(Block block, double width)
		{
			var table = block as Table;
			if (table != null) { Fit(table, Columns(table, width)); return; }
			if (block is Section) foreach (var child in ((Section)block).Blocks) Inside(child, width);
			if (block is List) foreach (var child in ((List)block).ListItems.SelectMany(i => i.Blocks)) Inside(child, Math.Max(20, width - 28));
			if (!(block is Paragraph)) return;
			foreach (var picture in ((Paragraph)block).Inlines.OfType<InlineUIContainer>().Select(c => c.Child).OfType<FrameworkElement>()) picture.MaxWidth = width;
		}

		/// <summary>열마다의 너비. DIMPage 와 같이 열이 많으면 줄이지 않는다</summary>
		public static double[] Columns(Table table, double room)
		{
			int count = Math.Max(1, table.Columns.Count);
			var mark = Mark.Of(table);
			double fixedWidth;
			double total = double.TryParse(mark.Shape["width"], out fixedWidth) && fixedWidth > 0 ? fixedWidth : Math.Max(room - 1, count >= 19 ? 2400 : count >= 13 ? 1600 : count >= 9 ? 1080 : 0);
			var widths = mark.Columns == "" ? null : TableGrid.Widths(DIMDesk.Html.Fragment("<table>" + mark.Columns + "</table>").Children[0]);
			if (widths == null || widths.Count != count) widths = mark.Shape.HasClass("info") && count > 1 ? new[] { 31.0 }.Concat(Enumerable.Repeat(69.0 / (count - 1), count - 1)).ToList() : Enumerable.Repeat(1.0, count).ToList();
			return widths.Select(w => Math.Max(24, Math.Floor(w * total / widths.Sum()))).ToArray();
		}

		/// <summary>본문 바로 아래 문단들의 그림. 아직 그리지 않았으면 null</summary>
		List<Visual> Drawn()
		{
			Visual at = Box;
			while (at != null && at.GetType().Name != "FlowDocumentView")
			{
				Visual next = null;
				for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at) && next == null; i++)
				{
					var child = VisualTreeHelper.GetChild(at, i) as Visual;
					if (child is Border || child is ScrollViewer || child is Grid || child is ScrollContentPresenter || child is Decorator || child != null && child.GetType().Name == "FlowDocumentView") next = child;
				}
				at = next;
			}
			// 문서, 쪽, 단 세 겹 아래에 문단이 있다
			for (int i = 0; i < 4 && at != null; i++) at = VisualTreeHelper.GetChildrenCount(at) == 0 ? null : VisualTreeHelper.GetChild(at, 0) as Visual;
			return at == null || VisualTreeHelper.GetChildrenCount(at) != Blocks.Count ? null : Enumerable.Range(0, Blocks.Count).Select(i => (Visual)VisualTreeHelper.GetChild(at, i)).ToList();
		}

		Rect ToBox(Visual visual, Rect rect) { return rect.IsEmpty ? rect : visual.TransformToAncestor(Box).TransformBounds(rect); }

		/// <summary>본문 바로 아래 문단들의 자리</summary>
		public List<Rect> Places()
		{
			var drawn = Drawn();
			if (drawn == null) return null;
			return drawn.Zip(Blocks, (v, b) =>
			{
				var rect = ToBox(v, VisualTreeHelper.GetDescendantBounds(v));
				return rect.IsEmpty ? b.ContentStart.GetCharacterRect(LogicalDirection.Forward) : rect;
			}).ToList();
		}

		/// <summary>표마다 열과 행 경계의 자리</summary>
		public class Lines
		{
			public Table Table;
			public CellMap Map;
			public double[] Xs, Ys;

			public Rect Of(Area area) { return new Rect(new Point(Xs[area.Left], Ys[area.Top]), new Point(Xs[area.Right + 1], Ys[area.Bottom + 1])); }

			public Rect All { get { return new Rect(new Point(Xs[0], Ys[0]), new Point(Xs[Xs.Length - 1], Ys[Ys.Length - 1])); } }

			public CellMap.Spot At(Point point)
			{
				int y = Array.FindLastIndex(Ys, v => v <= point.Y), x = Array.FindLastIndex(Xs, v => v <= point.X);
				return Map.At(y, x);
			}
		}

		static IEnumerable<Table> TablesIn(Block block)
		{
			var table = block as Table;
			if (table != null) return new[] { table }.Concat(table.RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells).SelectMany(c => c.Blocks).SelectMany(TablesIn));
			if (block is List) return ((List)block).ListItems.SelectMany(i => i.Blocks).SelectMany(TablesIn);
			return block is Section ? ((Section)block).Blocks.SelectMany(TablesIn) : new Table[0];
		}

		static IEnumerable<Visual> Rowed(Visual visual)
		{
			bool rows = false;
			for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
			{
				var child = VisualTreeHelper.GetChild(visual, i) as Visual;
				if (child == null) continue;
				if (!rows && child.GetType().Name == "RowVisual")
				{
					rows = true;
					yield return visual;
				}
				foreach (var inner in Rowed(child)) yield return inner;
			}
		}

		/// <summary>보이는 표의 줄. 바깥 표가 안쪽 표보다 앞에 온다</summary>
		public List<Lines> Grids()
		{
			var result = new List<Lines>();
			var drawn = Drawn();
			if (drawn == null) return result;
			var seen = Seen();
			foreach (var pair in drawn.Zip(Blocks, (v, b) => new { Visual = v, Block = b }).Where(p => !(p.Block is Paragraph) && seen.Contains(p.Block)))
			{
				var tables = TablesIn(pair.Block).ToList();
				if (tables.Count == 0) continue;
				result.AddRange(Rowed(pair.Visual).Zip(tables, Measure).Where(l => l != null));
			}
			return result;
		}

		Lines Measure(Visual visual, Table table)
		{
			var map = new CellMap(table);
			var rows = Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(visual)).Select(i => (Visual)VisualTreeHelper.GetChild(visual, i)).Where(v => v.GetType().Name == "RowVisual").ToList();
			if (rows.Count != map.Height || map.Height == 0) return null;
			var all = VisualTreeHelper.GetContentBounds(visual);
			if (all.IsEmpty) return null;
			var place = visual.TransformToAncestor(Box);
			var ys = new double[map.Height + 1];
			for (int y = 0; y < map.Height; y++)
			{
				// 세로로 병합한 셀은 위에서 시작하므로 가장 아래에서 시작한 셀이 행의 위쪽이다
				double top = double.NegativeInfinity;
				for (int i = 0; i < VisualTreeHelper.GetChildrenCount(rows[y]); i++)
				{
					var cell = VisualTreeHelper.GetContentBounds((Visual)VisualTreeHelper.GetChild(rows[y], i));
					if (!cell.IsEmpty) top = Math.Max(top, cell.Top);
				}
				ys[y] = double.IsInfinity(top) ? y == 0 ? all.Top : ys[y - 1] : top;
			}
			ys[map.Height] = all.Bottom;
			var xs = new double[map.Width + 1];
			xs[0] = all.Left + 1;
			for (int x = 0; x < map.Width; x++) xs[x + 1] = xs[x] + table.Columns[x].Width.Value;
			var origin = place.Transform(new Point());
			return new Lines { Table = table, Map = map, Xs = xs.Select(x => x + origin.X).ToArray(), Ys = ys.Select(y => y + origin.Y).ToArray() };
		}

		ScrollViewer Outer
		{
			get
			{
				DependencyObject at = VisualTreeHelper.GetParent(this);
				while (at != null && !(at is ScrollViewer)) at = VisualTreeHelper.GetParent(at);
				return (ScrollViewer)at;
			}
		}

		/// <summary>화면에 보이는 범위. Box 의 좌표다</summary>
		public Rect View
		{
			get
			{
				var outer = Outer;
				var all = new Rect(side.HorizontalOffset, 0, Math.Max(0, side.ActualWidth), Box.ActualHeight);
				if (outer == null) return all;
				var seen = outer.TransformToDescendant(Box);
				if (seen == null) return all;
				all.Intersect(seen.TransformBounds(new Rect(0, 0, outer.ViewportWidth, outer.ViewportHeight)));
				return all.IsEmpty ? new Rect() : all;
			}
		}

		/// <summary>화면에 보이는 문단과 표</summary>
		HashSet<Block> Seen()
		{
			var places = Places();
			var view = View;
			return places == null ? new HashSet<Block>() : new HashSet<Block>(Blocks.Zip(places, (b, r) => new { Block = b, Rect = r }).Where(p => !p.Rect.IsEmpty && p.Rect.Bottom >= view.Top && p.Rect.Top <= view.Bottom).Select(p => p.Block));
		}

		/// <summary>끌고 있을 때 가장자리에서 스크롤한다</summary>
		public void Edge(Point at)
		{
			var view = View;
			var outer = Outer;
			if (outer != null && at.Y < view.Top + 28) outer.ScrollToVerticalOffset(outer.VerticalOffset - 14);
			else if (outer != null && at.Y > view.Bottom - 28) outer.ScrollToVerticalOffset(outer.VerticalOffset + 14);
			if (at.X < view.Left + 28) side.ScrollToHorizontalOffset(side.HorizontalOffset - 14);
			else if (at.X > view.Right - 28) side.ScrollToHorizontalOffset(side.HorizontalOffset + 14);
		}

		/// <summary>배치가 끝난 뒤 겹쳐 그리는 것을 다시 그린다. 바깥에서 스크롤했을 때도 부른다</summary>
		public void Refresh()
		{
			if (queued) return;
			queued = true;
			Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
			{
				queued = false;
				Tables.Draw();
				marks.InvalidateVisual();
			}));
		}

		/// <summary>할 일의 네모, 행 번호, 고른 셀, 다른 사람의 커서. 저장하지 않는 것이라 본문에 넣지 않고 위에 그린다</summary>
		class Marks : FrameworkElement
		{
			static readonly Pen Edge = Line(Theme.Muted, 1.2), Picked = Line(Theme.Accent, 1.5), Tick = Line(Theme.Panel, 2);
			static readonly Brush Shade = Shaded();
			readonly Editor editor;

			public Marks(Editor editor)
			{
				this.editor = editor;
				IsHitTestVisible = false;
			}

			static Pen Line(Brush brush, double width)
			{
				var pen = new Pen(brush, width);
				pen.Freeze();
				return pen;
			}

			static Brush Shaded()
			{
				var brush = Theme.Accent.Clone();
				brush.Opacity = 0.1;
				brush.Freeze();
				return brush;
			}

			FormattedText Text(string text, double size, Brush color)
			{
				return new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);
			}

			protected override void OnRender(DrawingContext to)
			{
				foreach (var box in editor.CheckBoxes())
				{
					var rect = box.Value;
					bool done = Mark.Of(box.Key).Shape["data-done"] == "1";
					to.DrawRoundedRectangle(done ? Theme.Accent : Theme.Panel, done ? null : Edge, rect, 3, 3);
					if (!done) continue;
					to.DrawLine(Tick, new Point(rect.X + 4, rect.Y + 8), new Point(rect.X + 7, rect.Y + 11));
					to.DrawLine(Tick, new Point(rect.X + 7, rect.Y + 11), new Point(rect.X + 12, rect.Y + 5));
				}
				var view = editor.View;
				foreach (var lines in editor.Tables.Seen)
				{
					if (Mark.Of(lines.Table).Shape["data-number"] == "1")
					{
						foreach (var spot in lines.Map.Spots.Where(s => s.X == 0 && lines.Map.Number(s.Y) > 0 && lines.Ys[s.Y + 1] >= view.Top && lines.Ys[s.Y] <= view.Bottom))
							to.DrawText(Text(lines.Map.Number(spot.Y).ToString(), 11, Theme.Muted), new Point(lines.Xs[0] + 9, lines.Ys[spot.Y] + CellMap.PadY + 6));
					}
					var tools = editor.Tables;
					if (lines.Table != tools.Current) continue;
					var area = tools.Picked;
					var shade = tools.Ranged ? Shade : null;
					foreach (var spot in lines.Map.Spots.Where(s => area.Has(s.Y, s.X)).Select(s => lines.Of(s.Area)).Where(r => r.Bottom >= view.Top && r.Top <= view.Bottom)) to.DrawRectangle(shade, Picked, spot);
				}
				if (editor.Cursors.Count == 0) return;
				var places = editor.Places();
				foreach (var cursor in editor.Cursors.Where(c => places != null && c.Block >= 0 && c.Block < places.Count && !places[c.Block].IsEmpty))
				{
					var rect = places[cursor.Block];
					var name = Text(cursor.Name, 11, Theme.Panel);
					double x = view.Right - name.Width - 10;
					to.DrawRectangle(cursor.Color, null, new Rect(0, rect.Top, 2, Math.Max(18, rect.Height)));
					to.DrawRoundedRectangle(cursor.Color, null, new Rect(x, rect.Top - 8, name.Width + 8, 16), 3, 3);
					to.DrawText(name, new Point(x + 4, rect.Top - 8));
				}
			}
		}
	}

	/// <summary>클립보드의 글과 HTML</summary>
	static class Clips
	{
		const string Start = "<html><body>\r\n<!--StartFragment-->", End = "<!--EndFragment-->\r\n</body></html>";

		public static DataObject Make(string text, string html)
		{
			var data = new DataObject();
			data.SetData(DataFormats.UnicodeText, text);
			// 자리는 UTF-8 바이트로 센다
			string head = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
			int at = string.Format(head, 0, 0, 0, 0).Length, from = at + Start.Length, to = from + Encoding.UTF8.GetByteCount(html);
			data.SetData(DataFormats.Html, string.Format(head, at, to + End.Length, from, to) + Start + html + End);
			return data;
		}

		public static string Text(IDataObject data) { return data.GetData(DataFormats.UnicodeText, true) as string ?? ""; }

		/// <summary>앞에 붙은 자리 정보를 뺀 HTML</summary>
		public static string Html(IDataObject data)
		{
			string text = data.GetData(DataFormats.Html) as string ?? "";
			int at = text.IndexOf('<');
			return at < 0 ? "" : text.Substring(at);
		}
	}
}
