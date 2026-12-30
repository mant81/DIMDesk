using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace DIMDesk
{
	/// <summary>문서 안의 프로젝트 보드. 상태별 보기와 목록. 보드를 지우면 Board 가 null 이 된다</summary>
	[Kind("board")]
	class TaskBoard : BoardEditor
	{
		public TaskBoard(Shell shell) : base(shell) { }

		List<object> Tasks { get { return Json.Items(Data); } }

		static string Owner(object task) { return Json.Str(task, "owner") == "" ? "담당자 미정" : Json.Str(task, "owner"); }

		static string Due(object task) { return Json.Str(task, "date") == "" ? "기한 미정" : Json.Str(task, "date"); }

		static string Title(object task) { return Json.Str(task, "title") == "" ? "제목 없음" : Json.Str(task, "title"); }

		protected override void Draw()
		{
			if (Data == null)
			{
				Content = null;
				return;
			}
			var tabs = Kit.Tabs("상태별", "목록", Second, second => { Second = second; Draw(); },
				Locked ? null : Theme.Flat("＋ 항목 추가", () => Edit(null, 0)), Locked ? null : Theme.Flat("보드 삭제", Remove));
			UIElement body;
			if (Second)
			{
				body = Kit.Table(new[] { "이름", "상태", "담당자", "기한" }, new double[] { 4, 1.2, 1.6, 1.4 }, Tasks.Select(t =>
				{
					object task = t;
					int phase = Json.Int(t, "status");
					UIElement name = Theme.Label(Title(t));
					if (!Locked) name = Kit.Link(Title(t), () => Edit(task, 0));
					return new[] { name, Theme.Label(phase >= 0 && phase < Kit.Phases.Length ? Kit.Phases[phase] : ""), Theme.Label(Owner(t)), Theme.Label(Due(t)) };
				}));
			}
			else body = Kit.Lanes(Kit.Phases, i => Tasks.Where(t => Json.Int(t, "status") == i), Title, t => Owner(t) + "　·　" + Due(t), Locked, i => Edit(null, i), t => Edit(t, 0), Move);
			Content = Theme.Stack(tabs, body);
		}

		void Finish()
		{
			Shell.ClosePanel();
			Draw();
			OnChanged();
		}

		/// <summary>끄는 사이 다른 사람이 순서를 바꿔도 집은 항목을 옮긴다</summary>
		internal void Move(object task, int status)
		{
			if (Locked || !Tasks.Contains(task)) return;
			((Dictionary<string, object>)task)["status"] = (long)status;
			Finish();
		}

		void Remove()
		{
			if (!Dialogs.Confirm(Shell, "보드와 항목 " + Tasks.Count + "개를 삭제할까요? 저장 이력에서 복원할 수 있습니다.") || !KeepHistory()) return;
			Second = false;
			Data = null;
			Finish();
		}

		/// <summary>입력 양식을 연 사이에 보드가 지워져 문서 화면에서 떨어졌는지. 그대로 고치면 저장되지 않고 사라진다</summary>
		bool Gone()
		{
			if (!Dropped) return false;
			Dialogs.Message(Shell, "다른 사람이 이 보드를 삭제했습니다. 입력한 내용은 저장되지 않았습니다.");
			Shell.ClosePanel();
			return true;
		}

		/// <summary>task 가 null 이면 status 칸에 새로 넣는다</summary>
		void Edit(object task, int status)
		{
			var title = Theme.Input("이름", "", Json.Str(task, "title"));
			var phase = Theme.Select("상태", Kit.Phases.Select((p, i) => Theme.Option(i, p)), (task == null ? status : Json.Int(task, "status")).ToString());
			var owner = OwnerBox(Json.Str(task, "owner"));
			var due = new DateBox("기한", Json.Str(task, "date"));
			var was = Kit.Copy(task);
			Action submit = () =>
			{
				if (title.Text.Blank())
				{
					Dialogs.Message(Shell, "이름을 입력하세요.");
					title.Focus();
					return;
				}
				if (Gone()) return;
				var next = new Dictionary<string, object> { { "title", title.Text.Trim() }, { "status", long.Parse(Theme.Chosen(phase)) }, { "owner", owner.Text.Trim() }, { "date", due.Value } };
				if (task == null) Tasks.Add(next);
				else if (!Tasks.Contains(task))
				{
					Dialogs.Message(Shell, "다른 사람이 이 항목을 삭제했습니다.");
					Shell.ClosePanel();
					return;
				}
				else
				{
					// 창을 연 뒤 순서나 다른 칸이 바뀌었을 수 있다. 내가 고친 칸만 바꾼다
					foreach (var pair in next) if (Json.Str(pair.Value) != Json.Str(was, pair.Key)) ((Dictionary<string, object>)task)[pair.Key] = pair.Value;
				}
				Finish();
			};
			var remove = task == null ? null : Kit.Danger("삭제", () =>
			{
				if (Gone()) return;
				Tasks.Remove(task);
				Finish();
			});
			Kit.Panel(Shell, task == null ? "항목 추가" : "항목 편집", Kit.Form(submit, Kit.Labeled("이름", title), Kit.Labeled("상태", phase), Kit.Labeled("담당자", owner), Kit.Labeled("기한", due),
				Theme.Row(new UIElement[] { Theme.Primary("저장", submit), remove }.Where(b => b != null).ToArray())));
			Kit.Focus(title);
		}
	}
}
