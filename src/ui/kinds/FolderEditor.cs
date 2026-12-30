using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DIMDesk
{
	/// <summary>폴더. 하위 문서의 목록이며 저장하는 내용은 없다</summary>
	[Kind("folder")]
	class FolderEditor : BoardEditor
	{
		PageIndex seen;

		public FolderEditor(Shell shell) : base(shell)
		{
			var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
			watch.Tick += (s, e) => { if (Page != null && seen != shell.Index) Draw(); };
			Loaded += (s, e) => watch.Start();
			Unloaded += (s, e) => watch.Stop();
		}

		protected override void Draw()
		{
			seen = Shell.Index;
			var list = seen.Children(Page.Id);
			UIElement table = Theme.Empty("폴더가 비어 있습니다.");
			if (list.Count > 0) table = Kit.Table(new[] { "이름", "종류", "작성자", "마지막 저장" }, new double[] { 4, 1.4, 1.4, 1.6 }, list.Select(p =>
			{
				var page = p;
				var icon = Theme.KindIcon(p.Kind);
				icon.Margin = new Thickness(0, 0, 8, 0);
				var name = Kit.Link(PageIndex.Name(p), () => Shell.Actions.Open(page));
				return new UIElement[] { new DockPanel { Children = { icon, name } }, Theme.Label(p.Kind), Theme.Label(p.Author ?? "미상"), Theme.Label(Theme.Stamp(p.UpdatedAt)) };
			}));
			Button add = null;
			add = Theme.Button("＋ 콘텐츠 추가", () => Shell.Actions.ChooseKind(add, Shell.Index.Find(Page.Id)));
			add.HorizontalAlignment = HorizontalAlignment.Left;
			Content = Theme.Stack(table, Locked ? null : add);
		}
	}
}
