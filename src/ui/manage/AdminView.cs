using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace DIMDesk
{
	/// <summary>시스템 관리: 통계, 기능, 보존 기간, 백업, 웹훅, 감사 기록</summary>
	[View("admin")]
	class AdminView : View
	{
		static readonly Dictionary<string, string> States = new Dictionary<string, string> { { "PENDING", "대기" }, { "DONE", "보냄" }, { "FAILED", "실패" } };
		const int AuditPage = 100;

		readonly Shell shell;
		readonly bool allowed;
		readonly StackPanel stats = new StackPanel(), extensions = new StackPanel(), backups = new StackPanel(), webhooks = new StackPanel();
		readonly TextBox trashDays = Theme.Input("휴지통 보관 일수"), auditDays = Theme.Input("감사 기록 보관 일수"), backupKeep = Theme.Input("자동 백업을 남길 개수");
		readonly TextBox query = Theme.Input("감사 기록 검색", "사람, 작업, 대상 검색");
		readonly ListView audit = new ListView();
		readonly Button more;
		readonly DispatcherTimer wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };

		public AdminView(Shell shell, string argument)
		{
			this.shell = shell;
			allowed = shell.Session.User.Role == AppUser.Admin;
			if (!allowed)
			{
				Content = Theme.Sheet(Theme.Empty("시스템 관리자만 볼 수 있습니다."));
				return;
			}
			more = Theme.Button("더 보기", () => Audit(true));
			var parts = new Dictionary<string, UIElement>
			{
				{ "통계", Sheet("통계", null, stats) },
				{ "기능 켜고 끄기", Sheet("기능 켜고 끄기", "콘텐츠 종류를 끄면 새로 만들 수 없습니다. 이미 만든 문서는 그대로 읽고 고칠 수 있습니다.", extensions) },
				{ "보존 기간과 자동 백업", Sheet("보존 기간과 자동 백업", "0이면 지우거나 백업하지 않습니다. 날마다 새벽 3시에 먼저 백업하고, 실패하면 아무것도 지우지 않습니다. 그때 꺼져 있었으면 다음에 켤 때 합니다. 지운 문서는 이력과 첨부까지 사라집니다.", RetentionForm()) },
				{ "백업", BackupPart() },
				{ "웹훅", Sheet("웹훅", "팀스페이스의 제한 없는 문서가 바뀌면 주소로 알립니다. 문서 번호만 보내고 제목과 내용은 보내지 않습니다.", webhooks, WebhookForm()) },
				{ "감사 기록", AuditPart() }
			};
			var host = new ContentControl { Focusable = false };
			var menu = new ListBox { ItemsSource = parts.Keys.ToList(), Width = 190, BorderThickness = new Thickness(0, 0, 1, 0), Background = Theme.Window, Padding = new Thickness(8, 14, 8, 8) };
			AutomationProperties.SetName(menu, "관리 항목");
			menu.SelectionChanged += (s, e) => { if (menu.SelectedItem != null) host.Content = parts[(string)menu.SelectedItem]; };
			menu.SelectedIndex = 0;
			Content = new DockPanel { Children = { menu, host } };
			query.TextChanged += (s, e) =>
			{
				wait.Stop();
				wait.Start();
			};
			wait.Tick += (s, e) =>
			{
				wait.Stop();
				Audit(false);
			};
			Refresh();
		}

		public override string Title { get { return "관리"; } }

		public override void Refresh()
		{
			if (!allowed) return;
			var session = shell.Session;
			stats.Children.Clear();
			foreach (var pair in session.Read(() => Admin.Stats())) stats.Children.Add(Parts.Line(Theme.Label(pair.Key), Theme.Label(pair.Value.ToString("N0", CultureInfo.InvariantCulture), 13, true)));
			var settings = session.Read(() => Admin.Settings());
			trashDays.Text = settings.TrashDays.ToString();
			auditDays.Text = settings.AuditDays.ToString();
			backupKeep.Text = settings.BackupKeep.ToString();
			DrawExtensions();
			DrawBackups();
			DrawWebhooks();
			Audit(false);
		}

		static UIElement Sheet(string title, string hint, params UIElement[] parts)
		{
			var body = Theme.Stack(Theme.Heading(title));
			if (hint != null) body.Children.Add(Hint(hint));
			foreach (var part in parts) body.Children.Add(part);
			return Theme.Sheet(body, 760);
		}

		static TextBlock Hint(string text)
		{
			var note = Theme.Note(text);
			note.Margin = new Thickness(0, 0, 0, 14);
			return note;
		}

		bool Save(Action job) { return shell.Try(() => shell.Session.Write(job)); }

		void DrawExtensions()
		{
			extensions.Children.Clear();
			foreach (var state in shell.Session.Read(() => Extensions.List()))
			{
				string name = state.Name;
				var note = Theme.Note(state.Description);
				note.Margin = new Thickness(26, 3, 0, 0);
				extensions.Children.Add(Parts.Line(Theme.Stack(Theme.Check(name, state.Enabled, on =>
				{
					if (Save(() => Extensions.Change(name, on))) Audit(false);
					DrawExtensions();
				}), note)));
			}
		}

		// ---- 보존 기간 ----

		UIElement RetentionForm()
		{
			return Parts.Form(Theme.Primary("저장", () =>
			{
				if (!Save(() => Admin.Save(new AdminSettings { TrashDays = Number(trashDays), AuditDays = Number(auditDays), BackupKeep = Number(backupKeep) }))) return;
				Dialogs.Message(shell, "저장했습니다.");
				Audit(false);
			}), Parts.Named("휴지통 보관 일수", trashDays), Parts.Named("감사 기록 보관 일수(30일 이상)", auditDays), Parts.Named("자동 백업을 남길 개수", backupKeep));
		}

		/// <summary>숫자가 아니면 서비스가 거절할 값을 준다</summary>
		static int Number(TextBox box)
		{
			int value;
			return int.TryParse(box.Text.Trim(), out value) ? value : -1;
		}

		// ---- 백업 ----

		UIElement BackupPart()
		{
			Button create = null;
			create = Theme.Primary("지금 백업", () => Parts.Run(shell, create, "백업하는 중", () => Admin.Backup(), made => DrawBackups()));
			create.HorizontalAlignment = HorizontalAlignment.Left;
			create.Margin = new Thickness(0, 0, 0, 12);
			return Sheet("백업", "문서, 이력, 권한, 첨부를 백업 폴더에 ZIP으로 저장합니다. 검증은 별도의 임시 DB에 되살려 원본과 비교합니다. 개인 문서와 비밀번호 해시도 들어 있으므로 폴더 접근을 관리하세요.\n백업 폴더: " + Paths.Backups, create, backups);
		}

		void DrawBackups()
		{
			var list = shell.Session.Read(() => Admin.BackupList());
			backups.Children.Clear();
			if (list.Count == 0) backups.Children.Add(Theme.Empty("아직 백업이 없습니다."));
			foreach (var backup in list)
			{
				string name = backup.Name;
				var checks = new StackPanel();
				Button verify = null;
				verify = Theme.Button("검증", () => Parts.Run(shell, verify, "백업을 검증하는 중", () => Admin.Verify(name), done => ShowChecks(checks, done)));
				backups.Children.Add(Parts.Line(Theme.Stack(Theme.Label(name), Theme.Note(Theme.Size(backup.Size)), checks), verify));
			}
		}

		static void ShowChecks(StackPanel box, List<Backups.Check> checks)
		{
			var bad = checks.Where(c => !c.Ok).ToList();
			box.Children.Clear();
			box.Children.Add(Parts.Result(bad.Count > 0 ? "다른 항목 " + bad.Count + "개" : "검증 통과 · " + checks.Count + "개 항목이 원본과 같습니다", bad.Count == 0));
			foreach (var check in bad) box.Children.Add(Parts.Result(check.Name + ": 원본 " + check.Expected + ", 복구 " + check.Actual, false));
		}

		// ---- 웹훅 ----

		UIElement WebhookForm()
		{
			var url = Theme.Input("웹훅 주소", "https://");
			var events = new Dictionary<string, CheckBox> { { Webhooks.Published, Theme.Check("문서 저장", true) }, { Webhooks.Deleted, Theme.Check("문서 삭제") }, { Webhooks.Commented, Theme.Check("댓글") } };
			var form = Parts.Form(Theme.Primary("웹훅 추가", () =>
			{
				WebhookCreated made = null;
				if (!Save(() => made = Webhooks.Create(url.Text, events.Where(p => p.Value.IsChecked == true).Select(p => p.Key).ToList()))) return;
				url.Clear();
				foreach (var pair in events) pair.Value.IsChecked = pair.Key == Webhooks.Published;
				DrawWebhooks();
				Audit(false);
				Dialogs.Form(shell, "웹훅 서명 키", "확인", "서명 키입니다. 지금만 볼 수 있으니 받는 서비스에 저장하세요.", null, new Field("서명 키", made.Secret));
			}), Parts.Named("주소", url), Theme.Row(events.Values.ToArray()));
			form.Margin = new Thickness(0, 18, 0, 0);
			return form;
		}

		void DrawWebhooks()
		{
			webhooks.Children.Clear();
			foreach (var detail in shell.Session.Read(() => Webhooks.List()))
			{
				var hook = detail.Webhook;
				var last = detail.Deliveries.FirstOrDefault();
				string state = string.Join(" · ", hook.Enabled ? "사용" : "중지", hook.Events, last == null ? "보낸 적 없음" : "최근 " + States[last.Status] + (last.LastError == null ? "" : " (" + last.LastError + ")"));
				var body = Theme.Stack(Theme.Label(hook.Url), Theme.Note(state));
				if (last != null)
				{
					var lines = new StackPanel { Margin = new Thickness(24, 4, 0, 0) };
					foreach (var d in detail.Deliveries)
						lines.Children.Add(Parts.Result(string.Join(" · ", new[] { Theme.Stamp(d.CreatedAt), d.Event, States[d.Status], "시도 " + d.Attempts + "번", d.LastError }.Where(t => t != null)), d.Status != "FAILED"));
					var fold = Parts.Fold("최근 전송 " + detail.Deliveries.Count + "건", lines);
					fold.Margin = new Thickness(0, 6, 0, 0);
					body.Children.Add(fold);
				}
				webhooks.Children.Add(Parts.Line(body, Theme.Button(hook.Enabled ? "중지" : "사용", () => Change(() => Webhooks.Enable(hook.Id, !hook.Enabled))),
					Theme.Button("삭제", () => { if (Dialogs.Confirm(shell, "웹훅을 삭제할까요? 아직 보내지 않은 알림도 버립니다.")) Change(() => Webhooks.Delete(hook.Id)); })));
			}
		}

		void Change(Action job)
		{
			if (!Save(job)) return;
			DrawWebhooks();
			Audit(false);
		}

		// ---- 감사 기록 ----

		UIElement AuditPart()
		{
			var columns = new GridView();
			foreach (var column in new[] { new object[] { "시각", "When", 122.0 }, new object[] { "사람", "Actor", 80.0 }, new object[] { "작업", "Action", 118.0 }, new object[] { "대상", "Target", 130.0 }, new object[] { "변경 전", "BeforeValue", 130.0 }, new object[] { "변경 후", "AfterValue", 130.0 } })
			{
				var text = new FrameworkElementFactory(typeof(TextBlock));
				text.SetBinding(TextBlock.TextProperty, new Binding((string)column[1]));
				text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
				columns.Columns.Add(new GridViewColumn { Header = column[0], Width = (double)column[2], CellTemplate = new DataTemplate { VisualTree = text } });
			}
			audit.View = columns;
			AutomationProperties.SetName(audit, "감사 기록");
			query.Margin = new Thickness(0, 0, 0, 10);
			query.Width = 340;
			query.HorizontalAlignment = HorizontalAlignment.Left;
			more.HorizontalAlignment = HorizontalAlignment.Left;
			more.Margin = new Thickness(0, 10, 0, 0);
			var title = Theme.Heading("감사 기록");
			var top = Theme.Stack(title, query);
			DockPanel.SetDock(top, Dock.Top);
			DockPanel.SetDock(more, Dock.Bottom);
			return new Border { Background = Theme.Panel, Padding = new Thickness(32, 26, 32, 24), Child = new DockPanel { Children = { top, more, audit } } };
		}

		void Audit(bool next)
		{
			var last = next ? audit.Items.Cast<AuditLog>().LastOrDefault() : null;
			var list = shell.Session.Read(() => Admin.Audit(query.Text, last == null ? (long?)null : last.Id));
			if (!next) audit.Items.Clear();
			foreach (var log in list) audit.Items.Add(log);
			more.Visibility = list.Count < AuditPage ? Visibility.Collapsed : Visibility.Visible;
		}
	}
}
