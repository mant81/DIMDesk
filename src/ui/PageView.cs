using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DIMDesk
{
	/// <summary>문서 화면: 제목, 본문, 보드, 첨부, 자동 저장과 동시 편집</summary>
	[View("page")]
	class PageView : View
	{
		const int Tries = 12;
		static readonly Dictionary<string, string> Hints = new Dictionary<string, string>
		{
			{ "스마트 링크", "링크 설명" }, { "화이트보드", "보드 설명" }, { "데이터베이스", "데이터 설명" }, { "폴더", "폴더 설명" }, { "라이브 문서", "바로 작성하세요" }, { "블로그", "글을 쓰세요. 저장하면 블로그에 올라갑니다" }
		};
		static readonly Regex Variable = new Regex(@"\{\{\s*([^{}<>]{1,50}?)\s*\}\}"), Url = new Regex(@"^(https?://|mailto:|/(?![/\\]))", RegexOptions.IgnoreCase);

		/// <summary>이력에 남길 상태</summary>
		class State
		{
			public PageDraft Draft;
			public string Files;
			public bool Same(State other) { return Files == other.Files && Draft.Same(other.Draft); }
		}

		public readonly Shell Shell;
		public readonly long Id;
		public readonly Editor Editor;
		public Page Page { get; private set; }
		readonly Macros macros;
		readonly TextBox title = Theme.Input("페이지 제목", "제목 없음");
		readonly WrapPanel meta = new WrapPanel(), labels = new WrapPanel(), social = new WrapPanel();
		readonly TextBlock updated = Theme.Note("");
		readonly Button comments;
		readonly StackPanel people = new StackPanel { Orientation = Orientation.Horizontal }, files = new StackPanel(), sheet = new StackPanel();
		readonly Border kindHost = new Border(), boardHost = new Border(), archived, findBar, formatBar, formBar;
		readonly ScrollViewer scroll;
		readonly TextBox find = Theme.Input("본문에서 찾기", "찾을 글");
		readonly TextBlock found = Theme.Note("");
		ComboBox kinds;
		readonly DispatcherTimer push = new DispatcherTimer(), poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
		/// <summary>종류별 편집기와 문서 안의 프로젝트 보드. 없으면 null</summary>
		KindEditor kind, board;
		/// <summary>편집기가 없을 때 그대로 지키는 보드</summary>
		object raw;
		/// <summary>서버와 같다고 아는 내용</summary>
		PageDraft known;
		long revision;
		PageState seen;
		State opened;
		List<Attachment> attachments = new List<Attachment>();
		List<Visitor> others = new List<Visitor>();
		readonly string key = Guid.NewGuid().ToString("N");
		DateTime visited;
		int? visitedBlock;
		bool conflicted, loading;
		/// <summary>저장하지 못한 내용을 이 PC 의 파일로 남겨 두었는지</summary>
		bool stashed, recovered;
		/// <summary>타이머가 부른 저장인지, 그 저장을 한글 조합이 끝난 뒤로 미뤘는지</summary>
		bool timed, deferred;
		readonly List<string> notes = new List<string>();

		public PageView(Shell shell, string argument)
		{
			Shell = shell;
			long id;
			if (!long.TryParse(argument, out id)) throw ApiException.NotFound("페이지가 없습니다.");
			Id = id;
			macros = new Macros(shell, id) { Go = block => { Editor.Caret(block.ContentStart); Editor.Show(block.ContentStart); } };
			Editor = new Editor(macros.Picture, macros.Make)
			{
				Say = text => shell.Toast(text, "되돌리기", () => Editor.Undo()),
				Warn = text => Dialogs.Message(shell, text),
				Progress = (text, part) => shell.Progress(text, part)
			};

			comments = Theme.Flat("댓글", () => { if (shell.PanelTitle != CommentPanel.Name_) shell.Run("comments"); });
			title.Style = null;
			title.FontSize = 30;
			title.FontWeight = FontWeights.SemiBold;
			title.BorderThickness = new Thickness();
			title.Background = Brushes.Transparent;
			title.Foreground = Theme.Text;
			title.MaxLength = 500;
			title.Padding = new Thickness(3, 0, 0, 0);
			title.TextWrapping = TextWrapping.Wrap;
			var hint = Theme.Label("제목 없음", 30, true, Theme.Line);
			hint.IsHitTestVisible = false;
			hint.Margin = new Thickness(5, 0, 0, 0);
			var top = new Grid();
			top.Children.Add(hint);
			top.Children.Add(title);
			title.TextChanged += (s, e) =>
			{
				hint.Visibility = title.Text == "" ? Visibility.Visible : Visibility.Collapsed;
				if (!loading) Touch();
			};
			title.PreviewKeyDown += (s, e) =>
			{
				if (e.Key != Key.Enter) return;
				e.Handled = true;
				Editor.Box.Focus();
			};

			meta.Margin = new Thickness(5, 10, 0, 6);
			labels.Margin = new Thickness(5, 0, 0, 6);
			social.Margin = new Thickness(5, 0, 0, 14);
			archived = new Border { Background = Theme.Yellow, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 8, 16, 8), Child = Theme.Label("보관한 문서입니다. 고치려면 보관함에서 보관을 해제하세요.") };
			foreach (UIElement part in new UIElement[] { top, meta, labels, social, kindHost, boardHost, Editor, files }) sheet.Children.Add(part);
			sheet.Margin = new Thickness(40, 26, 40, 60);
			Editor.MinHeight = 200;
			scroll = new ScrollViewer { Content = sheet, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
			scroll.ScrollChanged += (s, e) => Editor.Refresh();

			formatBar = new Border { Background = Theme.Band, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 3, 10, 3), Child = Formats() };
			AutomationProperties.SetName(formatBar, "서식");
			findBar = new Border { Background = Theme.Band, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 5, 10, 5), Child = Finder(), Visibility = Visibility.Collapsed };
			formBar = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 5, 16, 5), Child = Quick(), Visibility = Visibility.Collapsed };
			var root = new DockPanel { Background = Theme.Panel };
			foreach (var part in new[] { archived, formatBar, findBar })
			{
				DockPanel.SetDock(part, Dock.Top);
				root.Children.Add(part);
			}
			DockPanel.SetDock(formBar, Dock.Bottom);
			root.Children.Add(formBar);
			root.Children.Add(scroll);
			Content = root;

			Editor.Changed += () =>
			{
				macros.Fill(Editor.Box.Document, false);
				Touch();
			};
			Editor.Moved += () => { if (kinds != null) ShowFormat(); };
			Editor.Dropped += paths => shell.Try(() => Attach(paths));
			Editor.Pictured += picture => shell.Try(() => AttachPicture(picture));
			Editor.Slashed += () => new TemplatePanel(this, false);
			Editor.Linked += shell.OpenLink;
			Editor.Tables.Csv += SaveCsv;
			AllowDrop = true;
			DragOver += OnDrag;
			Drop += OnDrag;

			push.Tick += (s, e) =>
			{
				push.Stop();
				if (Dialogs.Quiet) return;
				timed = true;
				try { Safely(() => { Flush(); }); }
				finally { timed = false; }
			};
			poll.Tick += (s, e) =>
			{
				if (Dialogs.Quiet) return;
				bool done = false;
				using (Logs.Mute()) Safely(() => { Poll(); done = true; });
				// 문서가 없어졌거나 권한을 잃었다. 같은 안내를 되풀이하지 않는다
				if (!done && !push.IsEnabled) poll.Stop();
			};
			Loaded += (s, e) => poll.Start();
			// 창이 뜬 뒤에 묻는다
			Loaded += (s, e) =>
			{
				if (recovered) return;
				recovered = true;
				Dispatcher.BeginInvoke(new Action(() => Shell.Try(Recover)));
			};
			Unloaded += (s, e) =>
			{
				poll.Stop();
				visited = DateTime.MinValue;
				try { shell.Session.Write(() => Presence.Leave(Id, key)); }
				// 로그아웃했거나 자료를 닫은 뒤다. 신호는 35초 뒤 저절로 사라진다
				catch (Exception e2) { if (!(e2 is ApiException) && !(e2 is DbException) && !(e2 is InvalidOperationException)) throw; }
			};
			Load(shell.Session.Read(() => Pages.Document(Id)));
			opened = Now;
		}

		/// <summary>뒤에서 되풀이하는 일. 자료 파일을 잠깐 쓸 수 없으면 다시 한다</summary>
		void Safely(Action job)
		{
			try { Shell.Try(job); }
			catch (DbException)
			{
				Shell.Status("저장하지 못했습니다. 다시 시도합니다");
				push.Interval = TimeSpan.FromSeconds(3);
				push.Start();
			}
		}

		public override string Title { get { return title.Text; } }

		public bool Writable { get { return PageIndex.Writable(Page); } }

		// ---- 읽기 ----

		object Board { get { return board != null ? board.Board : kind != null ? kind.Board : raw; } }

		PageDraft Draft { get { return new PageDraft { Title = title.Text, Content = Editor.Html, Board = Board }; } }

		State Now { get { return new State { Draft = Draft, Files = string.Join(",", attachments.Select(f => f.Id).OrderBy(i => i, StringComparer.Ordinal)) }; } }

		void Load(Page page)
		{
			loading = true;
			Page = page;
			revision = page.Revision;
			var draft = PageDraft.Of(page);
			Editor.ReadOnly = !Writable;
			title.IsReadOnly = !Writable;
			string hint;
			Editor.Hint = !Writable ? "" : Hints.TryGetValue(page.Kind, out hint) ? hint : "내용을 입력하거나 / 로 템플릿을 찾아보세요";
			if (title.Text != draft.Title) title.Text = draft.Title;
			if (Editor.Html != draft.Content) Editor.Load(draft.Content);
			macros.Fill(Editor.Box.Document, true);
			ShowBoard(draft.Board);
			known = Draft;
			conflicted = false;
			loading = false;
			archived.Visibility = page.Frozen ? Visibility.Visible : Visibility.Collapsed;
			formatBar.Visibility = Writable ? Visibility.Visible : Visibility.Collapsed;
			Editor.MinHeight = KindEditor.Make(Shell, page.Kind) == null ? 200 : 80;
			attachments = Shell.Session.Read(() => Files.List(Id));
			seen = Shell.Session.Read(() => Pages.State(Id));
			DrawMeta();
			DrawLabels();
			DrawSocial();
			DrawFiles();
			Suggest();
			Widen();
		}

		/// <summary>배열은 문서 안의 프로젝트 보드, 객체는 종류별 편집기의 내용이다</summary>
		void ShowBoard(object value)
		{
			raw = value;
			bool list = value is List<object>;
			// 예전에 프로젝트 보드를 넣은 문서는 그 보드를 그대로 쓴다
			bool special = !list || Page.Kind == "폴더";
			if (special && kind == null)
			{
				kind = KindEditor.Make(Shell, Page.Kind);
				if (kind != null) Wire(kind);
			}
			else if (!special) kind = null;
			if (list && board == null)
			{
				board = KindEditor.Make(Shell, "board");
				if (board != null) Wire(board);
			}
			else if (!list)
			{
				if (board != null) board.Dropped = true;
				board = null;
			}
			if (kind != null) kind.Load(Page, list ? null : value, !Writable);
			if (board != null) board.Load(Page, value, !Writable);
			kindHost.Child = kind;
			boardHost.Child = board;
			if (kind != null) kind.Margin = new Thickness(5, 0, 5, 20);
			if (board != null) board.Margin = new Thickness(5, 0, 5, 20);
		}

		void Wire(KindEditor editor)
		{
			editor.Changed += () =>
			{
				if (editor == board && board.Board == null) ShowBoard(null);
				Suggest();
				Widen();
				Touch();
			};
			editor.Deleting = () => Keep(Reason.BeforeDelete, null) != null;
			editor.Naming = name => { if (title.Text.Trim() == "") title.Text = name; };
		}

		/// <summary>쓰던 것을 저장하고 모두 다시 읽는다</summary>
		public override void Refresh()
		{
			try { if (!conflicted && !Flush()) return; }
			catch (ApiException e)
			{
				// 보관되었거나 권한이 바뀌어 저장할 수 없다. 쓰던 내용은 파일로 남겼으니 지금 상태를 다시 읽는다
				if (!stashed || e.Status == 401) throw;
				Dialogs.Message(Shell, e.Message);
				Reload();
				Recover();
				return;
			}
			Reload();
		}

		void Reload()
		{
			bool untouched = opened.Same(Now);
			Load(Shell.Session.Read(() => Pages.Document(Id)));
			// 남이 고친 내용은 내 이력으로 남기지 않는다
			if (untouched) opened = Now;
		}

		// ---- 저장 ----

		void Touch()
		{
			if (loading) return;
			Suggest();
			// 함께 편집하는 중이면 입력을 멈추지 않아도 보낸다
			if (others.Count > 0 && push.IsEnabled) return;
			push.Stop();
			push.Interval = TimeSpan.FromMilliseconds(others.Count > 0 ? 300 : 800);
			push.Start();
		}

		/// <summary>고친 것을 초안으로 저장한다. 저장하지 못했으면 false 이거나 예외이고, 그때는 쓰던 내용을 이 PC 의 파일로 남긴다</summary>
		public bool Flush()
		{
			bool saved = false;
			try { return saved = Push(); }
			finally
			{
				long me = Shell.Session.User.Id;
				if (!saved && !deferred) stashed = Unsaved.Keep(me, Id, Draft) || stashed;
				else if (saved && stashed)
				{
					Unsaved.Drop(me, Id);
					stashed = false;
				}
			}
		}

		/// <summary>지난번에 저장하지 못해 파일로 남긴 내용이 있으면 되살릴지 묻는다</summary>
		void Recover()
		{
			long me = Shell.Session.User.Id;
			DateTime at;
			var left = Unsaved.Load(me, Id, out at);
			if (left == null) return;
			if (left.Same(Draft))
			{
				Unsaved.Drop(me, Id);
				return;
			}
			string about = "이 문서에 저장하지 못한 내용이 남아 있습니다(" + Theme.Stamp(at) + ").\n";
			if (!Writable)
			{
				// 고칠 수 없는 문서에는 넣을 수 없다. 파일로 꺼내 준다
				if (!Dialogs.Confirm(Shell, about + "지금은 이 문서를 고칠 수 없습니다. 그 내용을 파일로 저장할까요?\n취소하면 다음에 열 때 다시 묻습니다.")) return;
				string path = Dialogs.SaveFile(Shell, "저장하지 못한 내용 저장", (left.Title.Trim() == "" ? "제목 없음" : string.Concat(left.Title.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Cut(100)) + ".html", "HTML 파일|*.html");
				if (path == null) return;
				var doc = Html.Shell(left.Title);
				doc.Children[1].Add("h1").AddText(left.Title);
				foreach (var child in Html.Fragment(left.Content).Children.ToList()) doc.Children[1].Add(child);
				if (left.Board != null) doc.Children[1].Add("pre").AddText(Json.Write(left.Board));
				try { File.WriteAllText(path, doc.OuterHtml(), new System.Text.UTF8Encoding(true)); }
				catch (IOException e) { throw ApiException.BadRequest("저장하지 못했습니다.\n" + e.Message); }
				catch (UnauthorizedAccessException e) { throw ApiException.BadRequest("저장하지 못했습니다.\n" + e.Message); }
				Unsaved.Drop(me, Id);
				return;
			}
			if (!Dialogs.Confirm(Shell, about + "되살릴까요? 지금 내용은 이력에 남깁니다.\n취소하면 남아 있던 내용을 지웁니다."))
			{
				Unsaved.Drop(me, Id);
				return;
			}
			// 되살린 내용이 덮는 지금 내용을 이력에서 찾을 수 있게 한다
			Shell.Session.Write(() => { Versions.Save(Id, Reason.Auto, null); });
			loading = true;
			title.Text = left.Title;
			Editor.Load(left.Content);
			macros.Fill(Editor.Box.Document, true);
			ShowBoard(left.Board);
			loading = false;
			stashed = true;
			Touch();
		}

		bool Push()
		{
			push.Stop();
			deferred = false;
			if (!Writable) return true;
			if (conflicted) return false;
			for (int i = 0; ; i++)
			{
				var draft = Draft;
				if (draft.Same(known)) { Tell(); return true; }
				try
				{
					var saved = Shell.Session.Write(() => Pages.SaveDraft(Id, draft.Title, draft.Content, draft.Board, revision));
					known = draft;
					Stamp(saved);
					Shell.Status("저장됨");
					Tell();
					return true;
				}
				catch (ApiException e)
				{
					var page = e.Status == 409 ? Shell.Session.Read(() => Pages.Document(Id)) : null;
					// 번호가 맞는데도 거절하면 보관처럼 다른 이유다
					if (page == null || page.Revision == revision) throw;
					if (i == Tries)
					{
						conflicted = true;
						throw ApiException.Conflict("다른 곳에서 이 페이지를 먼저 저장했습니다.\n지금 입력한 내용을 복사해 둔 뒤 새로고침하세요.");
					}
					if (timed)
					{
						// 조합 중인 글자나 끌고 있는 표를 건드리게 되면 합치지 않고 조금 뒤에 다시 한다
						var mine = Draft;
						mine.Content = Editor.Marked();
						if (Editor.Held(Merge.Drafts(known, mine, PageDraft.Of(page), new List<string>()).Content))
						{
							deferred = true;
							push.Interval = TimeSpan.FromMilliseconds(300);
							push.Start();
							return false;
						}
					}
					Integrate(page);
				}
			}
		}

		void Stamp(Page page)
		{
			revision = page.Revision;
			Page.Revision = page.Revision;
			Page.UpdatedAt = page.UpdatedAt;
			updated.Text = "마지막 저장 " + Theme.Stamp(page.UpdatedAt);
		}

		void Tell()
		{
			if (notes.Count == 0) return;
			string text = string.Join("\n\n", notes);
			notes.Clear();
			Dialogs.Message(Shell, text);
		}

		/// <summary>저장된 내용을 화면에 합친다. 끝나면 known 은 서버와 같다</summary>
		void Integrate(Page page)
		{
			var theirs = PageDraft.Of(page);
			bool untouched = opened != null && opened.Same(Now);
			var found = new List<string>();
			var mine = Draft;
			var old = mine.Board;
			mine.Content = Editor.Marked();
			var merged = Merge.Drafts(known, mine, theirs, found);
			double top = scroll.VerticalOffset;
			loading = true;
			if (title.Text != merged.Title)
			{
				int at = title.SelectionStart;
				title.Text = merged.Title;
				title.SelectionStart = Math.Min(at, title.Text.Length);
			}
			Editor.Accept(merged.Content);
			macros.Fill(Editor.Box.Document, false);
			if (!Merge.Equal(old, merged.Board)) ShowBoard(merged.Board);
			loading = false;
			scroll.ScrollToVerticalOffset(top);
			Stamp(page);
			known = theirs;
			notes.AddRange(found);
			// 남이 고친 내용만 있으면 내 이력으로 남기지 않는다
			if (untouched && Draft.Same(theirs)) opened = Now;
			Suggest();
			Widen();
		}

		/// <summary>다른 창에서 바꾼 것을 읽는다</summary>
		public void Poll()
		{
			var state = Shell.Session.Read(() => Pages.State(Id));
			var old = seen;
			if ((old.Deleted != state.Deleted || old.Archived != state.Archived) && Draft.Same(known))
			{
				Reload();
				return;
			}
			if ((old.Revision != state.Revision || old.Version != state.Version) && !conflicted && !(Writable && state.Revision == revision))
			{
				var page = Shell.Session.Read(() => Pages.Document(Id));
				var theirs = PageDraft.Of(page);
				if (page.Revision != revision || !theirs.Same(known))
				{
					// 조합 중인 글자나 끌고 있는 표를 건드리게 되면 다음 차례에 합친다
					var mine = Draft;
					mine.Content = Editor.Marked();
					if (Editor.Held(Merge.Drafts(known, mine, theirs, new List<string>()).Content)) return;
					Integrate(page);
					if (!Draft.Same(known)) Touch();
					Tell();
				}
			}
			seen = state;
			if (old.Files != state.Files) ReadFiles(true);
			if (DateTime.UtcNow - visited > TimeSpan.FromSeconds(15) || Editor.CaretBlock != visitedBlock) Visit();
			else ShowPeople(Shell.Session.Read(() => Presence.Others(Id)));
		}

		/// <summary>이력에 남긴다. 남기지 못했으면 null</summary>
		PageVersion Keep(string reason, string note)
		{
			PageVersion version = null;
			if (!Writable || !Shell.Try(() =>
			{
				if (!Flush()) return;
				version = Shell.Session.Write(() => Versions.Save(Id, reason, note));
			}) || version == null) return null;
			opened = Now;
			seen = Shell.Session.Read(() => Pages.State(Id));
			return version;
		}

		/// <summary>새 버전으로 저장한다</summary>
		public void SaveNow()
		{
			Editor.Commit();
			SaveNow(null);
		}

		void SaveNow(string note)
		{
			var version = Keep(Reason.Save, note);
			if (version == null) return;
			if (note != null && version.Note != note) Dialogs.Message(Shell, "바뀐 내용이 없어 새 버전을 만들지 않았습니다. 변경 사유는 다음 저장 때 적어 주세요.");
			else Shell.Status("v" + version.VersionNo + " 저장됨");
		}

		/// <summary>변경 사유를 적고 저장한다</summary>
		void SaveWithNote()
		{
			Editor.Commit();
			var note = new Field("변경 사유") { Hint = "선택" };
			if (Dialogs.Form(Shell, "저장", "저장", null, null, note)) SaveNow(note.Value.Blank() ? null : note.Value.Trim());
		}

		/// <summary>고친 것이 있으면 자동 버전으로 남긴다</summary>
		public override bool Leave()
		{
			bool left;
			try { left = Depart(); }
			catch (ApiException e)
			{
				if (!stashed || e.Status == 401) throw;
				Dialogs.Message(Shell, e.Message);
				left = false;
			}
			if (left || !stashed) return left;
			// 저장할 수 없어도 탭에 갇히지 않게 한다. 쓰던 내용은 파일에 있다
			Dialogs.Message(Shell, "저장하지 못한 내용은 이 PC 에 따로 남겼습니다. 이 문서를 다시 열면 되살릴 수 있습니다.");
			return true;
		}

		bool Depart()
		{
			if (!Writable) return true;
			if (conflicted) return Draft.Same(known);
			if (opened.Same(Now)) return Flush();
			return Keep(Reason.Auto, null) != null;
		}

		public override bool Rescue() { return Flush(); }

		// ---- 명령 ----

		public override IDictionary<string, Action> Commands
		{
			get
			{
				var list = new Dictionary<string, Action>
				{
					{ "history", () => Shell.Open("history:" + Id) }, { "comments", Comment }, { "favorite", Favorite }, { "share", () => new SharePanel(Shell, this, Id) }, { "print", Print }, { "find", Find }, { "width", () => Widen(true) }
				};
				if (!Writable) return list;
				list["save"] = SaveNow;
				list["attach"] = PickFiles;
				list["table"] = PickTable;
				list["template"] = () => new TemplatePanel(this, false);
				if (Editor.CanUndo) list["undo"] = Editor.Undo;
				if (Editor.CanRedo) list["redo"] = Editor.Redo;
				list["bold"] = Editor.Bold;
				list["italic"] = Editor.Italic;
				list["underline"] = Editor.Underline;
				return list;
			}
		}

		public override bool IsOn(string command)
		{
			switch (command)
			{
				case "comments": return Shell.PanelTitle == CommentPanel.Name_;
				case "template": return Shell.PanelTitle == TemplatePanel.Name_;
				case "share": return Shell.PanelTitle == SharePanel.Name_;
				case "favorite": return Page.Favorite;
				case "width": return Wide;
				case "bold": return Editor.IsBold;
				case "italic": return Editor.IsItalic;
				case "underline": return Editor.IsUnderlined;
			}
			return false;
		}

		public override void Arrive(string query)
		{
			var parts = new Dictionary<string, string>();
			foreach (var p in query.Split('&').Select(p => p.Split(new[] { '=' }, 2))) parts[p[0]] = p.Length > 1 ? p[1] : "";
			string value;
			long comment;
			if (parts.ContainsKey("new") && Page.Kind != "스마트 링크") Kit.Focus(title);
			if (parts.TryGetValue("comment", out value) && long.TryParse(value, out comment)) new CommentPanel(this, comment);
			if (!parts.TryGetValue("panel", out value)) return;
			if (value == "templates") new TemplatePanel(this, false);
			else if (value == "history") Shell.Open("history:" + Id);
			else if (value == "print") Print();
		}

		void Comment()
		{
			if (Shell.PanelTitle == CommentPanel.Name_ && Editor.Quote == "") Shell.ClosePanel();
			else new CommentPanel(this, null);
		}

		void Favorite()
		{
			bool on = !Page.Favorite;
			Shell.Session.Write(() => Pages.Favorite(Id, on));
			Page.Favorite = on;
		}

		// ---- 제목 아래 ----

		static UIElement Dot() { return Gap(Theme.Note("·")); }

		static T Gap<T>(T element) where T : FrameworkElement
		{
			element.Margin = new Thickness(0, 0, 8, 0);
			element.VerticalAlignment = VerticalAlignment.Center;
			return element;
		}

		void DrawMeta()
		{
			meta.Children.Clear();
			string author = Page.Author ?? "미상";
			var chain = Shell.Index.Chain(Id);
			var root = chain.FirstOrDefault();
			string scope = root == null || root == Shell.Index.Mine ? "나만 접근"
				: Page.Restriction == PageTree.View ? "지정한 사람만 보기" : Page.Restriction != null ? "지정한 사람만 편집" : PageIndex.Name(root) + " 권한 상속";
			updated.Text = "마지막 저장 " + Theme.Stamp(Page.UpdatedAt);
			var parts = new List<UIElement>();
			if (Page.Kind != "페이지") { parts.Add(Gap(Theme.Note(Page.Kind))); parts.Add(Dot()); }
			parts.AddRange(new[] { Gap(Theme.Initial(author)), Gap(Theme.Note(author)), Dot(), Gap(Theme.Note(scope)), Dot(), Gap(updated), Gap(people) });
			foreach (var part in parts) meta.Children.Add(part);
		}

		void DrawLabels()
		{
			labels.Children.Clear();
			foreach (string name in Page.Labels ?? new List<string>())
			{
				string text = name;
				var row = new StackPanel { Orientation = Orientation.Horizontal };
				var open = Theme.Link(text, () => Shell.Open("search?label=" + Uri.EscapeDataString(text)));
				open.Margin = new Thickness(8, 1, Writable ? 0 : 8, 1);
				row.Children.Add(open);
				if (Writable) row.Children.Add(Theme.IconButton("\uE711", text + " 라벨 삭제", () => Label(Page.Labels.Where(l => l != text).ToList()), 8));
				labels.Children.Add(new Border { Background = Theme.Blue, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 6, 4), Child = row });
			}
			if (!Writable) return;
			var add = Theme.Input("라벨 추가", "＋ 라벨");
			add.MaxLength = 50;
			add.Width = 110;
			add.MinHeight = 28;
			add.VerticalAlignment = VerticalAlignment.Top;
			add.Padding = new Thickness(6, 1, 6, 1);
			add.PreviewKeyDown += (s, e) =>
			{
				if (e.Key != Key.Enter || add.Text.Blank()) return;
				e.Handled = true;
				if (Label((Page.Labels ?? new List<string>()).Concat(new[] { add.Text.Trim() }).ToList())) Kit.Focus(labels.Children[labels.Children.Count - 1]);
			};
			labels.Children.Add(add);
		}

		public bool Label(List<string> names)
		{
			return Shell.Try(() =>
			{
				Page.Labels = Shell.Session.Write(() => Pages.Label(Id, names));
				DrawLabels();
			});
		}

		void DrawSocial() { DrawSocial(Shell.Session.Read(() => Social.Get(Id))); }

		void DrawSocial(SocialState state)
		{
			social.Children.Clear();
			foreach (string face in Social.Emojis)
			{
				string emoji = face;
				var who = state.Reactions.Where(r => r.Emoji == emoji).ToList();
				bool mine = who.Any(r => r.UserId == Shell.Session.User.Id);
				var button = Theme.Flat(emoji + (who.Count > 0 ? " " + who.Count : ""), () => Shell.Try(() => DrawSocial(Shell.Session.Write(() => Social.React(Id, emoji, !mine)))));
				button.ToolTip = who.Count > 0 ? string.Join(", ", who.Select(r => r.Name)) : "반응 남기기";
				if (mine) button.Background = Theme.Soft;
				social.Children.Add(button);
			}
			var watch = Theme.Flat(state.Watching ? "구독 중" : "구독", () => Shell.Try(() =>
			{
				Shell.Session.Write(() => Social.Watch(Id, !state.Watching));
				DrawSocial();
			}));
			watch.ToolTip = "새 버전이 저장되면 알림을 받습니다";
			if (state.Watching) watch.Background = Theme.Soft;
			social.Children.Add(watch);
			comments.Margin = watch.Margin;
			social.Children.Add(comments);
			CountComments();
		}

		/// <summary>해결하지 않은 댓글의 수</summary>
		public void CountComments()
		{
			int open = Shell.Session.Read(() => Comments.List(Id)).Count(c => !c.Deleted && !c.Resolved);
			comments.Content = "댓글 " + open;
			AutomationProperties.SetName(comments, "댓글 " + open);
			comments.Visibility = open == 0 ? Visibility.Collapsed : Visibility.Visible;
		}

		// ---- 함께 보는 사람 ----

		void Visit()
		{
			visitedBlock = Editor.CaretBlock;
			visited = DateTime.UtcNow;
			ShowPeople(Shell.Session.Read(() => Presence.Visit(Id, visitedBlock, key)));
		}

		static readonly Brush[] Inks = { Theme.Success, Theme.Warning, Theme.Danger, Theme.Accent, Theme.Muted };

		public void ShowPeople(List<Visitor> list)
		{
			Func<List<Visitor>, string> text = l => string.Join("|", l.Select(p => p.UserId + ":" + p.Block));
			if (text(list) == text(others)) return;
			others = list;
			people.Children.Clear();
			foreach (var person in list.Take(5))
			{
				var mark = Theme.Initial(person.Name);
				mark.Background = Inks[person.UserId % Inks.Length];
				((TextBlock)mark.Child).Foreground = Theme.Panel;
				mark.ToolTip = person.Name + (person.Block == null ? " 보는 중" : " 편집 중");
				mark.Margin = new Thickness(0, 0, 3, 0);
				people.Children.Add(mark);
			}
			Editor.Cursors = list.Where(p => p.Block != null).Select(p => new Editor.Cursor { Block = p.Block.Value, Name = p.Name, Color = Inks[p.UserId % Inks.Length] }).ToList();
			Editor.Refresh();
		}

		// ---- 첨부 ----

		void ReadFiles(bool elsewhere)
		{
			bool untouched = opened != null && opened.Same(Now);
			attachments = Shell.Session.Read(() => Files.List(Id));
			DrawFiles();
			if (elsewhere && untouched) opened = Now;
		}

		void DrawFiles()
		{
			files.Children.Clear();
			if (attachments.Count == 0) return;
			files.Margin = new Thickness(5, 20, 5, 0);
			files.Children.Add(Theme.Section("첨부파일 " + attachments.Count));
			foreach (var attachment in attachments)
			{
				var file = attachment;
				bool picture = file.ContentType.StartsWith("image/");
				var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
				var source = picture ? macros.Picture("/api/files/" + file.Id) : null;
				string extension = System.IO.Path.GetExtension(file.Name).TrimStart('.').ToUpperInvariant();
				var icon = new Border { Width = 42, Height = 32, Background = Theme.Gray, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 10, 0), ClipToBounds = true };
				var letters = Theme.Label(extension == "" ? "FILE" : extension.Cut(4), 10, true, Theme.Muted);
				letters.HorizontalAlignment = HorizontalAlignment.Center;
				icon.Child = source == null ? (UIElement)letters : new Image { Source = source, Stretch = Stretch.UniformToFill };
				row.Children.Add(icon);
				var tools = new StackPanel { Orientation = Orientation.Horizontal };
				if (Writable)
				{
					if (picture) tools.Children.Add(Theme.Flat("본문에 넣기", () => Editor.InsertImage(file.Id, file.Name)));
					tools.Children.Add(Theme.Flat("교체", () => ReplaceFile(file)));
					tools.Children.Add(Kit.Danger("삭제", () => RemoveFile(file)));
				}
				foreach (var button in tools.Children.OfType<Button>()) AutomationProperties.SetName(button, file.Name + " " + button.Content);
				DockPanel.SetDock(tools, Dock.Right);
				row.Children.Add(tools);
				var name = Theme.Link(file.Name, () => Shell.Try(() => SaveFile(file)));
				name.ToolTip = "다른 이름으로 저장";
				name.HorizontalAlignment = HorizontalAlignment.Left;
				row.Children.Add(Theme.Stack(name, Theme.Note(Theme.Size(file.SizeBytes) + "　·　" + Theme.Stamp(file.CreatedAt))));
				files.Children.Add(row);
			}
		}

		void SaveFile(Attachment file)
		{
			string path = Dialogs.SaveFile(Shell, "다른 이름으로 저장", file.Name, "모든 파일|*.*");
			if (path == null) return;
			string source = Shell.Session.Read(() => Files.Content(Files.Get(file.Id)));
			try { File.Copy(source, path, true); }
			catch (IOException e) { throw ApiException.BadRequest("저장하지 못했습니다.\n" + e.Message); }
			catch (UnauthorizedAccessException e) { throw ApiException.BadRequest("저장하지 못했습니다.\n" + e.Message); }
			Shell.Status("저장했습니다: " + path);
		}

		static string TypeOf(string path)
		{
			using (var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(System.IO.Path.GetExtension(path)))
				return key == null ? null : key.GetValue("Content Type") as string;
		}

		static FileStream Read(string path)
		{
			try { return File.OpenRead(path); }
			catch (IOException e) { throw ApiException.BadRequest("파일을 읽을 수 없습니다.\n" + e.Message); }
			catch (UnauthorizedAccessException e) { throw ApiException.BadRequest("파일을 읽을 수 없습니다.\n" + e.Message); }
		}

		void PickFiles() { Attach(Dialogs.OpenFiles(Shell, "파일 첨부", "모든 파일|*.*", true)); }

		/// <summary>파일을 첨부하고 새 첨부를 돌려준다</summary>
		public List<Attachment> Attach(string[] paths)
		{
			var added = new List<Attachment>();
			if (!Writable) return added;
			// 폴더는 첨부하지 않는다
			var found = paths.Where(File.Exists).ToList();
			var big = found.Where(p => new FileInfo(p).Length > Files.Limit).ToList();
			if (big.Count > 0) Dialogs.Message(Shell, "50 MB를 넘는 파일은 첨부할 수 없습니다.\n" + string.Join("\n", big.Select(System.IO.Path.GetFileName)));
			if (found.Count == big.Count || !Flush()) return added;
			foreach (string path in found.Except(big))
			{
				using (var stream = Read(path)) added.Add(Shell.Session.Write(() => Files.Upload(Id, System.IO.Path.GetFileName(path), stream, TypeOf(path))));
			}
			ReadFiles(false);
			files.BringIntoView();
			return added;
		}

		void AttachPicture(BitmapSource picture)
		{
			if (!Writable || !Flush()) return;
			var png = new PngBitmapEncoder();
			png.Frames.Add(BitmapFrame.Create(picture));
			using (var stream = new MemoryStream())
			{
				png.Save(stream);
				stream.Position = 0;
				string name = "붙여넣기 " + Clock.Local(Clock.Now()).ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture) + ".png";
				Shell.Session.Write(() => Files.Upload(Id, name, stream, "image/png"));
			}
			ReadFiles(false);
			files.BringIntoView();
		}

		/// <summary>이전 파일은 이력에 남는다. 본문이 새 파일을 가리키도록 서비스가 고치므로 다시 읽는다</summary>
		void ReplaceFile(Attachment file)
		{
			string path = Dialogs.OpenFiles(Shell, "파일 교체", "모든 파일|*.*", false).FirstOrDefault();
			if (path == null || !Leave()) return;
			Shell.Try(() =>
			{
				using (var stream = Read(path))
				{
					if (stream.Length > Files.Limit) throw ApiException.BadRequest("50 MB를 넘는 파일은 첨부할 수 없습니다.");
					Shell.Session.Write(() => Files.Replace(file.Id, System.IO.Path.GetFileName(path), stream, TypeOf(path)));
				}
				Load(Shell.Session.Read(() => Pages.Document(Id)));
				opened = Now;
			});
		}

		void RemoveFile(Attachment file)
		{
			if (!Writable || !Dialogs.Confirm(Shell, file.Name + " 파일을 삭제할까요? 저장 이력에서 복원할 수 있습니다.")) return;
			Shell.Try(() =>
			{
				if (!Flush()) return;
				Shell.Session.Write(() => Files.Delete(file.Id));
				ReadFiles(false);
			});
		}

		void OnDrag(object sender, DragEventArgs e)
		{
			var paths = Writable ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
			if (paths == null) return;
			e.Handled = true;
			e.Effects = DragDropEffects.Copy;
			// 끌어 놓기가 끝난 뒤에 올린다. 안내 창이 탐색기를 붙잡지 않게 한다
			if (e.RoutedEvent == DropEvent) Dispatcher.BeginInvoke(new Action(() => Shell.Try(() => Attach(paths))));
		}

		// ---- 서식 도구 ----

		UIElement Formats()
		{
			var row = new WrapPanel();
			kinds = Theme.Select("문단 종류", new[] { Theme.Option("p", "본문"), Theme.Option("h2", "제목 1"), Theme.Option("h3", "제목 2"), Theme.Option("pre", "코드") }, "p");
			kinds.MinHeight = 26;
			kinds.Width = 92;
			kinds.Margin = new Thickness(0, 0, 6, 0);
			kinds.SelectionChanged += (s, e) =>
			{
				string name = Theme.Chosen(kinds);
				if (loading || name == Editor.BlockName) return;
				Editor.BlockName = name;
				Editor.Box.Focus();
			};
			row.Children.Add(kinds);
			Action<string, string, Action> add = (text, name, act) =>
			{
				var button = Theme.Flat(text, () => Shell.Try(act));
				button.ToolTip = name;
				// 도구를 눌러도 본문의 선택이 풀리지 않게 한다
				button.Focusable = false;
				AutomationProperties.SetName(button, name);
				row.Children.Add(button);
			};
			add("B", "굵게 (Ctrl+B)", Editor.Bold);
			((Button)row.Children[1]).FontWeight = FontWeights.Bold;
			add("I", "기울임 (Ctrl+I)", Editor.Italic);
			((Button)row.Children[2]).FontStyle = FontStyles.Italic;
			add("U", "밑줄 (Ctrl+U)", Editor.Underline);
			((Button)row.Children[3]).Content = new TextBlock { Text = "U", TextDecorations = TextDecorations.Underline };
			add("• 목록", "글머리 기호", () => Editor.ToggleList("ul"));
			add("1. 목록", "번호 목록", () => Editor.ToggleList("ol"));
			add("☑ 할 일", "체크리스트", Editor.ToggleCheck);
			add("링크", "링크", Link);
			add("이미지", "본문에 이미지 넣기", PickImage);
			add("담당", "할 일의 담당자와 기한", Assign);
			add("넣기 ⌄", "목차, 하위 문서, 다른 문서 넣기", () => Dialogs.Popup(Inserts(), kinds));
			add("사유 저장", "변경 사유를 적고 저장", SaveWithNote);
			return row;
		}

		void ShowFormat()
		{
			string name = Editor.BlockName;
			if (Theme.Chosen(kinds) == name) return;
			loading = true;
			kinds.SelectedValue = name;
			loading = false;
		}

		List<Page> Documents { get { return Shell.Index.Documents.Where(p => p.Id != Id).ToList(); } }

		void Link()
		{
			var address = new Field("주소", Editor.Link) { Hint = "https://" };
			var page = new Field("또는 문서") { Choices = new[] { Theme.Option("", "선택 안 함") }.Concat(Documents.Select(p => Theme.Option(p.Id, Shell.Index.Path(p.Id)))).ToList() };
			string url = null;
			if (!Dialogs.Form(Shell, "링크", "링크 넣기", "본문의 링크는 Ctrl을 누른 채 클릭하면 열립니다.", () =>
			{
				url = page.Value != "" ? "/pages/" + page.Value : address.Value.Trim();
				if (url != "" && !Regex.IsMatch(url, "^([a-z][a-z0-9+.-]*:|/)", RegexOptions.IgnoreCase)) url = "https://" + url;
				if (!Url.IsMatch(url)) throw ApiException.BadRequest("http, https, mailto 주소 또는 DIMDesk 문서만 넣을 수 있습니다.");
			}, address, page)) return;
			Editor.SetLink(url, page.Value == "" ? url : PageIndex.Name(Shell.Index.Find(long.Parse(page.Value))));
			Editor.Box.Focus();
		}

		void PickImage()
		{
			foreach (var file in Attach(Dialogs.OpenFiles(Shell, "이미지 넣기", "이미지|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp|모든 파일|*.*", true)).Where(f => f.ContentType.StartsWith("image/"))) Editor.InsertImage(file.Id, file.Name);
		}

		/// <summary>이 문서를 볼 수 있는 다른 사람</summary>
		public List<Reader> Readers() { return Shell.Session.Read(() => Pages.Access(Id)).People.Where(p => p.Role != null && p.UserId != Shell.Session.User.Id).ToList(); }

		void Assign()
		{
			var item = Editor.CaretCheck;
			if (item == null) throw ApiException.BadRequest("할 일 항목에 커서를 두고 누르세요.");
			var me = Shell.Session.User;
			var all = new[] { Theme.Option(me.Name, me.Name + " (" + me.LoginId + ")") }.Concat(Readers().Select(p => Theme.Option(p.Name, p.Name + " (" + p.LoginId + ")"))).ToList();
			var person = Theme.Select("담당자", new[] { Theme.Option("", "없음") }.Concat(all));
			var due = new DateBox("기한", "");
			Action submit = () =>
			{
				Editor.Assign(item, all.Select(p => p.Key), Theme.Chosen(person) ?? "", due.Value);
				Shell.ClosePanel();
			};
			Kit.Panel(Shell, "할 일 담당자", Kit.Form(submit, Kit.Labeled("담당자", person), Kit.Labeled("기한", due), Theme.Primary("적용", submit)), Theme.Empty("할 일 끝에 @이름과 날짜를 적습니다. 담당자의 내 작업에 나오고, 저장하면 알림이 갑니다."));
		}

		ContextMenu Inserts()
		{
			var menu = new ContextMenu();
			AutomationProperties.SetName(menu, "본문에 넣기");
			menu.Items.Add(Theme.Item("목차", () => InsertMacro("toc", null)));
			menu.Items.Add(Theme.Item("하위 문서 목록", () => InsertMacro("children", null)));
			menu.Items.Add(Theme.Item("다른 문서의 내용...", () =>
			{
				var page = Dialogs.PickPage(Shell, "문서 넣기", "넣기", Documents, null, p => "넣은 문서는 원본이 바뀌면 함께 바뀌며, 원본을 볼 수 있는 사람에게만 보입니다.");
				if (page != null) InsertMacro("include", page.Id.ToString());
			}));
			return menu;
		}

		void InsertMacro(string name, string page)
		{
			Editor.InsertMacro(name, page);
			macros.Fill(Editor.Box.Document, false);
		}

		// ---- 표 ----

		const int PickRows = 8, PickCols = 10;

		void PickTable()
		{
			var size = Theme.Label("", 13, true);
			var head = Theme.Check("첫 행을 제목으로", true);
			head.Margin = new Thickness(0, 0, 0, 12);
			var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = PickRows, Columns = PickCols, Margin = new Thickness(0, 8, 0, 14), Height = 210 };
			Action<int, int> insert = (rows, cols) =>
			{
				Shell.ClosePanel();
				Editor.Tables.Create(rows, cols, head.IsChecked == true);
				Editor.Box.Focus();
			};
			Action<int, int> mark = (y, x) =>
			{
				for (int i = 0; i < grid.Children.Count; i++) ((Button)grid.Children[i]).Background = i / PickCols <= y && i % PickCols <= x ? Theme.Soft : Theme.Panel;
				size.Text = y < 0 ? "칸을 눌러 크기를 고르세요" : y + 1 + "행 × " + (x + 1) + "열";
			};
			for (int i = 0; i < PickRows * PickCols; i++)
			{
				int y = i / PickCols, x = i % PickCols;
				var cell = Theme.Button("", () => insert(y + 1, x + 1));
				cell.MinWidth = cell.MinHeight = 0;
				cell.Padding = new Thickness();
				cell.Margin = new Thickness(1);
				AutomationProperties.SetName(cell, y + 1 + "행 " + (x + 1) + "열 표 삽입");
				cell.MouseEnter += (s, e) => mark(y, x);
				cell.GotKeyboardFocus += (s, e) => mark(y, x);
				grid.Children.Add(cell);
			}
			grid.MouseLeave += (s, e) => mark(-1, -1);
			mark(-1, -1);
			TextBox rowsBox = Theme.Input("행 수", "1~100", "4"), colsBox = Theme.Input("열 수", "1~24", "3");
			Action typed = () =>
			{
				int rows, cols;
				if (!int.TryParse(rowsBox.Text, out rows) || !int.TryParse(colsBox.Text, out cols) || rows < 1 || rows > 100 || cols < 1 || cols > 24) Dialogs.Message(Shell, "행은 1~100, 열은 1~24로 입력하세요.");
				else insert(rows, cols);
			};
			var custom = new Expander { Header = "크기 직접 입력", Margin = new Thickness(0, 0, 0, 14), Content = Kit.Form(typed, Kit.Labeled("행 수", rowsBox), Kit.Labeled("열 수", colsBox), Theme.Primary("표 삽입", typed)) };
			Kit.Panel(Shell, "표 삽입", size, grid, head, custom, Theme.Button("CSV 파일에서 만들기", () => Shell.Try(OpenCsv)), Theme.Empty("엑셀이나 구글 시트에서 복사한 내용을 본문에 붙여 넣어도 표가 됩니다."));
		}

		void OpenCsv()
		{
			string path = Dialogs.OpenFiles(Shell, "CSV 파일에서 만들기", "표 자료|*.csv;*.tsv;*.txt|모든 파일|*.*", false).FirstOrDefault();
			if (path == null) return;
			byte[] bytes;
			using (var stream = Read(path))
			{
				if (stream.Length > Files.Limit) throw ApiException.BadRequest("파일이 너무 큽니다.");
				bytes = new byte[stream.Length];
				int at = 0, count;
				while ((count = stream.Read(bytes, at, bytes.Length - at)) > 0) at += count;
			}
			var grid = TableGrid.ReadFile(bytes);
			if (grid == null) throw ApiException.BadRequest("내용이 없는 파일입니다.");
			if (Editor.Tables.Create(grid)) Shell.ClosePanel();
		}

		void SaveCsv(string text)
		{
			string name = Regex.Replace(title.Text.Blank() ? "표" : title.Text.Trim(), "[\\\\/:*?\"<>|\\x00-\\x1f]", "_");
			string path = Dialogs.SaveFile(Shell, "CSV로 저장", name + ".csv", "CSV|*.csv");
			if (path == null) return;
			// 엑셀이 한글을 알아보게 BOM 을 붙인다
			try { File.WriteAllText(path, text, new System.Text.UTF8Encoding(true)); }
			catch (IOException e) { Dialogs.Message(Shell, "저장하지 못했습니다.\n" + e.Message); }
			catch (UnauthorizedAccessException e) { Dialogs.Message(Shell, "저장하지 못했습니다.\n" + e.Message); }
		}

		// ---- 찾기 ----

		UIElement Finder()
		{
			find.Width = 260;
			Action<bool> go = back => found.Text = find.Text == "" ? "" : Editor.Find(find.Text, back) ? "" : "찾는 글이 없습니다";
			find.PreviewKeyDown += (s, e) =>
			{
				if (e.Key == Key.Enter) go(Keyboard.Modifiers == ModifierKeys.Shift);
				else if (e.Key == Key.Escape) { findBar.Visibility = Visibility.Collapsed; Editor.Box.Focus(); }
				else return;
				e.Handled = true;
			};
			var row = Theme.Row(find, Theme.Button("다음", () => go(false)), Theme.Button("이전", () => go(true)), found, Theme.IconButton("\uE711", "찾기 닫기", () => findBar.Visibility = Visibility.Collapsed, 10));
			return row;
		}

		void Find()
		{
			findBar.Visibility = Visibility.Visible;
			string text = Editor.Quote;
			if (text != "" && !text.Contains("\n")) find.Text = text;
			find.SelectAll();
			Kit.Focus(find);
		}

		/// <summary>댓글을 단 문장을 본문에서 찾아 고른다. 없으면 false</summary>
		public bool FindQuote(string quote)
		{
			Editor.Caret(Editor.Box.Document.ContentStart);
			return Editor.Find(quote.Split('\n')[0].Trim());
		}

		// ---- 너비와 양식 ----

		bool Wide
		{
			get
			{
				object value = Shell.Settings.Get("wide:" + Id);
				return value is bool ? (bool)value : Board != null || Page.Kind == "데이터베이스" || Page.Kind == "화이트보드" || Editor.Box.Document.Blocks.OfType<Table>().Any(t => t.Columns.Count >= 4);
			}
		}

		void Widen(bool toggle = false)
		{
			if (toggle) Shell.Settings.Set("wide:" + Id, !Wide);
			sheet.MaxWidth = Wide ? double.PositiveInfinity : 880;
		}

		/// <summary>종류별 편집기가 있는 문서인지. 프로젝트 보드는 넣을 수 없다</summary>
		public bool Special { get { return kind != null; } }

		void Suggest() { formBar.Visibility = Writable && Page.Kind == "페이지" && board == null && Editor.Blank ? Visibility.Visible : Visibility.Collapsed; }

		UIElement Quick()
		{
			var row = new DockPanel();
			var all = Theme.Flat("모든 템플릿", () => new TemplatePanel(this, false));
			DockPanel.SetDock(all, Dock.Right);
			row.Children.Add(all);
			var list = new StackPanel { Orientation = Orientation.Horizontal };
			list.Children.Add(Gap(Theme.Note("양식")));
			foreach (var pair in new[] { Theme.Option(TemplatePanel.BoardId, "프로젝트 보드"), Theme.Option("page/project-plan", "프로젝트 계획"), Theme.Option("page/meeting", "회의록"), Theme.Option("page/brainstorm", "브레인스토밍") })
			{
				string id = pair.Key;
				list.Children.Add(Theme.Flat(pair.Value, () => Shell.Try(() =>
				{
					var form = id == TemplatePanel.BoardId ? null : Forms.List().First(f => f.Id == id);
					if (form == null) AddBoard();
					else Apply(form.Html, false);
				})));
			}
			row.Children.Add(list);
			return row;
		}

		public void AddBoard()
		{
			if (Special || !Writable) return;
			if (board == null) ShowBoard(new List<object>());
			Suggest();
			Widen();
			Touch();
		}

		/// <summary>양식의 {{이름}} 자리를 채운다. 오늘, 작성자, 제목, 공간은 저절로 채우고 나머지는 묻는다. 취소하면 null</summary>
		string Filled(string html)
		{
			var root = Shell.Index.Root(Id);
			var values = new Dictionary<string, string>
			{
				{ "오늘", Clock.Today() }, { "작성자", Shell.Session.User.Name }, { "제목", title.Text == "" ? "제목 없음" : title.Text }, { "공간", root == null ? "" : PageIndex.Name(root) }
			};
			var fields = Variable.Matches(html).Cast<Match>().Select(m => Html.Decode(m.Groups[1].Value)).Distinct().Where(n => !values.ContainsKey(n)).Select(n => new Field(n)).ToArray();
			if (fields.Length > 0 && !Dialogs.Form(Shell, "양식 내용", "양식 넣기", null, null, fields)) return null;
			foreach (var field in fields) values[field.Label] = field.Value.Trim();
			return Variable.Replace(html, m => Html.Escape(values[Html.Decode(m.Groups[1].Value)]));
		}

		/// <summary>양식을 본문에 넣는다. 블록 양식은 커서 아래, 페이지 양식은 끝에 넣는다</summary>
		public void Apply(string html, bool block)
		{
			if (!Writable) return;
			html = Filled(Sanitizer.Clean(html));
			if (html == null) return;
			Editor.Insert(html, block);
			macros.Fill(Editor.Box.Document, true);
			Widen();
			Shell.ClosePanel();
			Editor.Box.Focus();
		}

		// ---- 인쇄 ----

		/// <summary>종이에 맞춘 문서. 할 일의 네모와 행 번호는 글자로 넣는다</summary>
		public FlowDocument Paper(double width, double height)
		{
			const double Edge = 56;
			double room = width - Edge * 2;
			var document = new FlowDocument { PageWidth = width, PageHeight = height, PagePadding = new Thickness(Edge), ColumnWidth = double.PositiveInfinity, FontFamily = Theme.Font, FontSize = 14, LineHeight = 24, Foreground = Theme.Text };
			document.Blocks.Add(new Paragraph(new Run(title.Text == "" ? "제목 없음" : title.Text)) { FontSize = 26, LineHeight = 38, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
			document.Blocks.Add(new Paragraph(new Run((Page.Author ?? "미상") + "　·　" + updated.Text)) { FontSize = 11, Foreground = Theme.Muted, Margin = new Thickness(0, 0, 0, 18) });
			// 고치는 단추가 나오지 않게 읽기 전용으로 다시 그린다
			foreach (string name in new[] { kind == null ? null : Page.Kind, board == null ? null : "board" }.Where(n => n != null))
			{
				var host = KindEditor.Make(Shell, name);
				host.Load(Page, name == "board" || board == null ? Board : null, true);
				host.Measure(new Size(room, double.PositiveInfinity));
				host.Arrange(new Rect(0, 0, room, Math.Max(1, host.DesiredSize.Height)));
				host.UpdateLayout();
				var picture = new RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth * 2), (int)Math.Ceiling(host.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
				var drawing = new DrawingVisual();
				using (var draw = drawing.RenderOpen()) draw.DrawRectangle(new VisualBrush(host), null, new Rect(0, 0, host.ActualWidth, host.ActualHeight));
				picture.Render(drawing);
				document.Blocks.Add(new BlockUIContainer(new Image { Source = picture, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = room, MaxHeight = height - Edge * 2 - 120, HorizontalAlignment = HorizontalAlignment.Left }) { Margin = new Thickness(0, 0, 0, 16) });
			}
			var body = new FlowReader { Picture = macros.Picture, Macro = macros.Make, Paper = true }.Read(Editor.Html);
			document.Blocks.AddRange(body);
			macros.Fill(document, true);
			foreach (var table in body.OfType<Table>())
			{
				// 넓은 표도 종이 너비에 맞춘다
				var widths = DIMDesk.Editor.Columns(table, room);
				double scale = Math.Min(1, (room - 1) / widths.Sum());
				for (int i = 0; i < widths.Length && i < table.Columns.Count; i++) table.Columns[i].Width = new GridLength(widths[i] * scale);
			}
			foreach (var image in body.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<InlineUIContainer>()).Select(c => c.Child).OfType<FrameworkElement>())
			{
				image.MaxWidth = room;
				image.MaxHeight = height - Edge * 2 - 40;
			}
			if (attachments.Count > 0) document.Blocks.Add(new Paragraph(new Run("첨부파일 " + attachments.Count + "\n" + string.Join("\n", attachments.Select(f => f.Name)))) { FontSize = 12, LineHeight = 20, Margin = new Thickness(0, 24, 0, 0) });
			return document;
		}

		void Print()
		{
			var dialog = new PrintDialog();
			if (!Dialogs.Print(dialog)) return;
			var document = Paper(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
			try { dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, title.Text == "" ? "제목 없음" : title.Text); }
			catch (System.Printing.PrintSystemException e) { Dialogs.Message(Shell, "인쇄하지 못했습니다.\n" + e.Message); }
		}
	}
}
