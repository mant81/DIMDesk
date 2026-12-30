using System.Collections.Generic;
using System.Linq;

namespace DIMDesk
{
	class ExtensionState
	{
		public string Name { get; set; }
		public string Description { get; set; }
		public bool Enabled { get; set; }
	}

	/// <summary>
	/// 시스템 관리자가 켜고 끄는 기능. 외부 코드는 올리지 않는다.
	/// 콘텐츠 종류를 끄면 새로 만들 수 없을 뿐, 이미 만든 문서는 그대로 읽고 고친다
	/// </summary>
	static class Extensions
	{
		public const string Webhook = "웹훅";
		const string Off = "off", On = "on";

		class Extension
		{
			public readonly string Name, Description, Setting;
			public Extension(string id, string name, string description)
			{
				Setting = "extension." + id;
				Name = name;
				Description = description;
			}
		}

		static readonly Extension[] All =
		{
			new Extension("blog", Pages.Blog, "새 글을 쓸 수 있습니다"),
			new Extension("whiteboard", "화이트보드", "새 화이트보드를 만들 수 있습니다"),
			new Extension("database", "데이터베이스", "새 데이터베이스를 만들 수 있습니다"),
			new Extension("link", "스마트 링크", "새 스마트 링크를 만들 수 있습니다"),
			new Extension("webhook", Webhook, "변경을 다른 서비스에 알립니다. 끄면 보내지 않은 알림을 버립니다")
		};

		public static List<ExtensionState> List()
		{
			Users.RequireAdmin();
			return All.Select(e => new ExtensionState { Name = e.Name, Description = e.Description, Enabled = Enabled(e) }).ToList();
		}

		/// <summary>화면에서 숨길 기능</summary>
		public static List<string> Disabled() { return All.Where(e => !Enabled(e)).Select(e => e.Name).ToList(); }

		/// <summary>켜고 끄는 대상이 아닌 이름은 늘 켜져 있다</summary>
		public static bool IsOn(string name) { return All.Where(e => e.Name == name).All(Enabled); }

		public static void Require(string name)
		{
			if (!IsOn(name)) throw ApiException.Forbidden("시스템 관리자가 " + name + " 기능을 껐습니다.");
		}

		public static void Change(string name, bool enabled)
		{
			Users.RequireAdmin();
			var target = All.FirstOrDefault(e => e.Name == name);
			if (target == null) throw ApiException.NotFound("없는 기능입니다.");
			if (Enabled(target) == enabled) return;
			Work.Db.Execute("insert or replace into app_setting (name, setting) values (?, ?)", target.Setting, enabled ? On : Off);
			if (name == Webhook && !enabled) Work.Db.Execute("delete from webhook_delivery where status = ?", Webhooks.Pending);
			Audit.Record("기능 변경", name, enabled ? "중지" : "사용", enabled ? "사용" : "중지");
		}

		static bool Enabled(Extension extension) { return Work.Db.Scalar<string>("select setting from app_setting where name = ?", extension.Setting) != Off; }
	}
}
