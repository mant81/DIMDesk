using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DIMDesk
{
	/// <summary>화이트보드. 메모 자유 배치, 효과와 노력에 따른 우선순위, 결정 기록, 작업 연결</summary>
	[Kind("whiteboard")]
	class WhiteboardEditor : BoardEditor
	{
		/// <summary>효과, 노력, 이름. 마지막은 아직 나누지 않은 메모다</summary>
		static readonly string[][] Zones =
		{
			new[] { "높음", "작음", "우선 검토" }, new[] { "높음", "큼", "단계별 계획" }, new[] { "낮음", "작음", "여유 시 검토" }, new[] { "낮음", "큼", "보류 후보" }, new[] { "", "", "미분류" }
		};
		static readonly Dictionary<string, Brush> Tones = new Dictionary<string, Brush> { { "sand", Theme.Yellow }, { "peach", Theme.Peach }, { "gray", Theme.Gray }, { "white", Theme.Panel } };
		const double NoteWidth = 172, NoteHeight = 84, Edge = 4000;

		readonly ContentControl head = new ContentControl { Focusable = false }, area = new ContentControl { Focusable = false };
		readonly Canvas canvas = new Canvas { Background = Dots() };
		readonly ScrollViewer scroll;
		readonly Border frame;
		readonly Dictionary<string, Button> cards = new Dictionary<string, Button>();
		readonly List<Border> zones = new List<Border>();
		/// <summary>작업 연결 칸. 메모 양식이 열릴 때마다 새로 만든다</summary>
		ContentControl taskBox;
		bool moving;

		public WhiteboardEditor(Shell shell) : base(shell)
		{
			scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = canvas };
			canvas.HorizontalAlignment = HorizontalAlignment.Left;
			canvas.VerticalAlignment = VerticalAlignment.Top;
			frame = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(1), Child = scroll };
			scroll.SizeChanged += (s, e) => Fit();
			Kit.PassWheel(scroll, up => Kit.CanScroll(scroll, up));
			canvas.MouseLeftButtonDown += (s, e) =>
			{
				if (e.ClickCount != 2 || e.OriginalSource != canvas || Locked) return;
				var at = e.GetPosition(canvas);
				Add(at.X - 80, at.Y - 20);
				e.Handled = true;
			};
			var hint = Theme.Note("메모를 끌어서 옮기고 눌러서 고칩니다. 키보드는 방향키로 옮기고 Enter로 엽니다.");
			hint.Margin = new Thickness(0, 8, 0, 0);
			Content = Theme.Stack(head, area, hint);
		}

		static Brush Dots()
		{
			var dot = new GeometryDrawing(Theme.Line, null, new EllipseGeometry(new Point(12, 12), 1, 1));
			var back = new GeometryDrawing(Theme.Panel, null, new RectangleGeometry(new Rect(0, 0, 24, 24)));
			var brush = new DrawingBrush(new DrawingGroup { Children = { back, dot } }) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 24, 24), ViewportUnits = BrushMappingMode.Absolute };
			brush.Freeze();
			return brush;
		}

		List<object> Notes { get { return Items(Data, "notes"); } }

		protected override bool Busy { get { return moving || base.Busy; } }

		static string Id(object note) { return Json.Str(note, "id"); }

		static string State(object note)
		{
			string decision = Json.Str(note, "decision"), effect = Json.Str(note, "effect"), effort = Json.Str(note, "effort");
			return string.Join(" · ", new[] { decision == "" ? "" : Reviewing(note) ? decision + " · 재검토" : decision, effect == "" ? "" : "효과 " + effect, effort == "" ? "" : "노력 " + effort }.Where(s => s != ""));
		}

		static bool Reviewing(object note) { return Equals(Json.Get(note, "review"), true); }

		// ---- 그리기 ----

		protected override void Draw()
		{
			string focused = cards.Where(c => c.Value.IsKeyboardFocused).Select(c => c.Key).FirstOrDefault();
			Draw(focused);
		}

		void Draw(string focus)
		{
			cards.Clear();
			zones.Clear();
			canvas.Children.Clear();
			head.Content = Kit.Tabs("자유 배치", "우선순위", Second, second => { Second = second; Draw(null); }, Locked ? null : Theme.Flat("＋ 메모", () => Add(null, null)));
			if (Second) area.Content = Matrix();
			else
			{
				foreach (object note in Notes)
				{
					var card = Card(note);
					Canvas.SetLeft(card, Kit.Number(note, "x"));
					Canvas.SetTop(card, Kit.Number(note, "y"));
					card.SizeChanged += (s, e) => Fit();
					canvas.Children.Add(card);
				}
				frame.Height = Math.Min(720, Math.Max(320, Shell.Height * .6));
				area.Content = frame;
				Fit();
			}
			Button next;
			if (focus == null || !cards.TryGetValue(focus, out next)) return;
			UpdateLayout();
			next.Focus();
		}

		/// <summary>메모가 모두 들어가게 판을 넓힌다</summary>
		void Fit()
		{
			double width = 0, height = 0;
			foreach (Button card in canvas.Children)
			{
				width = Math.Max(width, Canvas.GetLeft(card) + NoteWidth + 24);
				height = Math.Max(height, Canvas.GetTop(card) + Math.Max(NoteHeight, card.ActualHeight) + 24);
			}
			// 스크롤 막대가 나타나도 다른 쪽 막대가 따라 생기지 않게 한다
			canvas.Width = Math.Max(width, scroll.ActualWidth - 14);
			canvas.Height = Math.Max(height, scroll.ActualHeight - 14);
		}

		UIElement Matrix()
		{
			var grid = new Grid();
			grid.ColumnDefinitions.Add(new ColumnDefinition());
			grid.ColumnDefinitions.Add(new ColumnDefinition());
			for (int i = 0; i < 3; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			for (int i = 0; i < Zones.Length; i++)
			{
				var place = Zones[i];
				var inside = Notes.Where(n => place[0] == "" ? Json.Str(n, "effect") == "" || Json.Str(n, "effort") == "" : Json.Str(n, "effect") == place[0] && Json.Str(n, "effort") == place[1]).ToList();
				var notes = new WrapPanel();
				foreach (object note in inside)
				{
					var card = Card(note);
					card.Margin = new Thickness(0, 0, 10, 10);
					notes.Children.Add(card);
				}
				string name = place[2] + (place[0] == "" ? "" : " · 효과 " + place[0] + " / 노력 " + place[1]);
				var count = Theme.Note(inside.Count.ToString());
				DockPanel.SetDock(count, Dock.Right);
				var title = new DockPanel { Margin = new Thickness(0, 0, 10, 10), Children = { count, Theme.Label(name, 13, true) } };
				var zone = new Border
				{
					Background = place[0] == "" ? Theme.Window : Theme.Panel, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 2, 0),
					Margin = new Thickness(i % 2 == 1 ? 6 : 0, 0, i % 2 == 0 && i < 4 ? 6 : 0, 12), MinHeight = i < 4 ? 150 : 100, Child = Theme.Stack(title, notes), Tag = place
				};
				AutomationProperties.SetName(zone, name);
				Grid.SetRow(zone, i / 2);
				Grid.SetColumn(zone, i % 2);
				if (i == 4) Grid.SetColumnSpan(zone, 2);
				zones.Add(zone);
				grid.Children.Add(zone);
			}
			return grid;
		}

		Button Card(object note)
		{
			string text = Json.Str(note, "text") == "" ? "빈 메모" : Json.Str(note, "text"), state = State(note), id = Id(note);
			var small = Theme.Label(state, 11, false, Theme.Muted);
			small.Margin = new Thickness(0, 8, 0, 0);
			Brush tone;
			if (!Tones.TryGetValue(Json.Str(note, "tone"), out tone)) tone = Theme.Yellow;
			var card = Theme.Button(text, () => Edit(id));
			card.Content = Theme.Stack(Theme.Label(text), state == "" ? null : small);
			card.Width = NoteWidth;
			card.MinHeight = NoteHeight;
			card.Padding = new Thickness(12, 9, 12, 9);
			card.Background = tone;
			card.BorderBrush = Theme.Line;
			card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
			card.VerticalContentAlignment = VerticalAlignment.Top;
			card.Cursor = Locked ? Cursors.Hand : Cursors.SizeAll;
			AutomationProperties.SetName(card, state == "" ? text : text + ", " + state);
			cards[id] = card;
			Drag(card, note);
			card.PreviewKeyDown += (s, e) => { if (Press(note, e.Key, (Keyboard.Modifiers & ModifierKeys.Shift) != 0)) e.Handled = true; };
			return card;
		}

		/// <summary>거의 움직이지 않았으면 누른 것으로 본다</summary>
		void Drag(Button card, object note)
		{
			var from = new Point();
			var by = new Vector();
			bool pressed = false;
			Action finish = () =>
			{
				pressed = moving = false;
				card.RenderTransform = Transform.Identity;
				Panel.SetZIndex(card, 0);
				if (card.IsMouseCaptured) card.ReleaseMouseCapture();
			};
			card.PreviewMouseLeftButtonDown += (s, e) =>
			{
				card.Focus();
				from = e.GetPosition(area);
				pressed = card.CaptureMouse();
				e.Handled = true;
			};
			card.PreviewMouseMove += (s, e) =>
			{
				if (!pressed) return;
				by = e.GetPosition(area) - from;
				if (Locked || !moving && by.Length < 5) return;
				moving = true;
				if (!Second) by = new Vector(Math.Max(-Kit.Number(note, "x"), by.X), Math.Max(-Kit.Number(note, "y"), by.Y));
				Panel.SetZIndex(card, 1);
				card.RenderTransform = new TranslateTransform(by.X, by.Y);
			};
			card.PreviewMouseLeftButtonUp += (s, e) =>
			{
				if (!pressed) return;
				e.Handled = true;
				bool moved = moving;
				finish();
				if (!moved) Edit(Id(note));
				else if (!Second) Place(note, Kit.Number(note, "x") + by.X, Kit.Number(note, "y") + by.Y);
				else
				{
					var zone = zones.FirstOrDefault(z => new Rect(z.RenderSize).Contains(e.GetPosition(z)));
					if (zone != null) Classify(note, ((string[])zone.Tag)[0], ((string[])zone.Tag)[1]);
				}
				Catch();
			};
			card.LostMouseCapture += (s, e) =>
			{
				if (!pressed) return;
				finish();
				Catch();
			};
		}

		/// <summary>방향키로 메모를 옮긴다. 옮기는 키가 아니면 false</summary>
		internal bool Press(object note, Key key, bool far)
		{
			int x = key == Key.Left ? -1 : key == Key.Right ? 1 : 0, y = key == Key.Up ? -1 : key == Key.Down ? 1 : 0;
			if (x == 0 && y == 0 || Locked) return false;
			int step = far ? 60 : 12;
			if (!Second) Place(note, Kit.Number(note, "x") + x * step, Kit.Number(note, "y") + y * step);
			else
			{
				// 우선순위 보기에서는 좌우가 노력, 위아래가 효과다
				string effect = Json.Str(note, "effect"), effort = Json.Str(note, "effort");
				Classify(note, y < 0 ? "높음" : y > 0 ? "낮음" : effect == "" ? "높음" : effect, x < 0 ? "작음" : x > 0 ? "큼" : effort == "" ? "작음" : effort);
			}
			return true;
		}

		static long Whole(double value) { return (long)Math.Floor(Math.Min(Edge, Math.Max(0, value)) + .5); }

		internal void Place(object note, double x, double y)
		{
			// 끄는 사이 다른 사람이 지웠을 수 있다
			if (!Notes.Contains(note)) return;
			var map = (Dictionary<string, object>)note;
			map["x"] = Whole(x);
			map["y"] = Whole(y);
			var card = cards[Id(note)];
			Canvas.SetLeft(card, (long)map["x"]);
			Canvas.SetTop(card, (long)map["y"]);
			Fit();
			card.BringIntoView();
			OnChanged();
		}

		/// <summary>평가가 바뀌면 이미 내린 결정을 다시 검토하게 한다. 종전 결정은 기록에 남는다</summary>
		internal void Classify(object note, string effect, string effort)
		{
			if (!Notes.Contains(note) || Json.Str(note, "effect") == effect && Json.Str(note, "effort") == effort) return;
			var map = (Dictionary<string, object>)note;
			if (Json.Str(note, "decision") != "") map["review"] = true;
			map["effect"] = effect;
			map["effort"] = effort;
			Shell.ClosePanel();
			Draw(Id(note));
			OnChanged();
		}

		// ---- 고치기 ----

		internal void Add(double? x, double? y)
		{
			// 처음 고칠 때 저장할 자리를 만든다. 열어 보기만 해서는 바뀌지 않는다
			if (Data == null) Data = new Dictionary<string, object> { { "type", "whiteboard" }, { "notes", new List<object>() } };
			int k = Notes.Count % 12;
			string id = Kit.NewId();
			Notes.Add(new Dictionary<string, object>
			{
				{ "id", id }, { "text", "" }, { "x", Whole(x ?? 24 + k % 4 * 190) }, { "y", Whole(y ?? 24 + k / 4 * 130) }, { "tone", "sand" }, { "effect", "" }, { "effort", "" },
				{ "decision", "" }, { "reason", "" }, { "log", new List<object>() }
			});
			Draw(null);
			OnChanged();
			Edit(id);
		}

		void Decide(object note, string decision, string reason)
		{
			if (Json.Str(note, "decision") == decision && Json.Str(note, "reason") == reason && !Reviewing(note)) return;
			var map = (Dictionary<string, object>)note;
			if (!(Json.Get(note, "log") is List<object>)) map["log"] = new List<object>();
			Items(note, "log").Add(new Dictionary<string, object>
			{
				{ "decision", decision }, { "reason", reason }, { "effect", Json.Str(note, "effect") }, { "effort", Json.Str(note, "effort") }, { "at", Kit.Now() }, { "by", Shell.Session.User.Name }
			});
			map["decision"] = decision;
			map["reason"] = reason;
			map.Remove("review");
		}

		/// <summary>위치를 뺀 내용</summary>
		static string Facts(object note)
		{
			var copy = (Dictionary<string, object>)Kit.Copy(note);
			copy["x"] = copy["y"] = 0L;
			return Json.Write(copy);
		}

		static ComboBox Choice(string name, string value, params string[] options)
		{
			return Theme.Select(name, options.Select(o => o.Contains('=') ? Theme.Option(o.Split('=')[0], o.Split('=')[1]) : Theme.Option(o, o)), value);
		}

		void Edit(string id)
		{
			object note = Notes.FirstOrDefault(n => Id(n) == id);
			if (note == null) return;
			var text = Theme.Memo("내용", "", Json.Str(note, "text"));
			text.MaxLength = 2000;
			var tone = Choice("색", Json.Str(note, "tone"), "sand=노랑", "peach=주황", "gray=회색", "white=흰색");
			var effect = Choice("사용자 효과", Json.Str(note, "effect"), "=미분류", "높음", "낮음");
			var effort = Choice("구현 노력", Json.Str(note, "effort"), "=미분류", "작음", "큼");
			var decision = Choice("결정", Json.Str(note, "decision"), "=미정", "채택", "보류");
			var reason = Theme.Memo("결정 사유", "", Json.Str(note, "reason"));
			reason.MaxLength = 1000;
			// 창을 연 뒤 다른 사람이 고쳤으면 한 번 알리고, 다시 저장하면 바꾼다
			string seen = Facts(note);
			Action submit = () =>
			{
				if (!Notes.Contains(note))
				{
					Dialogs.Message(Shell, "다른 사람이 이 메모를 삭제했습니다.");
					Shell.ClosePanel();
					return;
				}
				string oldReason = Json.Str(note, "reason");
				if (Facts(note) != seen)
				{
					seen = Facts(note);
					Dialogs.Message(Shell, "그 사이 다른 사람이 이 메모를 고쳤습니다.\n" + Json.Str(note, "text") + "\n" + State(note) + (oldReason == "" ? "" : "\n사유: " + oldReason) + "\n\n확인한 뒤 다시 저장하면 지금 입력한 내용으로 바꿉니다.");
					return;
				}
				string nextDecision = Theme.Chosen(decision), nextReason = Lines(reason).Trim(), nextEffect = Theme.Chosen(effect), nextEffort = Theme.Chosen(effort);
				if (nextDecision != "" && nextReason == "")
				{
					Dialogs.Message(Shell, "채택 또는 보류 사유를 입력하세요.");
					reason.Focus();
					return;
				}
				bool review = Json.Str(note, "decision") != "" && (Json.Str(note, "effect") != nextEffect || Json.Str(note, "effort") != nextEffort)
					&& Json.Str(note, "decision") == nextDecision && oldReason == nextReason && !Reviewing(note);
				var map = (Dictionary<string, object>)note;
				map["text"] = Lines(text).Trim();
				map["tone"] = Theme.Chosen(tone);
				map["effect"] = nextEffect;
				map["effort"] = nextEffort;
				if (review) map["review"] = true;
				else Decide(note, nextDecision, nextReason);
				Draw(null);
				OnChanged();
				Edit(id);
			};
			var form = Theme.Stack(Kit.Labeled("내용", text), Kit.Labeled("색", tone), Kit.Labeled("사용자 효과", effect), Kit.Labeled("구현 노력", effort), Kit.Labeled("결정", decision), Kit.Labeled("결정 사유", reason),
				Theme.Row(Theme.Primary("적용", submit), Kit.Danger("삭제", () => Remove(note))));
			form.IsEnabled = !Locked;
			taskBox = new ContentControl { Focusable = false };
			var log = Items(note, "log").AsEnumerable().Reverse().ToList();
			var history = Theme.Stack(log.Count == 0 ? null : Theme.Section("결정 기록"));
			foreach (object entry in log)
			{
				string why = Json.Str(entry, "reason");
				history.Children.Add(Theme.Card(Theme.Note((Json.Str(entry, "decision") == "" ? "미정" : Json.Str(entry, "decision")) + (why == "" ? "" : " · " + why) + "\n효과 " + Or(Json.Str(entry, "effect")) + " / 노력 " + Or(Json.Str(entry, "effort"))
					+ "\n" + Theme.Stamp(Kit.Time(Kit.Number(entry, "at"))) + "　·　" + Json.Str(entry, "by")), 10));
			}
			Kit.Panel(Shell, "메모", form, taskBox, history);
			ShowTask(note);
			if (!Locked && text.Text == "") Kit.Focus(text);
		}

		static string Or(string text) { return text == "" ? "미분류" : text; }

		/// <summary>WPF 는 줄을 \r\n 으로 바꾸지만 저장 형식은 \n 이다</summary>
		static string Lines(TextBox box) { return box.Text.Replace("\r\n", "\n"); }

		void Remove(object note)
		{
			if (!Dialogs.Confirm(Shell, "메모를 삭제할까요? 저장 이력에서 복원할 수 있습니다.") || !KeepHistory()) return;
			Notes.Remove(note);
			Shell.ClosePanel();
			Draw(null);
			OnChanged();
		}

		/// <summary>채택한 메모를 다른 문서의 프로젝트 보드로 보낸다</summary>
		void ShowTask(object note)
		{
			string id = Id(note);
			var box = taskBox;
			var linked = Shell.Session.Read(() => Whiteboards.Linked(Page.Id, id));
			if (linked != null)
			{
				box.Content = Theme.CardButton(PageIndex.Name(linked), "연결한 작업이 있는 문서", () => Shell.Actions.Open(linked), Theme.KindIcon(linked.Kind));
				((FrameworkElement)box.Content).Margin = new Thickness(0, 12, 0, 0);
				return;
			}
			if (Locked || Json.Str(note, "decision") != "채택" || Reviewing(note)) return;
			// 이미 보드가 있는 문서를 앞에 둔다
			var targets = Shell.Session.Read(() => Pages.Active()).Where(p => PageIndex.Writable(p) && (p.Kind == "페이지" || p.Kind == BoardData.Live)).OrderBy(p => p.Board == null).ToList();
			if (targets.Count == 0)
			{
				box.Content = Theme.Empty("작업을 넣을 페이지가 없습니다. 먼저 페이지를 만드세요.");
				return;
			}
			var target = Theme.Select("프로젝트 보드가 들어갈 문서", targets.Select(p => Theme.Option(p.Id, Shell.Index.Path(p.Id))));
			var owner = Theme.Input("담당자");
			owner.MaxLength = 100;
			var due = new DateBox("기한", "");
			Action submit = () =>
			{
				long to = long.Parse(Theme.Chosen(target));
				if (Shell.Commit(() => Whiteboards.CreateTask(Page.Id, id, to, owner.Text, due.Value)) && box == taskBox) ShowTask(note);
			};
			box.Content = Kit.Form(submit, Theme.Section("작업으로 연결"), Kit.Labeled("프로젝트 보드가 들어갈 문서", target), Kit.Labeled("담당자", owner), Kit.Labeled("기한", due), Theme.Row(Theme.Primary("작업 만들기", submit)));
		}
	}
}
