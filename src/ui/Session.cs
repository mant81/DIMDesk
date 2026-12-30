using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;

namespace DIMDesk
{
	/// <summary>로그인한 사용자 하나. 창마다 따로 있어 한 프로그램에서 여러 계정의 창을 열 수 있다</summary>
	class Session
	{
		public readonly string LoginId;
		public AppUser User { get; private set; }

		/// <summary>어느 창이든 자료를 바꾼 뒤. 어느 스레드에서나 온다</summary>
		public static event Action Written;
		/// <summary>뒤에서 하는 일의 안내. 끝나면 null 이 온다</summary>
		public event Action<string> Working;

		Session(AppUser user)
		{
			LoginId = user.LoginId;
			User = user;
		}

		/// <summary>아이디와 비밀번호를 확인한다. 중지한 계정도 같은 말로 거절한다</summary>
		public static Session Login(string loginId, string password)
		{
			var user = Work.Read(() => Users.ByLogin(loginId));
			if (user == null || !Passwords.Matches(password, user.Password) || !user.Enabled) throw ApiException.Unauthorized("아이디 또는 비밀번호가 다릅니다.");
			return new Session(user);
		}

		/// <summary>이름을 바꾼 뒤 다시 읽는다</summary>
		public void Reload() { User = Read(() => Users.Current()); }

		T As<T>(Func<T> job)
		{
			string before = Work.LoginId;
			Work.LoginId = LoginId;
			try { return job(); }
			finally { Work.LoginId = before; }
		}

		public T Read<T>(Func<T> job) { return As(() => Work.Read(job)); }

		public T Write<T>(Func<T> job)
		{
			T result = As(() => Work.Write(job));
			Announce();
			return result;
		}

		public void Write(Action job) { Write(() => { job(); return 0; }); }

		static void Announce()
		{
			var written = Written;
			if (written != null) written();
		}

		/// <summary>
		/// 오래 걸리는 일. 다른 스레드에서 하고 끝나면 화면 스레드에서 done 을 부르거나 오류를 안내한다.
		/// job 전체를 한 트랜잭션으로 묶지 않는다. 묶을 곳은 job 안에서 Read 나 Write 로 감싼다
		/// </summary>
		public void Background<T>(string status, Func<T> job, Action<T> done)
		{
			var screen = Dispatcher.CurrentDispatcher;
			Tell(status);
			ThreadPool.QueueUserWorkItem(_ =>
			{
				T result = default(T);
				Exception error = null;
				try { result = As(() => Work.Use(job)); }
				catch (Exception e) { error = e; }
				screen.BeginInvoke(new Action(() =>
				{
					Tell(null);
					Announce();
					// 화면 스레드에서 다시 던지면 안내와 기록을 한곳에서 한다
					if (error is ApiException) throw new ApiException(((ApiException)error).Status, error.Message);
					if (error != null) throw new InvalidOperationException(error.Message, error);
					if (done != null) done(result);
				}));
			});
		}

		void Tell(string text)
		{
			if (Working != null) Working(text);
		}
	}
}
