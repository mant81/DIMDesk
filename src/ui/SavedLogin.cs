using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DIMDesk
{
	/// <summary>
	/// 이 PC 에 저장한 로그인. 데이터 폴더의 login.dat 하나다.
	/// Windows 가 사용자 계정으로 암호화하므로 다른 Windows 사용자나 다른 PC 에서는 읽을 수 없다
	/// </summary>
	class SavedLogin
	{
		public string LoginId, Password;
		/// <summary>로그인 창에서 고른 자동 로그인</summary>
		public bool Auto;
		/// <summary>로그아웃한 뒤. 다시 로그인할 때까지 저절로 들어가지 않는다</summary>
		public bool Out;

		static string Location { get { return Path.Combine(Paths.Data, "login.dat"); } }

		/// <summary>없거나 읽을 수 없으면 null</summary>
		public static SavedLogin Load()
		{
			try
			{
				var node = Json.Parse(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Location), null, DataProtectionScope.CurrentUser)));
				return new SavedLogin { LoginId = Json.Str(node, "loginId") ?? "", Password = Json.Str(node, "password") ?? "", Auto = Equals(Json.Get(node, "auto"), true), Out = Equals(Json.Get(node, "out"), true) };
			}
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
			catch (CryptographicException) { }
			catch (FormatException) { }
			return null;
		}

		/// <summary>저장하지 못해도 로그인은 된다. 다음에 다시 입력하면 된다</summary>
		public static void Save(string loginId, string password, bool auto, bool left = false)
		{
			var bytes = Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object> { { "loginId", loginId }, { "password", password }, { "auto", auto }, { "out", left } }));
			try { File.WriteAllBytes(Location, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser)); }
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
			catch (CryptographicException) { }
		}

		/// <summary>비밀번호를 바꿔도 로그인이 풀리지 않게 한다</summary>
		public static void Changed(string loginId, string password)
		{
			var saved = Load();
			if (saved != null && saved.LoginId == loginId) Save(loginId, password, saved.Auto, saved.Out);
		}

		/// <summary>로그아웃했다. 입력칸은 채워 두고 저절로 들어가지만 않는다</summary>
		public static void Stop(string loginId)
		{
			var saved = Load();
			if (saved != null && saved.LoginId == loginId) Save(loginId, saved.Password, saved.Auto, true);
		}

		/// <summary>켤 때 저장한 로그인으로 들어간다. 들어갈 수 없으면 null</summary>
		public static Session Resume()
		{
			var saved = Load();
			if (saved == null || !saved.Auto || saved.Out) return null;
			try { return Session.Login(saved.LoginId, saved.Password); }
			catch (ApiException)
			{
				// 관리자가 비밀번호를 바꿨거나 계정을 중지했다. 아이디만 남긴다
				Save(saved.LoginId, "", saved.Auto, true);
				return null;
			}
		}
	}
}
