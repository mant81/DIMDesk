using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

[assembly: AssemblyTitle("DIMDesk")]
[assembly: AssemblyProduct("DIMDesk")]
[assembly: AssemblyVersion("1.0.0.0")]
// 이 표시가 있어야 모니터마다 다른 배율과 최신 화면 읽기 기능이 켜진다
[assembly: TargetFramework(".NETFramework,Version=v4.8.1", FrameworkDisplayName = ".NET Framework 4.8.1")]

namespace DIMDesk
{
	static class Program
	{
		static readonly TimeSpan SendEvery = TimeSpan.FromSeconds(5);
		static Application app;
		static Login login;
		static bool failing;

		[DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);

		[STAThread]
		static int Main(string[] args)
		{
			string option = args.Length > 0 ? args[0] : "";
			// 사용자의 자료로는 테스트하지 않는다
			if ((option == "--self-test" || option == "--capture") && Environment.GetEnvironmentVariable("DIMDESK_DATA").Blank())
				Environment.SetEnvironmentVariable("DIMDESK_DATA", Path.Combine(Path.GetTempPath(), "DIMDesk" + option));
			if (option == "--self-test") return Quietly("self-test", () => SelfTest.Run(args.Length > 1 ? args[1] : null));
			if (option == "--capture" && args.Length > 1) return Quietly("capture", () => Capture.Run(args[1]));
			if (option == "--restore" && args.Length > 1) return Quietly("restore", () => RestoreInto(args[1]));
			return Start();
		}

		/// <summary>창을 하나도 띄우지 않고 실행한다. 오류는 데이터 폴더의 logs 와 종료 코드로 알린다</summary>
		static int Quietly(string name, Func<int> job)
		{
			Dialogs.Quiet = true;
			// 테스트에서 데이터 폴더를 바꾸므로 처음 것에 계속 적는다
			Logs.Pin();
			// 테스트는 SQL 을 수십만 번 실행한다. 화면 이동과 SQL 은 적지 않는다
			Logs.Verbose = false;
			Logs.Write("--" + name + " 시작");
			// 밖에서 강제로 끄면 이 줄이 남지 않는다. 스스로 끝났는지 로그로 가릴 수 있다
			AppDomain.CurrentDomain.ProcessExit += (s, e) => Logs.Write("--" + name + " 끝, 종료 코드 " + Environment.ExitCode);
			// 다른 스레드의 오류로 Windows 의 오류 창이 뜨지 않게 바로 끝낸다
			AppDomain.CurrentDomain.UnhandledException += (s, e) =>
			{
				Logs.Error("DIMDesk", "--" + name + " 처리하지 못한 오류", e.ExceptionObject);
				Environment.Exit(1);
			};
			try { return Environment.ExitCode = job(); }
			catch (Exception e)
			{
				Logs.Error("DIMDesk", "--" + name + " 실패", e);
				return Environment.ExitCode = 1;
			}
		}

		static Mutex Only(out bool created) { return new Mutex(true, @"Local\" + LockName, out created); }

		/// <summary>데이터 폴더마다 하나만 켠다</summary>
		static string LockName { get { return "DIMDesk-" + Passwords.Sha256(Paths.Data.ToLowerInvariant()).Substring(0, 16); } }

		static int RestoreInto(string file)
		{
			bool created;
			using (Only(out created))
			{
				if (!created) throw new InvalidOperationException("이 데이터 폴더를 쓰는 DIMDesk 가 켜져 있습니다. 끈 뒤에 복구하세요.");
				Work.Open(Paths.Database);
				Restore(file);
				Work.Close();
				Logs.Write("복구했습니다: " + Path.GetFileName(file));
				return 0;
			}
		}

		/// <summary>화면 없이도 쓰는 준비. 테스트와 그리기도 부른다</summary>
		internal static Application MakeApp()
		{
			app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
			Theme.Install(app);
			return app;
		}

		static int Start()
		{
			bool created;
			using (var only = Only(out created))
			using (var call = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + LockName + "-show"))
			{
				if (!created)
				{
					AllowSetForegroundWindow(-1);
					call.Set();
					return 0;
				}
				MakeApp();
				app.DispatcherUnhandledException += (s, e) =>
				{
					e.Handled = true;
					Fail(e.Exception);
				};
				AppDomain.CurrentDomain.UnhandledException += (s, e) =>
				{
					// 다른 스레드의 오류면 프로그램이 곧 꺼진다. 화면 스레드에서 초안을 남긴다
					var error = e.ExceptionObject as Exception ?? new Exception("알 수 없는 오류");
					if (app.Dispatcher.CheckAccess()) Fail(error);
					else app.Dispatcher.Invoke(new Action(() => Fail(error)), TimeSpan.FromSeconds(30));
				};
				try
				{
					Paths.Adopt();
					Work.Open(Paths.Database);
					Logs.Write("시작 " + Assembly.GetExecutingAssembly().GetName().Version + ", 자료 폴더 " + Paths.Data);
					Logs.Clean();
				}
				catch (Exception e)
				{
					Log(e);
					Dialogs.Message(null, "데이터를 열 수 없습니다.\n" + e.Message + "\n\n데이터 폴더: " + Paths.Data);
					return 1;
				}
				ThreadPool.RegisterWaitForSingleObject(call, (s, late) => app.Dispatcher.BeginInvoke(new Action(Forward)), null, Timeout.Infinite, false);
				new Thread(Jobs) { IsBackground = true, Name = "뒤에서 도는 일" }.Start();
				app.Startup += (s, e) =>
				{
					var session = SavedLogin.Resume();
					if (session != null) Show(session, true);
					else SignIn(true);
				};
				app.SessionEnding += (s, e) => { foreach (var shell in Shell.All.ToList()) shell.Close(); };
				app.Run();
				Work.Close();
				Logs.Write("종료");
				GC.KeepAlive(only);
				return 0;
			}
		}

		/// <summary>빈 DB 에만 된다</summary>
		public static void Restore(string file)
		{
			Work.Write(() => Backups.Restore(Path.GetFullPath(file)));
		}

		/// <summary>웹훅과 날마다 하는 정리</summary>
		static void Jobs()
		{
			// 켤 때 한 번 자료 파일을 검사한다
			try
			{
				string damage = Nightly.Damage();
				if (damage != null) Warn("자료 파일(dimdesk.db)에 이상이 있습니다.\n지금 있는 백업을 다른 곳에 복사해 두고 백업에서 복구하세요.\n\n" + damage);
			}
			catch (Exception e) { Log(e); }
			for (;; Thread.Sleep(SendEvery))
			{
				// 여기서 실패해도 쓰던 화면을 방해하지 않고 다음에 다시 한다. 하나가 실패해도 다른 것은 한다
				try { using (Logs.Mute()) WebhookSender.Send(); }
				catch (Exception e) { Log(e); }
				try
				{
					if (Nightly.RunIfDue())
					{
						Logs.Write("날마다 하는 정리를 마쳤습니다");
						Logs.Clean();
					}
				}
				catch (HealthException e)
				{
					Log(e);
					Warn(e.Message);
				}
				catch (Exception e) { Log(e); }
			}
		}

		/// <summary>뒤에서 도는 일이 사용자에게 알릴 것</summary>
		static void Warn(string text)
		{
			app.Dispatcher.BeginInvoke(new Action(() => Dialogs.Message(Active(), text)));
		}

		/// <summary>로그인 창을 띄운다. 취소했고 열린 창이 없으면 끝낸다</summary>
		public static void SignIn(bool restore)
		{
			if (login != null)
			{
				login.Activate();
				return;
			}
			login = new Login(restore);
			Dialogs.Show(login);
			var session = login.Result;
			login = null;
			if (session != null) Show(session, restore);
			else if (Shell.All.Count == 0) Exit();
		}

		/// <summary>주 창을 연다. restore 이면 지난번 위치와 탭을 되살린다</summary>
		public static void Show(Session session, bool restore)
		{
			Shell shell = null;
			// 로그인 창이 닫힌 뒤 중지된 계정일 수 있다
			Logs.Info("Login", "로그인 " + session.LoginId);
			try { shell = new Shell(session, restore); }
			catch (ApiException e)
			{
				Dialogs.Message(null, e.Message);
				if (Shell.All.Count == 0) app.Dispatcher.BeginInvoke(new Action(() => SignIn(true)));
				return;
			}
			if (Dialogs.Quiet) return;
			shell.Show();
			shell.Activate();
		}

		public static void Logout(Shell shell)
		{
			leaving = true;
			try { shell.Close(); }
			finally { leaving = false; }
			if (Shell.All.Contains(shell)) return;
			Logs.Info("Login", "로그아웃 " + shell.Session.LoginId);
			SavedLogin.Stop(shell.Session.LoginId);
			SignIn(true);
		}

		static bool leaving;

		/// <summary>중지된 계정의 창을 닫는다</summary>
		public static void Expel(Shell shell, string reason)
		{
			Dialogs.Message(shell, reason);
			Logout(shell);
		}

		public static void Quit()
		{
			foreach (var shell in Shell.All.ToList()) shell.Close();
		}

		/// <summary>주 창이 닫힌 뒤</summary>
		public static void Closed()
		{
			if (Shell.All.Count == 0 && !leaving && login == null) Exit();
		}

		static void Exit() { if (!Dialogs.Quiet) app.Shutdown(); }

		static void Forward()
		{
			Window window = login ?? (Window)(Shell.All.FirstOrDefault(s => s.IsActive) ?? Shell.All.LastOrDefault());
			if (window == null) return;
			if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
			window.Activate();
		}

		/// <summary>처리하지 못한 오류. 열린 문서를 초안으로 남기고 이유를 알린다</summary>
		internal static void Fail(Exception error)
		{
			if (error is ApiException)
			{
				Logs.Warn("DIMDesk", "안내한 오류 " + ((ApiException)error).Status + "\r\n" + error);
				Dialogs.Message(Active(), error.Message);
				return;
			}
			Log(error);
			// 안내하는 동안 같은 오류가 되풀이돼도 창을 쌓지 않는다
			if (failing) return;
			failing = true;
			try
			{
				bool any = Shell.All.Count > 0;
				var lost = Shell.All.ToList().SelectMany(s => s.Rescue()).ToList();
				string documents = lost.Count > 0 ? "\n\n다음 문서는 저장하지 못했습니다. 창을 닫기 전에 내용을 복사해 두세요.\n- " + string.Join("\n- ", lost) : any ? " 열려 있던 문서는 초안으로 저장했습니다." : "";
				Dialogs.Message(Active(), "처리하지 못한 오류가 났습니다." + documents + "\n\n이유: " + (error.InnerException ?? error).Message + "\n자세한 내용: " + Logs.Today);
			}
			finally { failing = false; }
			// 켜는 도중의 오류면 창 없이 프로그램만 남지 않게 끝낸다
			if (Shell.All.Count == 0 && login == null) Exit();
		}

		static Window Active() { return Shell.All.FirstOrDefault(s => s.IsActive) ?? Shell.All.LastOrDefault(); }

		static void Log(Exception error)
		{
			Logs.Error("DIMDesk", "처리하지 못한 오류", error);
		}
	}
}
