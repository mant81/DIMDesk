using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace DIMDesk
{
	/// <summary>Windows 에 들어 있는 SQLite</summary>
	static class Native
	{
		const string Dll = "winsqlite3.dll";
		const CallingConvention Call = CallingConvention.StdCall;

		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_close_v2(IntPtr db);
		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_busy_timeout(IntPtr db, int ms);
		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_prepare16_v2(IntPtr db, IntPtr sql, int bytes, out IntPtr statement, out IntPtr tail);
		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_step(IntPtr statement);
		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_finalize(IntPtr statement);
		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);
		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_bind_null(IntPtr statement, int index);
		[DllImport(Dll, CallingConvention = Call, CharSet = CharSet.Unicode)] public static extern int sqlite3_bind_text16(IntPtr statement, int index, string value, int bytes, IntPtr destructor);
		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_column_count(IntPtr statement);
		[DllImport(Dll, CallingConvention = Call)] public static extern IntPtr sqlite3_column_name16(IntPtr statement, int index);
		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_column_type(IntPtr statement, int index);
		[DllImport(Dll, CallingConvention = Call)] public static extern long sqlite3_column_int64(IntPtr statement, int index);
		[DllImport(Dll, CallingConvention = Call)] public static extern double sqlite3_column_double(IntPtr statement, int index);
		[DllImport(Dll, CallingConvention = Call)] public static extern IntPtr sqlite3_column_text16(IntPtr statement, int index);
		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_column_bytes16(IntPtr statement, int index);
		[DllImport(Dll, CallingConvention = Call)] public static extern IntPtr sqlite3_errmsg16(IntPtr db);
		[DllImport(Dll, CallingConvention = Call)] public static extern int sqlite3_changes(IntPtr db);
		[DllImport(Dll, CallingConvention = Call)] public static extern long sqlite3_last_insert_rowid(IntPtr db);
	}

	class DbException : Exception
	{
		public readonly int Code;
		public DbException(int code, string message) : base("SQLite " + code + ": " + message) { Code = code; }
	}

	/// <summary>연결 하나. 한 번에 한 스레드만 쓴다</summary>
	sealed class Db : IDisposable
	{
		const int Row = 100, Done = 101;
		static readonly IntPtr Copy = new IntPtr(-1);
		static readonly Dictionary<Type, Dictionary<string, PropertyInfo>> Shapes = new Dictionary<Type, Dictionary<string, PropertyInfo>>();

		IntPtr handle;
		bool inside;
		List<Action> afterCommit;

		public Db(string file)
		{
			// 읽기와 쓰기, 없으면 만들기
			int code = Native.sqlite3_open_v2(Encoding.UTF8.GetBytes(file + "\0"), out handle, 2 | 4, IntPtr.Zero);
			if (code != 0)
			{
				var error = Error(code);
				Dispose();
				throw error;
			}
			Native.sqlite3_busy_timeout(handle, 30000);
			if (file != ":memory:")
			{
				Rows("pragma journal_mode=wal");
				// 저장했다고 답한 내용은 전원이 꺼져도 남긴다
				Execute("pragma synchronous=full");
			}
		}

		DbException Error(int code)
		{
			return new DbException(code, handle == IntPtr.Zero ? "DB 를 열 수 없습니다" : Marshal.PtrToStringUni(Native.sqlite3_errmsg16(handle)));
		}

		public void Dispose()
		{
			if (handle != IntPtr.Zero) Native.sqlite3_close_v2(handle);
			handle = IntPtr.Zero;
		}

		/// <summary>이미 트랜잭션 안이면 그 안에서 실행한다. 읽기는 한 시점의 내용을 본다</summary>
		public T Transaction<T>(bool write, Func<T> job)
		{
			if (inside) return job();
			Execute(write ? "begin immediate" : "begin");
			inside = true;
			afterCommit = new List<Action>();
			T result;
			try
			{
				result = job();
				Execute("commit");
			}
			catch
			{
				inside = false;
				try { Execute("rollback"); }
				catch (DbException) { }
				throw;
			}
			inside = false;
			foreach (var action in afterCommit) action();
			return result;
		}

		/// <summary>확정된 뒤에 할 일. 되돌아가면 하지 않는다</summary>
		public void AfterCommit(Action action)
		{
			if (inside) afterCommit.Add(action);
			else action();
		}

		/// <summary>파일이 상했는지 본다. 괜찮으면 null, 아니면 SQLite 가 알려 준 이유</summary>
		public string Check()
		{
			var found = Column<string>("pragma quick_check(20)");
			return found.Count == 1 && found[0] == "ok" ? null : string.Join("; ", found).Cut(500);
		}

		/// <summary>세미콜론으로 나눈 여러 문장</summary>
		public void Script(string sql)
		{
			IntPtr start = Marshal.StringToHGlobalUni(sql);
			try
			{
				IntPtr at = start;
				while (Marshal.ReadInt16(at) != 0)
				{
					IntPtr statement, tail;
					Check(Native.sqlite3_prepare16_v2(handle, at, -1, out statement, out tail));
					if (statement != IntPtr.Zero)
					{
						int code = Native.sqlite3_step(statement);
						Native.sqlite3_finalize(statement);
						if (code != Row && code != Done) throw Error(code);
					}
					at = tail;
				}
			}
			finally { Marshal.FreeHGlobal(start); }
		}

		void Check(int code)
		{
			if (code != 0) throw Error(code);
		}

		void Run(string sql, object[] args, Action<IntPtr> row)
		{
			IntPtr text = Marshal.StringToHGlobalUni(sql), statement = IntPtr.Zero, tail;
			var watch = Logs.SqlOn ? System.Diagnostics.Stopwatch.StartNew() : null;
			long rows = 0;
			try
			{
				Check(Native.sqlite3_prepare16_v2(handle, text, -1, out statement, out tail));
				for (int i = 0; i < args.Length; i++) Check(Bind(statement, i + 1, args[i]));
				int code;
				while ((code = Native.sqlite3_step(statement)) == Row)
				{
					rows++;
					if (row != null) row(statement);
				}
				if (code != Done) throw Error(code);
				if (watch != null) Logs.Sql(sql, args.Length, Reads(sql) ? rows : Native.sqlite3_changes(handle), watch.ElapsedMilliseconds);
			}
			catch (DbException e)
			{
				// 어느 문장에서 났는지 남긴다
				Logs.Error("Db", System.Text.RegularExpressions.Regex.Replace(sql, @"\s+", " ").Trim() + " [값 " + args.Length + "개]", e.Message);
				throw;
			}
			finally
			{
				if (statement != IntPtr.Zero) Native.sqlite3_finalize(statement);
				Marshal.FreeHGlobal(text);
			}
		}

		/// <summary>읽기만 하는 문장인지. 로그에 읽은 행 수와 바뀐 행 수 가운데 무엇을 적을지 정한다</summary>
		static bool Reads(string sql)
		{
			string start = sql.TrimStart();
			return start.StartsWith("select", StringComparison.OrdinalIgnoreCase) || start.StartsWith("pragma", StringComparison.OrdinalIgnoreCase)
				|| start.StartsWith("begin", StringComparison.OrdinalIgnoreCase) || start.StartsWith("commit", StringComparison.OrdinalIgnoreCase) || start.StartsWith("rollback", StringComparison.OrdinalIgnoreCase);
		}

		static int Bind(IntPtr statement, int index, object value)
		{
			if (value == null) return Native.sqlite3_bind_null(statement, index);
			if (value is bool) return Native.sqlite3_bind_int64(statement, index, (bool)value ? 1 : 0);
			if (value is long || value is int) return Native.sqlite3_bind_int64(statement, index, Convert.ToInt64(value));
			string text = value is DateTime ? Clock.Text((DateTime)value) : Convert.ToString(value, CultureInfo.InvariantCulture);
			return Native.sqlite3_bind_text16(statement, index, text, text.Length * 2, Copy);
		}

		static object Value(IntPtr statement, int index)
		{
			switch (Native.sqlite3_column_type(statement, index))
			{
				case 1: return Native.sqlite3_column_int64(statement, index);
				case 2: return Native.sqlite3_column_double(statement, index);
				case 5: return null;
				default:
					IntPtr text = Native.sqlite3_column_text16(statement, index);
					return Marshal.PtrToStringUni(text, Native.sqlite3_column_bytes16(statement, index) / 2);
			}
		}

		static string[] Names(IntPtr statement)
		{
			var names = new string[Native.sqlite3_column_count(statement)];
			for (int i = 0; i < names.Length; i++) names[i] = Marshal.PtrToStringUni(Native.sqlite3_column_name16(statement, i));
			return names;
		}

		/// <summary>바뀐 행 수</summary>
		public int Execute(string sql, params object[] args)
		{
			Run(sql, args, null);
			return Native.sqlite3_changes(handle);
		}

		/// <summary>새로 만든 행의 번호</summary>
		public long Insert(string sql, params object[] args)
		{
			Run(sql, args, null);
			return Native.sqlite3_last_insert_rowid(handle);
		}

		public void Each(string sql, Action<Dictionary<string, object>> job, params object[] args)
		{
			string[] names = null;
			Run(sql, args, s =>
			{
				if (names == null) names = Names(s);
				var row = new Dictionary<string, object>();
				for (int i = 0; i < names.Length; i++) row[names[i]] = Value(s, i);
				job(row);
			});
		}

		public List<Dictionary<string, object>> Rows(string sql, params object[] args)
		{
			var rows = new List<Dictionary<string, object>>();
			Each(sql, rows.Add, args);
			return rows;
		}

		/// <summary>첫 열만 읽는다</summary>
		public List<T> Column<T>(string sql, params object[] args)
		{
			var list = new List<T>();
			Run(sql, args, s => list.Add((T)To(Value(s, 0), typeof(T))));
			return list;
		}

		public T Scalar<T>(string sql, params object[] args)
		{
			return Column<T>(sql, args).FirstOrDefault();
		}

		public T One<T>(string sql, params object[] args) where T : class, new()
		{
			return Query<T>(sql, args).FirstOrDefault();
		}

		/// <summary>열 이름의 밑줄을 뺀 것과 같은 이름의 속성에 넣는다</summary>
		public List<T> Query<T>(string sql, params object[] args) where T : class, new()
		{
			var shape = Shape(typeof(T));
			PropertyInfo[] targets = null;
			var list = new List<T>();
			Run(sql, args, s =>
			{
				if (targets == null)
				{
					targets = Names(s).Select(n =>
					{
						PropertyInfo p;
						return shape.TryGetValue(n.Replace("_", ""), out p) ? p : null;
					}).ToArray();
				}
				var item = new T();
				for (int i = 0; i < targets.Length; i++)
				{
					if (targets[i] != null) targets[i].SetValue(item, To(Value(s, i), targets[i].PropertyType), null);
				}
				list.Add(item);
			});
			return list;
		}

		static Dictionary<string, PropertyInfo> Shape(Type type)
		{
			lock (Shapes)
			{
				Dictionary<string, PropertyInfo> shape;
				if (!Shapes.TryGetValue(type, out shape))
				{
					Shapes[type] = shape = type.GetProperties().Where(p => p.CanWrite).ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
				}
				return shape;
			}
		}

		static object To(object value, Type type)
		{
			if (value == null) return type.IsValueType && Nullable.GetUnderlyingType(type) == null ? Activator.CreateInstance(type) : null;
			type = Nullable.GetUnderlyingType(type) ?? type;
			if (type == typeof(object) || type.IsInstanceOfType(value)) return value;
			if (type == typeof(DateTime)) return Clock.Parse((string)value);
			if (type.IsEnum) return Enum.Parse(type, (string)value);
			return Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
		}

		/// <summary>in (...) 에 넣는 번호 목록. 숫자뿐이라 글자를 끼워 넣을 수 없다</summary>
		public static string In(IEnumerable<long> ids)
		{
			return "(" + string.Join(",", ids) + ")";
		}
	}

	/// <summary>DB 와 서비스의 시각은 모두 UTC 다. 화면에 보일 때만 Local 로 바꾼다</summary>
	static class Clock
	{
		const string Format = "yyyy-MM-ddTHH:mm:ss.fff";
		static TimeZoneInfo chosen;

		/// <summary>설정에서 고른 타임존. DB 는 DIMPage 와 구조가 같아야 해서 파일에 둔다</summary>
		static string ZoneFile { get { return Path.Combine(Paths.Data, "timezone.txt"); } }

		/// <summary>고르지 않았으면 Windows 의 타임존</summary>
		public static TimeZoneInfo Zone { get { return chosen ?? TimeZoneInfo.Local; } }

		/// <summary>고른 타임존의 id. Windows 를 따르면 빈 글자</summary>
		public static string Chosen { get { return chosen == null ? "" : chosen.Id; } }

		public static void Choose(string id)
		{
			var next = id == "" ? null : TimeZoneInfo.FindSystemTimeZoneById(id);
			if (next == null) File.Delete(ZoneFile);
			else File.WriteAllText(ZoneFile, next.Id);
			chosen = next;
		}

		/// <summary>데이터 폴더에 저장한 선택을 읽는다. 없거나 이 PC 가 모르는 이름이면 Windows 를 따른다</summary>
		public static void LoadZone() { chosen = File.Exists(ZoneFile) ? Find(File.ReadAllText(ZoneFile)) : null; }

		public static TimeZoneInfo Find(string id)
		{
			try { return TimeZoneInfo.FindSystemTimeZoneById(id.Trim()); }
			catch (TimeZoneNotFoundException) { return null; }
			catch (InvalidTimeZoneException) { return null; }
		}

		public static DateTime Local(DateTime utc, TimeZoneInfo zone = null)
		{
			return new DateTime(utc.Ticks + (zone ?? Zone).GetUtcOffset(new DateTime(utc.Ticks, DateTimeKind.Utc)).Ticks);
		}

		/// <summary>서머타임이 시작되어 없는 시각도 오류 없이 바꾼다</summary>
		public static DateTime Utc(DateTime local, TimeZoneInfo zone = null)
		{
			local = new DateTime(local.Ticks);
			return local - (zone ?? Zone).GetUtcOffset(local);
		}

		/// <summary>고른 타임존의 오늘</summary>
		public static string Today() { return Local(Now()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

		public static DateTime Now()
		{
			var now = DateTime.UtcNow;
			return new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond);
		}

		public static string Text(DateTime time)
		{
			return time.ToString(Format, CultureInfo.InvariantCulture);
		}

		public static DateTime Parse(string text)
		{
			return DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.None);
		}
	}

	/// <summary>연결을 빌려주고 지금 스레드의 연결과 사용자를 기억한다</summary>
	static class Work
	{
		static readonly Stack<Db> Idle = new Stack<Db>();
		static string file;
		[ThreadStatic] static Db db;
		/// <summary>로그인한 사용자의 아이디. 뒤에서 도는 일이면 null</summary>
		[ThreadStatic] public static string LoginId;

		public static Db Db { get { return db; } }

		/// <summary>처음이면 표를 만든다</summary>
		public static void Open(string path)
		{
			file = path;
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			Clock.LoadZone();
			Use(() => db.Transaction(true, () =>
			{
				if (db.Scalar<long>("select count(*) from sqlite_master where name = 'page'") == 0)
				{
					db.Script(Assets.Text("schema.sql"));
					db.Execute("pragma user_version = 1");
				}
				else if (db.Scalar<long>("pragma user_version") == 0)
				{
					// 처음에는 이 PC 의 시각으로 저장했다. 한 번만 UTC 로 바꾼다
					Backups.Shift(db, time => Clock.Utc(time, TimeZoneInfo.Local));
					db.Execute("pragma user_version = 1");
				}
				return 0;
			}));
		}

		/// <summary>이 스레드에 연결을 붙이고 실행한다</summary>
		public static T Use<T>(Func<T> job)
		{
			if (db != null) return job();
			lock (Idle) db = Idle.Count > 0 ? Idle.Pop() : null;
			if (db == null) db = new Db(file);
			bool ok = false;
			try
			{
				T result = job();
				ok = true;
				return result;
			}
			catch (ApiException)
			{
				ok = true;
				throw;
			}
			finally
			{
				// 알 수 없는 오류가 난 연결은 다시 쓰지 않는다
				if (ok) lock (Idle) Idle.Push(db);
				else db.Dispose();
				db = null;
			}
		}

		public static T Read<T>(Func<T> job)
		{
			return Use(() => db.Transaction(false, job));
		}

		public static T Write<T>(Func<T> job)
		{
			return Use(() => db.Transaction(true, job));
		}

		public static void Write(Action job)
		{
			Write(() => { job(); return 0; });
		}

		public static void Close()
		{
			lock (Idle) while (Idle.Count > 0) Idle.Pop().Dispose();
		}
	}
}
