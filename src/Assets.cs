using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace DIMDesk
{
	/// <summary>exe 에 넣은 자원. 이름은 res 아래의 경로이며 / 로 나눈다</summary>
	static class Assets
	{
		public static Stream Open(string name)
		{
			var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
			if (stream == null) throw new FileNotFoundException("내장 자원이 없습니다: " + name);
			return stream;
		}

		public static string Text(string name)
		{
			using (var reader = new StreamReader(Open(name))) return reader.ReadToEnd();
		}

		/// <summary>이 글자로 시작하는 자원을 이름 순서로</summary>
		public static List<string> Names(string prefix)
		{
			return Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
				.OrderBy(n => n, StringComparer.Ordinal).ToList();
		}
	}

	/// <summary>자료를 두는 곳</summary>
	static class Paths
	{
		/// <summary>%LOCALAPPDATA%\DIMDesk. 환경 변수로 다른 곳을 정할 수 있다</summary>
		public static string Data
		{
			get
			{
				string folder = Environment.GetEnvironmentVariable("DIMDESK_DATA");
				return string.IsNullOrWhiteSpace(folder) ? InLocal("DIMDesk") : Path.GetFullPath(folder);
			}
		}

		/// <summary>이름이 SoonPage 였을 때의 자료를 이어받는다. 새 폴더가 이미 있거나 위치를 따로 정했으면 하지 않는다</summary>
		public static void Adopt()
		{
			if (Environment.GetEnvironmentVariable("DIMDESK_DATA").Blank())
				Adopt(InLocal("SoonPage"), Data);
		}

		static string InLocal(string name) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name); }

		/// <summary>복사한다. 옛 자료는 그대로 남긴다</summary>
		public static void Adopt(string old, string now)
		{
			string source = Path.Combine(old, "soonpage.db"), part = now + ".part";
			if (Directory.Exists(now) || !File.Exists(source)) return;
			// 옛 프로그램이 켜져 있으면 여기서 멈춘다. 쓰는 중인 DB 를 복사하면 깨질 수 있다
			using (File.Open(source, FileMode.Open, FileAccess.Read, FileShare.None)) { }
			if (Directory.Exists(part)) Directory.Delete(part, true);
			Directory.CreateDirectory(part);
			foreach (string folder in Directory.GetDirectories(old, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(part + folder.Substring(old.Length));
			foreach (string file in Directory.GetFiles(old, "*", SearchOption.AllDirectories))
			{
				string name = file.Substring(old.Length + 1);
				// -wal 파일에 최근 내용이 있을 수 있어 함께 옮긴다
				if (name.StartsWith("soonpage.db", StringComparison.Ordinal)) name = "dimdesk.db" + name.Substring("soonpage.db".Length);
				File.Copy(file, Path.Combine(part, name));
			}
			// 복사하다 꺼져도 다 된 것으로 보이지 않게 마지막에 이름을 바꾼다
			Directory.Move(part, now);
		}

		public static string Files { get { return Path.Combine(Data, "files"); } }
		public static string Backups { get { return Path.Combine(Data, "backups"); } }
		public static string Database { get { return Path.Combine(Data, "dimdesk.db"); } }
	}
}
