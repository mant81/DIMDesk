using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DIMDesk
{
	/// <summary>
	/// 자료 폴더의 logs 아래에 날마다 파일 하나(2026-12-30.log)로 적는다. 석 달이 지난 파일은 지운다.
	/// 한 줄의 모양은 Spring Boot 와 같다: 날짜 시각 수준 프로세스 --- [스레드] 분류 : 내용.
	/// 파일 이름과 시각은 이 PC 의 시각이다. 적지 못해도 오류를 내지 않는다
	/// </summary>
	static class Logs
	{
		const string NameFormat = "yyyy-MM-dd", Ending = ".log";
		const int KeepMonths = 3;
		static readonly object Gate = new object();
		static readonly int Pid = Process.GetCurrentProcess().Id;
		static readonly Regex Blank = new Regex(@"\s+");
		static string pinned, opened;
		static StreamWriter writer;
		/// <summary>되풀이해 확인하는 일(0.5초마다 하는 변경 확인 등)은 SQL 을 적지 않는다</summary>
		[ThreadStatic] static int muted;

		/// <summary>화면 이동과 SQL 같은 DEBUG 줄을 적을지. 테스트에서는 끈다</summary>
		public static bool Verbose = true;

		public static string Folder { get { return pinned ?? Path.Combine(Paths.Data, "logs"); } }

		/// <summary>오늘 적는 파일</summary>
		public static string Today { get { return Path.Combine(Folder, DateTime.Now.ToString(NameFormat, CultureInfo.InvariantCulture) + Ending); } }

		/// <summary>지금의 자료 폴더에 계속 적는다. 테스트는 자료 폴더를 바꿔 가며 돈다</summary>
		public static void Pin() { pinned = Path.Combine(Paths.Data, "logs"); }

		public static void Info(string category, string text) { Line("INFO", category, text); }

		public static void Warn(string category, string text) { Line("WARN", category, text); }

		public static void Debug(string category, string text) { if (Verbose) Line("DEBUG", category, text); }

		/// <summary>오류와 어디서 났는지(스택)를 함께 적는다</summary>
		public static void Error(string category, string text, object error) { Line("ERROR", category, text + "\r\n" + error); }

		/// <summary>분류 없이 적는 안내</summary>
		public static void Write(string text) { Info("DIMDesk", text); }

		/// <summary>실행한 SQL. 넣은 값은 문서 내용이나 비밀번호일 수 있어 개수만 적는다</summary>
		public static void Sql(string sql, int values, long rows, long ms)
		{
			if (!Verbose || muted > 0) return;
			Line("DEBUG", "Db", Blank.Replace(sql, " ").Trim() + " [값 " + values + "개] -> " + rows + "행, " + ms + " ms");
		}

		public static bool SqlOn { get { return Verbose && muted == 0; } }

		sealed class Muting : IDisposable
		{
			public void Dispose() { muted--; }
		}

		/// <summary>using 으로 감싼 동안 이 스레드의 SQL 을 적지 않는다</summary>
		public static IDisposable Mute()
		{
			muted++;
			return new Muting();
		}

		static void Line(string level, string category, string text)
		{
			try
			{
				lock (Gate)
				{
					string file = Today;
					if (file != opened || writer == null)
					{
						if (writer != null) writer.Dispose();
						writer = null;
						Directory.CreateDirectory(Folder);
						// 켜져 있는 동안에도 다른 프로그램으로 열어 볼 수 있다
						writer = new StreamWriter(new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
						opened = file;
					}
					var thread = Thread.CurrentThread;
					writer.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + level.PadLeft(5) + " " + Pid + " --- ["
						+ (thread.Name ?? "thread-" + thread.ManagedThreadId).PadLeft(12) + "] " + category.PadRight(10) + " : " + text);
				}
			}
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
		}

		/// <summary>석 달이 지난 날의 파일을 지우고 지운 개수를 돌려준다. 이름이 날짜가 아닌 파일은 건드리지 않는다</summary>
		public static int Clean() { return Clean(DateTime.Now); }

		public static int Clean(DateTime now)
		{
			int removed = 0;
			try
			{
				if (!Directory.Exists(Folder)) return 0;
				var oldest = now.Date.AddMonths(-KeepMonths);
				foreach (string file in Directory.GetFiles(Folder, "*" + Ending))
				{
					DateTime day;
					if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), NameFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out day) || day >= oldest) continue;
					File.Delete(file);
					removed++;
				}
			}
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
			return removed;
		}
	}
}
