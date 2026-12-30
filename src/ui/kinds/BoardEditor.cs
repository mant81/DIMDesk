using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;

namespace DIMDesk
{
	/// <summary>보드 칸을 고치는 편집기의 공통 부분. 문서 화면과 값을 주고받을 때는 늘 사본을 쓴다</summary>
	abstract class BoardEditor : KindEditor
	{
		protected readonly Shell Shell;
		protected Page Page;
		protected bool Locked;
		/// <summary>아직 아무것도 넣지 않았으면 null</summary>
		protected object Data;
		string drawn;
		bool composing, waiting;

		protected BoardEditor(Shell shell)
		{
			Shell = shell;
			TextCompositionManager.AddPreviewTextInputStartHandler(this, (s, e) => composing = true);
			TextCompositionManager.AddPreviewTextInputHandler(this, (s, e) => { composing = false; Catch(); });
			LostKeyboardFocus += (s, e) => { composing = false; Catch(); };
		}

		public override object Board { get { return Kit.Copy(Data); } }

		/// <summary>처음 열거나 다른 창에서 고쳤을 때. 열려 있는 입력 양식은 같은 항목을 계속 가리킨다</summary>
		public override void Load(Page page, object board, bool readOnly)
		{
			string next = readOnly + Json.Write(board);
			bool same = drawn != null && Page.Id == page.Id && next == Locked + Json.Write(Data);
			Page = page;
			if (same) return;
			Locked = readOnly;
			Data = Kit.Adopt(Data, Kit.Copy(board));
			drawn = next;
			waiting = true;
			Catch();
		}

		/// <summary>끌고 있거나 한글을 조합하는 동안에는 화면을 갈아 끼우지 않는다</summary>
		protected virtual bool Busy { get { return composing; } }

		/// <summary>미뤄 둔 다시 그리기</summary>
		protected void Catch()
		{
			if (!waiting || Busy) return;
			waiting = false;
			Draw();
		}

		protected abstract void Draw();

		protected static List<object> Items(object node, string name) { return Json.Items(Json.Get(node, name)); }

		/// <summary>항목을 지우기 직전 상태를 이력에 남긴다. 남기지 못했으면 false</summary>
		protected bool KeepHistory()
		{
			if (Deleting != null) return Deleting();
			return Shell.Leave() && Shell.Try(() => Shell.Session.Write(() => { Versions.Save(Page.Id, Reason.BeforeDelete, null); }));
		}

		/// <summary>두 번째 보기(목록, 우선순위, 보드)를 골랐는지. 이 PC 에만 기억한다</summary>
		protected bool Second
		{
			get { return Json.Items(Shell.Settings.Get("lists")).Contains(Page.Id); }
			set
			{
				var ids = Json.Items(Shell.Settings.Get("lists")).Where(id => !Equals(id, Page.Id)).ToList();
				if (value) ids.Add(Page.Id);
				Shell.Settings.Set("lists", ids);
			}
		}

		/// <summary>담당자 칸. 이 문서를 볼 수 있는 사람의 이름을 고르거나 직접 쓴다</summary>
		protected ComboBox OwnerBox(string value)
		{
			var people = new List<KeyValuePair<string, string>>();
			try
			{
				people = Shell.Session.Read(() => Pages.Access(Page.Id)).People.Where(p => p.Role != null && p.UserId != Shell.Session.User.Id)
					.Select(p => Theme.Option(p.Name, p.Name + " (" + p.LoginId + ")")).ToList();
			}
			// 목록이 없어도 직접 쓸 수 있다
			catch (ApiException) { }
			var box = new ComboBox { IsEditable = true, IsTextSearchEnabled = false, DisplayMemberPath = "Value", ItemsSource = people };
			TextSearch.SetTextPath(box, "Key");
			System.Windows.Automation.AutomationProperties.SetName(box, "담당자");
			box.Text = value;
			return box;
		}
	}
}
