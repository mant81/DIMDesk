using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace DIMDesk
{
	/// <summary>테스트 하나. 인수 없는 public 메서드에 붙인다. 메서드마다 클래스를 새로 만들고, DB 는 클래스마다 새것이다</summary>
	[AttributeUsage(AttributeTargets.Method)]
	class TestAttribute : Attribute { }

	class TestResult
	{
		public string Name { get; set; }
		public bool Ok { get; set; }
		public long Ms { get; set; }
		public string Error { get; set; }
	}

	static class TestKit
	{
		/// <summary>테스트를 실행하고 Paths.Data 의 self-test-results.json 에 결과를 쓴다. 실패가 있거나 실행한 것이 없으면 1</summary>
		public static int RunAll(string filter)
		{
			string root = Paths.Data;
			var results = new List<TestResult>();
			foreach (var type in Assembly.GetExecutingAssembly().GetTypes().OrderBy(t => t.Name, StringComparer.Ordinal))
			{
				var tests = type.GetMethods().Where(m => m.IsDefined(typeof(TestAttribute), false))
					.Where(m => filter == null || Name(m).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
				if (tests.Count > 0) RunClass(root, type, tests, results);
			}
			Directory.CreateDirectory(root);
			File.WriteAllText(Path.Combine(root, "self-test-results.json"), Json.Write(results));
			int failed = results.Count(r => !r.Ok);
			foreach (var result in results.Where(r => !r.Ok)) Console.WriteLine("FAIL " + result.Name + "\n" + result.Error);
			Console.WriteLine("tests " + results.Count + ", failed " + failed);
			return failed > 0 || results.Count == 0 ? 1 : 0;
		}

		static string Name(MethodInfo test) { return test.DeclaringType.Name + "." + test.Name; }

		static void RunClass(string root, Type type, List<MethodInfo> tests, List<TestResult> results)
		{
			string folder = Path.Combine(root, "test-" + type.Name + "-" + Guid.NewGuid().ToString("N"));
			Environment.SetEnvironmentVariable("DIMDESK_DATA", folder);
			try
			{
				Work.Open(Paths.Database);
				Work.Write(() => Users.Prepare("root"));
				foreach (var test in tests) results.Add(RunOne(type, test));
			}
			// 준비가 실패해도 오류 창 대신 결과 파일로 알린다
			catch (Exception e) { results.Add(new TestResult { Name = type.Name, Error = e.ToString() }); }
			finally
			{
				Work.Close();
				Environment.SetEnvironmentVariable("DIMDESK_DATA", root);
				try { Directory.Delete(folder, true); }
				// 백신이 잠깐 잡고 있을 수 있다. 남아도 다음 실행에 영향이 없다
				catch (IOException) { }
				catch (UnauthorizedAccessException) { }
			}
		}

		static TestResult RunOne(Type type, MethodInfo test)
		{
			var result = new TestResult { Name = Name(test) };
			var watch = Stopwatch.StartNew();
			Work.LoginId = null;
			// 도중에 멈추면 어느 테스트였는지 로그에 남는다
			Logs.Write("테스트 " + result.Name);
			try
			{
				test.Invoke(Activator.CreateInstance(type), null);
				result.Ok = true;
			}
			catch (TargetInvocationException e)
			{
				result.Error = e.InnerException.ToString();
				Logs.Write("실패 " + result.Name + "\r\n" + result.Error);
			}
			result.Ms = watch.ElapsedMilliseconds;
			return result;
		}
	}

	class TestFailed : Exception
	{
		public TestFailed(string message) : base(message) { }
	}

	static class Assert
	{
		/// <summary>목록은 순서와 값을 비교한다</summary>
		public static void Equal(object expected, object actual, string about = null)
		{
			if (!Same(expected, actual)) throw new TestFailed((about == null ? "" : about + ": ") + "기대 " + Show(expected) + ", 실제 " + Show(actual));
		}

		public static void NotEqual(object unexpected, object actual)
		{
			if (Same(unexpected, actual)) throw new TestFailed("같으면 안 되는 값 " + Show(actual));
		}

		static bool Same(object a, object b)
		{
			if (IsWhole(a) && IsWhole(b)) return Convert.ToInt64(a) == Convert.ToInt64(b);
			if (a is IEnumerable && b is IEnumerable && !(a is string) && !(b is string))
			{
				var left = ((IEnumerable)a).Cast<object>().ToList();
				var right = ((IEnumerable)b).Cast<object>().ToList();
				return left.Count == right.Count && left.Zip(right, Same).All(s => s);
			}
			return object.Equals(a, b);
		}

		static bool IsWhole(object value) { return value is int || value is long; }

		static string Show(object value) { return value == null ? "null" : value is IEnumerable && !(value is string) ? Json.Write(value) : "<" + value + ">"; }

		public static void True(bool value, string about = null)
		{
			if (!value) throw new TestFailed(about ?? "참이어야 합니다");
		}

		public static void False(bool value, string about = null)
		{
			if (value) throw new TestFailed(about ?? "거짓이어야 합니다");
		}

		/// <summary>이 상태 번호의 ApiException 이 나야 한다</summary>
		public static ApiException Fails(int status, Action job, string about = null)
		{
			try { job(); }
			catch (ApiException e)
			{
				Equal(status, e.Status, (about == null ? "" : about + " ") + e.Message);
				return e;
			}
			throw new TestFailed((about == null ? "" : about + ": ") + status + " 오류가 나야 합니다");
		}
	}

	/// <summary>로그인한 사용자 하나. 부를 때마다 트랜잭션 하나를 쓴다</summary>
	class Actor
	{
		static int count;

		public readonly string LoginId;
		public readonly long Id;

		public Actor(string loginId)
		{
			LoginId = loginId;
			Id = Read(() => Users.Current().Id);
		}

		public static Actor Admin() { return new Actor("admin"); }

		/// <summary>새 사용자. space 의 role 을 준다. role 이 null 이면 소속이 없다</summary>
		public static Actor Member(Actor admin, string name, long space, Role? role)
		{
			string loginId = name + ++count;
			var user = admin.Write(() => Users.Create(loginId, name, "pass1234"));
			if (role != null) admin.Write(() => Members.Set(space, user.Id, role));
			return new Actor(loginId);
		}

		/// <summary>트랜잭션 없이 이 사용자로 실행한다</summary>
		public T As<T>(Func<T> job)
		{
			string before = Work.LoginId;
			Work.LoginId = LoginId;
			try { return job(); }
			finally { Work.LoginId = before; }
		}

		public T Read<T>(Func<T> job) { return As(() => Work.Read(job)); }

		public T Write<T>(Func<T> job) { return As(() => Work.Write(job)); }

		public void Write(Action job) { Write(() => { job(); return 0; }); }

		/// <summary>읽기가 이 상태로 실패해야 한다</summary>
		public void Denied<T>(int status, Func<T> job, string about = null) { Assert.Fails(status, () => Read(job), about); }

		/// <summary>쓰기가 이 상태로 실패해야 한다</summary>
		public void Refused(int status, Action job, string about = null) { Assert.Fails(status, () => Write(job), about); }

		public Page Get(long id) { return Read(() => Pages.Get(id)); }

		public long Home() { return Read(() => Pages.Tree()[0].Id); }

		public long Page(long parentId, string title, string kind = null) { return Write(() => Pages.Create(parentId, title, kind)).Id; }

		public Page Put(long id, string title, string content, string board = null)
		{
			return Write(() => Pages.SaveDraft(id, title, content, board == null ? null : Json.Parse(board), Pages.Get(id).Revision));
		}

		public PageVersion Save(long id, string note = null) { return Write(() => Versions.Save(id, Reason.Save, note)); }

		public Attachment Upload(long id, string name, string text) { return Write(() => Files.Upload(id, name, Stream(text))); }

		public List<Attachment> FilesOf(long id) { return Read(() => Files.List(id)); }

		public string Content(string fileId) { return Read(() => File.ReadAllText(Files.Content(Files.Get(fileId)))); }

		public List<PageVersion> History(long id) { return Read(() => Versions.List(id)); }

		public List<Page> Find(string word, long? space = null) { return Read(() => Pages.Search(word, space, null, null)); }

		public List<Notification> Notices() { return Read(() => Notifications.List()); }

		public static Stream Stream(string text) { return new MemoryStream(Encoding.UTF8.GetBytes(text)); }
	}
}
