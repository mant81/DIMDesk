using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;

namespace DIMDesk
{
	/// <summary>화면 이름. 생성자는 (Shell shell, string argument)</summary>
	[AttributeUsage(AttributeTargets.Class)]
	class ViewAttribute : Attribute
	{
		public readonly string Name;
		public ViewAttribute(string name) { Name = name; }
	}

	/// <summary>탭 하나의 화면. 탭을 옮겨도 그대로 남고 닫을 때 버린다(Loaded 와 Unloaded 는 탭을 옮길 때마다 온다)</summary>
	abstract class View : UserControl
	{
		static readonly Dictionary<string, Type> Known = Typed<ViewAttribute>(a => a.Name);

		/// <summary>탭에 보일 이름. 바뀌면 창이 스스로 다시 읽는다</summary>
		public abstract string Title { get; }

		/// <summary>내용을 다시 읽는다. F5 와 Shell.RefreshTab 이 부른다</summary>
		public virtual void Refresh() { }

		/// <summary>탭을 떠나거나 닫기 전. 저장하지 못하면 false</summary>
		public virtual bool Leave() { return true; }

		/// <summary>메뉴와 도구 모음이 부를 명령. 없는 이름은 흐리게 보인다</summary>
		public virtual IDictionary<string, Action> Commands { get { return new Dictionary<string, Action>(); } }

		/// <summary>눌린 상태로 보일 명령인지(즐겨찾기, 열린 댓글 패널 등)</summary>
		public virtual bool IsOn(string command) { return false; }

		/// <summary>탭을 열며 넘긴 값. Open("page:5?comment=12") 이면 "comment=12", Open("page:5?new") 이면 "new"</summary>
		public virtual void Arrive(string query) { }

		/// <summary>처리하지 못한 오류가 났을 때 쓰던 내용을 초안으로 남긴다. 저장하지 못했으면 false 이거나 예외. 창을 띄우지 않는다</summary>
		public virtual bool Rescue() { return Leave(); }

		/// <summary>있는 화면의 이름</summary>
		public static IEnumerable<string> Names { get { return Known.Keys; } }

		/// <summary>없는 이름이면 null</summary>
		public static View Make(Shell shell, string name, string argument)
		{
			Type type;
			return Known.TryGetValue(name, out type) ? (View)Create(type, shell, argument) : null;
		}

		internal static Dictionary<string, Type> Typed<T>(Func<T, string> name) where T : Attribute
		{
			return Assembly.GetExecutingAssembly().GetTypes()
				.SelectMany(t => t.GetCustomAttributes(typeof(T), false).Cast<T>().Select(a => new { Name = name(a), Type = t }))
				.ToDictionary(x => x.Name, x => x.Type);
		}

		/// <summary>생성자 안의 오류를 감싸지 않고 그대로 던진다</summary>
		internal static object Create(Type type, params object[] args)
		{
			try { return Activator.CreateInstance(type, args); }
			catch (TargetInvocationException e)
			{
				System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
				throw;
			}
		}
	}

	/// <summary>보드의 type 이름(whiteboard, database, link) 또는 문서의 종류 이름(화이트보드, 폴더 등). 여러 개 붙일 수 있다</summary>
	[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
	class KindAttribute : Attribute
	{
		public readonly string Name;
		public KindAttribute(string name) { Name = name; }
	}

	/// <summary>종류별 편집기. 생성자는 (Shell shell)</summary>
	abstract class KindEditor : UserControl
	{
		static readonly Dictionary<string, Type> Known = View.Typed<KindAttribute>(a => a.Name);
		static readonly Dictionary<string, string> Types = new Dictionary<string, string>
		{
			{ "화이트보드", "whiteboard" }, { "데이터베이스", "database" }, { "스마트 링크", "link" }, { "폴더", "folder" }
		};

		public abstract void Load(Page page, object board, bool readOnly);
		public abstract object Board { get; }
		public event Action Changed;
		/// <summary>문서 화면이 이 편집기를 뗐다. 보드가 지워졌으니 여기서 고친 것은 저장되지 않는다</summary>
		public bool Dropped { get; set; }
		/// <summary>항목을 지우기 직전에 부른다. 문서 화면이 지금 내용을 '삭제 전' 이력으로 남기고, 남기지 못했으면 false 를 준다. 넣지 않으면 편집기가 직접 남긴다</summary>
		public Func<bool> Deleting { get; set; }
		/// <summary>문서 제목이 비어 있으면 쓸 이름. 문서 화면이 넣는다</summary>
		public Action<string> Naming { get; set; }

		protected void OnChanged()
		{
			if (Changed != null) Changed();
		}

		/// <summary>kind 는 Page.Kind. 따로 쓰는 편집기가 없으면 null</summary>
		public static KindEditor Make(Shell shell, string kind)
		{
			Type type;
			string name;
			if (!Known.TryGetValue(kind, out type) && !(Types.TryGetValue(kind, out name) && Known.TryGetValue(name, out type))) return null;
			return (KindEditor)View.Create(type, shell);
		}
	}
}
