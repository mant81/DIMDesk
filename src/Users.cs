using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DIMDesk
{
	/// <summary>
	/// 비밀번호 해시. 앞에 종류를 적는다. DIMPage(Spring Security)와 서로 읽을 수 있는 형식이라 백업을 옮겨도 비밀번호가 유지된다
	/// </summary>
	static class Passwords
	{
		const string Pbkdf2 = "{pbkdf2@SpringSecurity_v5_8}", Bcrypt = "{bcrypt}";
		const int Rounds = 310000, Salt = 16, Size = 32;

		[DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
		static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm, string name, string provider, int flags);
		[DllImport("bcrypt.dll")]
		static extern int BCryptCloseAlgorithmProvider(IntPtr algorithm, int flags);
		[DllImport("bcrypt.dll")]
		static extern int BCryptDeriveKeyPBKDF2(IntPtr prf, byte[] password, int passwordSize, byte[] salt, int saltSize, long rounds, byte[] key, int keySize, int flags);

		public static string Hash(string password)
		{
			byte[] salt = Random(Salt);
			return Pbkdf2 + Hex(salt.Concat(Derive(password, salt)).ToArray());
		}

		public static bool Matches(string password, string hash)
		{
			if (hash.StartsWith(Pbkdf2, StringComparison.Ordinal))
			{
				byte[] all = Unhex(hash.Substring(Pbkdf2.Length));
				return Same(Derive(password, all.Take(Salt).ToArray()), all.Skip(Salt).ToArray());
			}
			return hash.StartsWith(Bcrypt, StringComparison.Ordinal) && Blowfish.Matches(password, hash.Substring(Bcrypt.Length));
		}

		static byte[] Derive(string password, byte[] salt)
		{
			IntPtr sha;
			// HMAC 으로 쓴다는 표시
			if (BCryptOpenAlgorithmProvider(out sha, "SHA256", null, 8) != 0) throw new CryptographicException("SHA256");
			try
			{
				byte[] secret = Encoding.UTF8.GetBytes(password), key = new byte[Size];
				if (BCryptDeriveKeyPBKDF2(sha, secret, secret.Length, salt, salt.Length, Rounds, key, key.Length, 0) != 0) throw new CryptographicException("PBKDF2");
				return key;
			}
			finally { BCryptCloseAlgorithmProvider(sha, 0); }
		}

		/// <summary>걸린 시간으로 어디까지 맞았는지 알 수 없게 끝까지 비교한다</summary>
		public static bool Same(byte[] a, byte[] b)
		{
			int differ = a.Length ^ b.Length;
			for (int i = 0; i < a.Length && i < b.Length; i++) differ |= a[i] ^ b[i];
			return differ == 0;
		}

		public static byte[] Random(int size)
		{
			var bytes = new byte[size];
			using (var random = new RNGCryptoServiceProvider()) random.GetBytes(bytes);
			return bytes;
		}

		public static string Hex(byte[] bytes) { return string.Concat(bytes.Select(b => b.ToString("x2"))); }

		static byte[] Unhex(string hex) { return Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray(); }

		public static string Sha256(string text)
		{
			using (var sha = new SHA256Cng()) return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(text)));
		}
	}

	/// <summary>DIMPage 에서 옮겨 온 bcrypt 비밀번호를 확인한다. 새로 만들지는 않는다</summary>
	static class Blowfish
	{
		const string Letters = "./ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
		static readonly Regex Shape = new Regex(@"^\$2[aby]\$(\d\d)\$([./A-Za-z0-9]{22})([./A-Za-z0-9]{31})\z");
		/// <summary>앞의 18개는 P, 나머지는 S 상자다. 원주율의 소수 부분을 32비트씩 자른 값이다</summary>
		static readonly Lazy<uint[]> Pi = new Lazy<uint[]>(MakePi);

		static uint[] MakePi()
		{
			const int count = 18 + 1024, spare = 64;
			BigInteger one = BigInteger.One << (count * 32 + spare);
			// Machin: pi = 16 atan(1/5) - 4 atan(1/239)
			BigInteger pi = 16 * Atan(5, one) - 4 * Atan(239, one);
			BigInteger rest = (pi - 3 * one) >> spare;
			var words = new uint[count];
			for (int i = count - 1; i >= 0; i--, rest >>= 32) words[i] = (uint)(rest & uint.MaxValue);
			return words;
		}

		static BigInteger Atan(int x, BigInteger one)
		{
			BigInteger term = one / x, sum = term;
			for (int n = 3; !term.IsZero; n += 2)
			{
				term /= -x * x;
				sum += term / n;
			}
			return sum;
		}

		public static bool Matches(string password, string hash)
		{
			var m = Shape.Match(hash);
			if (!m.Success) return false;
			int cost = int.Parse(m.Groups[1].Value);
			if (cost < 4 || cost > 16) return false;
			byte[] salt = Decode(m.Groups[2].Value, 16), key = Encoding.UTF8.GetBytes(password + "\0");
			if (key.Length > 72) key = key.Take(72).ToArray();
			return Passwords.Same(Run(key, salt, cost), Decode(m.Groups[3].Value, 23));
		}

		static byte[] Decode(string text, int size)
		{
			var bytes = new List<byte>();
			int bits = 0, count = 0;
			foreach (char c in text)
			{
				bits = bits << 6 | Letters.IndexOf(c);
				count += 6;
				if (count >= 8) bytes.Add((byte)(bits >> (count -= 8)));
			}
			return bytes.Take(size).ToArray();
		}

		static byte[] Run(byte[] key, byte[] salt, int cost)
		{
			uint[] p = Pi.Value.Take(18).ToArray(), s = Pi.Value.Skip(18).ToArray();
			Expand(p, s, key, salt);
			byte[] zero = new byte[16];
			for (long i = 1L << cost; i > 0; i--)
			{
				Expand(p, s, key, zero);
				Expand(p, s, salt, zero);
			}
			uint[] text = Words(Encoding.ASCII.GetBytes("OrpheanBeholderScryDoubt"));
			for (int i = 0; i < 6; i += 2) for (int n = 0; n < 64; n++) Encrypt(p, s, ref text[i], ref text[i + 1]);
			return text.SelectMany(w => new[] { (byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w }).Take(23).ToArray();
		}

		static uint[] Words(byte[] bytes)
		{
			int at = 0;
			return Enumerable.Range(0, bytes.Length / 4).Select(i => Next(bytes, ref at)).ToArray();
		}

		static uint Next(byte[] bytes, ref int at)
		{
			uint word = 0;
			for (int i = 0; i < 4; i++, at = (at + 1) % bytes.Length) word = word << 8 | bytes[at];
			return word;
		}

		static void Expand(uint[] p, uint[] s, byte[] key, byte[] salt)
		{
			int at = 0;
			for (int i = 0; i < 18; i++) p[i] ^= Next(key, ref at);
			at = 0;
			uint left = 0, right = 0;
			for (int i = 0; i < 18 + 1024; i += 2)
			{
				left ^= Next(salt, ref at);
				right ^= Next(salt, ref at);
				Encrypt(p, s, ref left, ref right);
				uint[] box = i < 18 ? p : s;
				int slot = i < 18 ? i : i - 18;
				box[slot] = left;
				box[slot + 1] = right;
			}
		}

		static void Encrypt(uint[] p, uint[] s, ref uint left, ref uint right)
		{
			uint l = left ^ p[0], r = right;
			for (int i = 1; i < 17; i += 2)
			{
				r ^= ((s[l >> 24] + s[256 + (l >> 16 & 255)] ^ s[512 + (l >> 8 & 255)]) + s[768 + (l & 255)]) ^ p[i];
				l ^= ((s[r >> 24] + s[256 + (r >> 16 & 255)] ^ s[512 + (r >> 8 & 255)]) + s[768 + (r & 255)]) ^ p[i + 1];
			}
			left = r ^ p[17];
			right = l;
		}
	}

	static class Users
	{
		/// <summary>처음 실행했을 때 만드는 관리자. DIMPage 의 처음 계정과 같다</summary>
		public const string FirstLogin = "admin", FirstPassword = "root";

		static Db Db { get { return Work.Db; } }

		/// <summary>사용자가 하나도 없으면 기본 관리자를 만든다</summary>
		public static void Prepare(string password)
		{
			if (Db.Scalar<long>("select count(*) from app_user") > 0) return;
			long id = Insert(FirstLogin, "관리자", password, AppUser.Admin).Id;
			Db.Execute("update page set owner_id = ? where id = 1 and owner_id is null", id);
		}

		public static AppUser ByLogin(string loginId) { return Db.One<AppUser>("select * from app_user where login_id = ?", loginId); }

		public static AppUser ById(long id) { return Db.One<AppUser>("select * from app_user where id = ?", id); }

		/// <summary>로그인한 사용자. 중지된 계정은 남아 있는 세션으로도 쓸 수 없다</summary>
		public static AppUser Current()
		{
			var user = Work.LoginId == null ? null : ByLogin(Work.LoginId);
			if (user == null || !user.Enabled) throw ApiException.Unauthorized("사용할 수 없는 계정입니다.");
			return user;
		}

		public static AppUser RequireAdmin()
		{
			var user = Current();
			if (user.Role != AppUser.Admin) throw ApiException.Forbidden("시스템 관리자만 할 수 있습니다.");
			return user;
		}

		public static List<AppUser> All() { return Db.Query<AppUser>("select * from app_user order by name, id"); }

		public static Dictionary<long, string> Names() { return All().ToDictionary(u => u.Id, u => u.Name); }

		public static AppUser Create(string loginId, string name, string password)
		{
			RequireAdmin();
			if (loginId == null || !Regex.IsMatch(loginId, @"^[A-Za-z0-9._-]{3,50}\z")) throw ApiException.BadRequest("아이디는 영문, 숫자, . _ - 로 3~50자입니다.");
			if (ByLogin(loginId) != null) throw ApiException.Conflict("이미 있는 아이디입니다.");
			var user = Insert(loginId, CheckName(name), CheckPassword(password), AppUser.Normal);
			Db.Insert("insert into page (space, owner_id, title, content, created_at, updated_at) values (1, ?, '개인 페이지', '', ?, ?)", user.Id, user.CreatedAt, user.CreatedAt);
			Audit.Record("사용자 추가", loginId, null, user.Name);
			return user;
		}

		/// <summary>값이 있는 항목만 바꾼다</summary>
		public static AppUser Update(long id, string name, bool? enabled, string password)
		{
			var admin = RequireAdmin();
			var user = ById(id);
			if (user == null) throw ApiException.NotFound("사용자가 없습니다.");
			if (enabled == false && admin.Id == id) throw ApiException.BadRequest("자기 계정은 중지할 수 없습니다.");
			string before = State(user);
			if (name != null) user.Name = CheckName(name);
			if (enabled != null) user.Enabled = enabled.Value;
			if (password != null) user.Password = Passwords.Hash(CheckPassword(password));
			Save(user);
			if (before != State(user)) Audit.Record("사용자 변경", user.LoginId, before, State(user));
			if (password != null) Audit.Record("비밀번호 재설정", user.LoginId, null, null);
			return user;
		}

		static string State(AppUser user) { return user.Name + (user.Enabled ? ", 사용" : ", 중지"); }

		static void Save(AppUser user)
		{
			Db.Execute("update app_user set name = ?, enabled = ?, password = ? where id = ?", user.Name, user.Enabled, user.Password, user.Id);
		}

		public static void ChangePassword(string current, string next)
		{
			var user = Current();
			if (current == null || !Passwords.Matches(current, user.Password)) throw ApiException.BadRequest("현재 비밀번호가 다릅니다.");
			user.Password = Passwords.Hash(CheckPassword(next));
			Save(user);
		}

		static AppUser Insert(string loginId, string name, string password, string role)
		{
			var user = new AppUser { LoginId = loginId, Name = name, Password = Passwords.Hash(password), Role = role, Enabled = true, CreatedAt = Clock.Now() };
			user.Id = Db.Insert("insert into app_user (login_id, name, password, role, enabled, created_at) values (?, ?, ?, ?, 1, ?)",
				user.LoginId, user.Name, user.Password, user.Role, user.CreatedAt);
			return user;
		}

		static string CheckName(string name)
		{
			if (name.Blank() || name.Length > 100) throw ApiException.BadRequest("이름은 1~100자로 입력하세요.");
			return name.Trim();
		}

		static string CheckPassword(string password)
		{
			if (password == null || password.Length < 4 || password.Length > 64) throw ApiException.BadRequest("비밀번호는 4~64자로 입력하세요.");
			return password;
		}
	}

	/// <summary>관리자와 팀 관리자가 바꾼 것을 남긴다. 비밀번호와 문서 제목은 적지 않는다</summary>
	static class Audit
	{
		public static void Record(string action, string target, object before, object after)
		{
			Work.Db.Insert("insert into audit_log (actor, action, target, before_value, after_value, created_at) values (?, ?, ?, ?, ?, ?)",
				Work.LoginId ?? "system", action, target.Cut(200), before == null ? null : before.ToString().Cut(1000), after == null ? null : after.ToString().Cut(1000), Clock.Now());
		}
	}

	/// <summary>사용자 그룹. 시스템 관리자가 만들고, 팀스페이스에 한 번에 역할을 줄 때 쓴다</summary>
	static class Groups
	{
		static Db Db { get { return Work.Db; } }

		public static UserGroup Find(long id) { return Db.One<UserGroup>("select * from user_group where id = ?", id); }

		static List<long> UserIds(long id) { return Db.Column<long>("select user_id from user_group_member where group_id = ?", id); }

		public static List<UserGroup> All()
		{
			Users.Current();
			var groups = Db.Query<UserGroup>("select * from user_group order by name");
			foreach (var group in groups) group.UserIds = UserIds(group.Id);
			return groups;
		}

		public static UserGroup Create(string name)
		{
			Users.RequireAdmin();
			if (name.Blank() || name.Length > 100) throw ApiException.BadRequest("이름은 1~100자로 입력하세요.");
			name = name.Trim();
			if (All().Any(g => g.Name.Same(name))) throw ApiException.Conflict("이미 있는 그룹입니다.");
			var group = new UserGroup { Name = name, UserIds = new List<long>(), Id = Db.Insert("insert into user_group (name) values (?)", name) };
			Audit.Record("그룹 추가", name, null, null);
			return group;
		}

		public static void SetUsers(long id, List<long> userIds)
		{
			Users.RequireAdmin();
			var group = Find(id);
			if (group == null) throw ApiException.NotFound("그룹이 없습니다.");
			var known = Users.Names();
			if (userIds == null || !userIds.All(known.ContainsKey)) throw ApiException.BadRequest("사용자가 올바르지 않습니다.");
			Audit.Record("그룹 구성원 변경", group.Name, Logins(UserIds(id)), Logins(userIds));
			Db.Execute("delete from user_group_member where group_id = ?", id);
			foreach (long userId in userIds.Distinct()) Db.Insert("insert into user_group_member (group_id, user_id) values (?, ?)", id, userId);
		}

		static string Logins(List<long> ids) { return string.Join(", ", Users.All().Where(u => ids.Contains(u.Id)).Select(u => u.LoginId)); }

		public static void Delete(long id)
		{
			Users.RequireAdmin();
			var group = Find(id);
			if (group == null) return;
			Audit.Record("그룹 삭제", group.Name, Logins(UserIds(id)), null);
			Db.Execute("delete from user_group_member where group_id = ?", id);
			Db.Execute("delete from space_group where group_id = ?", id);
			Db.Execute("delete from user_group where id = ?", id);
		}
	}

	/// <summary>팀스페이스의 멤버와 그룹</summary>
	static class Members
	{
		static Db Db { get { return Work.Db; } }

		/// <summary>직접 받은 역할과 그룹으로 받은 역할. 같은 공간이 여러 번 나올 수 있다</summary>
		public static List<Member> ByUser(long userId)
		{
			return Db.Query<Member>("select space_id, user_id, role from space_member where user_id = ? union all "
				+ "select g.space_id, m.user_id, g.role from space_group g join user_group_member m on m.group_id = g.group_id where m.user_id = ?", userId, userId);
		}

		public static void Insert(long spaceId, long userId, Role role)
		{
			Db.Insert("insert into space_member (space_id, user_id, role) values (?, ?, ?)", spaceId, userId, role);
		}

		/// <summary>팀 멤버와 시스템 관리자가 볼 수 있다</summary>
		public static List<Member> List(long spaceId)
		{
			var user = Users.Current();
			if (Db.Scalar<long>("select count(*) from page where id = ? and space = 1 and owner_id is null", spaceId) == 0
				|| user.Role != AppUser.Admin && RoleOf(user, spaceId) == null) throw ApiException.NotFound("공간이 없습니다.");
			return Db.Query<Member>("select m.space_id, m.user_id, m.role, u.login_id, u.name from space_member m join app_user u on u.id = m.user_id where m.space_id = ? order by u.name, u.id", spaceId);
		}

		/// <summary>멤버를 더하거나 역할을 바꾼다. role 이 null 이면 뺀다</summary>
		public static void Set(long spaceId, long userId, Role? role)
		{
			var list = List(spaceId);
			RequireManager(spaceId);
			var target = Users.ById(userId);
			if (target == null) throw ApiException.NotFound("사용자가 없습니다.");
			var managers = list.Where(m => m.Role == Role.MANAGER).ToList();
			if (managers.Count == 1 && managers[0].UserId == userId && role != Role.MANAGER) throw ApiException.BadRequest("팀 관리자가 한 명은 있어야 합니다.");
			Role? before = list.Where(m => m.UserId == userId).Select(m => (Role?)m.Role).FirstOrDefault();
			if (before != role) Audit.Record("팀 멤버 변경", "공간 #" + spaceId + " " + target.LoginId, before, role);
			Db.Execute("delete from space_member where space_id = ? and user_id = ?", spaceId, userId);
			if (role != null) Insert(spaceId, userId, role.Value);
		}

		/// <summary>공간에 역할을 준 그룹</summary>
		public static List<SpaceGroup> GroupsOf(long spaceId)
		{
			List(spaceId);
			return Db.Query<SpaceGroup>("select s.space_id, s.group_id, s.role, g.name from space_group s join user_group g on g.id = s.group_id where s.space_id = ? order by g.name", spaceId);
		}

		/// <summary>그룹 전체에 역할을 준다. role 이 null 이면 뺀다</summary>
		public static void SetGroup(long spaceId, long groupId, Role? role)
		{
			var list = GroupsOf(spaceId);
			RequireManager(spaceId);
			var group = Groups.Find(groupId);
			if (group == null) throw ApiException.NotFound("그룹이 없습니다.");
			Role? before = list.Where(g => g.GroupId == groupId).Select(g => (Role?)g.Role).FirstOrDefault();
			if (before != role) Audit.Record("팀 그룹 변경", "공간 #" + spaceId + " " + group.Name, before, role);
			Db.Execute("delete from space_group where space_id = ? and group_id = ?", spaceId, groupId);
			if (role != null) Db.Insert("insert into space_group (space_id, group_id, role) values (?, ?, ?)", spaceId, groupId, role);
		}

		static void RequireManager(long spaceId)
		{
			var user = Users.Current();
			if (user.Role != AppUser.Admin && RoleOf(user, spaceId) != Role.MANAGER) throw ApiException.Forbidden("팀 관리자만 멤버를 바꿀 수 있습니다.");
		}

		static Role? RoleOf(AppUser user, long spaceId)
		{
			return ByUser(user.Id).Where(m => m.SpaceId == spaceId).Select(m => (Role?)m.Role).Max();
		}
	}
}
