using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace DIMDesk
{
	class WebhookCreated
	{
		public Webhook Webhook { get; set; }
		public string Secret { get; set; }
	}

	class WebhookDetail
	{
		public Webhook Webhook { get; set; }
		public List<WebhookDelivery> Deliveries { get; set; }
	}

	/// <summary>다른 서비스에 변경을 알린다. 변경과 같은 트랜잭션에 보낼 일을 적고, 전송은 WebhookSender 가 맡는다</summary>
	static class Webhooks
	{
		public const string Published = "page.published", Deleted = "page.deleted", Commented = "comment.created";
		public const string Pending = "PENDING";
		public static readonly string[] Events = { Published, Deleted, Commented };

		static Db Db { get { return Work.Db; } }

		public static List<Webhook> All() { return Db.Query<Webhook>("select * from webhook order by id"); }

		public static List<WebhookDetail> List()
		{
			Users.RequireAdmin();
			return All().Select(w => new WebhookDetail
			{
				Webhook = w,
				Deliveries = Db.Query<WebhookDelivery>("select * from webhook_delivery where webhook_id = ? order by id desc limit 10", w.Id)
			}).ToList();
		}

		/// <summary>서명에 쓰는 비밀값은 이때 한 번만 보여 준다</summary>
		public static WebhookCreated Create(string url, List<string> events)
		{
			Users.RequireAdmin();
			if (events == null || events.Count == 0 || !events.All(Events.Contains)) throw ApiException.BadRequest("알릴 이벤트를 고르세요.");
			var webhook = new Webhook
			{
				Url = Url(url),
				Events = string.Join(",", events.Distinct().OrderBy(e => e, StringComparer.Ordinal)),
				Secret = Passwords.Hex(Passwords.Random(32)),
				Enabled = true,
				CreatedAt = Clock.Now()
			};
			webhook.Id = Db.Insert("insert into webhook (url, events, secret, enabled, created_at) values (?, ?, ?, 1, ?)", webhook.Url, webhook.Events, webhook.Secret, webhook.CreatedAt);
			Audit.Record("웹훅 추가", "웹훅 #" + webhook.Id, null, webhook.Url + " " + webhook.Events);
			return new WebhookCreated { Webhook = webhook, Secret = webhook.Secret };
		}

		/// <summary>끄면 아직 보내지 않은 알림도 버린다</summary>
		public static void Enable(long id, bool enabled)
		{
			Users.RequireAdmin();
			if (Db.Execute("update webhook set enabled = ? where id = ?", enabled, id) == 0) throw ApiException.NotFound("웹훅이 없습니다.");
			if (!enabled) Db.Execute("delete from webhook_delivery where webhook_id = ? and status = ?", id, Pending);
			Audit.Record("웹훅 변경", "웹훅 #" + id, null, enabled ? "사용" : "중지");
		}

		public static void Delete(long id)
		{
			Users.RequireAdmin();
			if (Db.Execute("delete from webhook where id = ?", id) == 0) throw ApiException.NotFound("웹훅이 없습니다.");
			Db.Execute("delete from webhook_delivery where webhook_id = ?", id);
			Audit.Record("웹훅 삭제", "웹훅 #" + id, null, null);
		}

		/// <summary>팀스페이스의 제한 없는 문서만 알린다. 제목과 내용은 보내지 않는다</summary>
		public static void Enqueue(string kind, long pageId, Dictionary<string, object> extra)
		{
			if (!Extensions.IsOn(Extensions.Webhook)) return;
			var targets = All().Where(w => w.Enabled && w.Events.Split(',').Contains(kind)).ToList();
			if (targets.Count == 0 || !Open(pageId)) return;
			string eventId = Guid.NewGuid().ToString();
			var now = Clock.Now();
			var payload = new Dictionary<string, object>
			{
				{ "id", eventId }, { "event", kind }, { "at", Clock.Local(now) }, { "pageId", pageId }, { "path", "/pages/" + pageId }, { "actor", Users.Current().LoginId }
			};
			if (extra != null) foreach (var pair in extra) payload[pair.Key] = pair.Value;
			foreach (var target in targets)
			{
				Db.Insert("insert into webhook_delivery (webhook_id, event_id, event, payload, status, next_at, created_at) values (?, ?, ?, ?, ?, ?, ?)",
					target.Id, eventId, kind, Json.Write(payload), Pending, now, now);
			}
		}

		static bool Open(long pageId)
		{
			var tree = PageTree.Load();
			return tree.Root(pageId).OwnerId == null && !tree.Pages().Any(p => p.ParentId != null && p.Restriction != null && tree.Inside(pageId, p.Id));
		}

		static string Url(string url)
		{
			string text = url == null ? "" : url.Trim();
			Uri uri;
			if (text.Length <= 1000 && Uri.IsWellFormedUriString(text, UriKind.Absolute) && Uri.TryCreate(text, UriKind.Absolute, out uri)
				&& (uri.Scheme == "http" || uri.Scheme == "https") && uri.Host != "" && uri.UserInfo == "") return text;
			throw ApiException.BadRequest("http 또는 https 주소를 입력하세요.");
		}
	}

	/// <summary>웹훅을 보내고, 실패하면 간격을 늘려 다시 보낸다. 다시 보내도 이벤트 ID 가 같아 받는 쪽이 한 번만 반영할 수 있다</summary>
	static class WebhookSender
	{
		const int MaxAttempts = 6;
		static readonly HttpClient Http = MakeClient();

		static HttpClient MakeClient()
		{
			// csc 로 만든 exe 는 옛 기본값을 쓸 수 있어 TLS 1.2 를 켠다
			ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
			var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(10) };
			client.DefaultRequestHeaders.ExpectContinue = false;
			return client;
		}

		/// <summary>때가 된 알림을 보낸다. 뒤에서 도는 스레드가 트랜잭션 밖에서 5초마다 부른다</summary>
		public static void Send()
		{
			var due = Work.Read(() => Work.Db.Query<WebhookDelivery>("select d.* from webhook_delivery d join webhook w on w.id = d.webhook_id and w.enabled = 1 "
				+ "where d.status = ? and d.next_at <= ? order by d.id limit 20", Webhooks.Pending, Clock.Now()));
			foreach (var delivery in due)
			{
				// 보내는 사이에 끄거나 지운 웹훅에는 더 보내지 않는다
				var hook = Work.Read(() => Extensions.IsOn(Extensions.Webhook) ? Webhooks.All().FirstOrDefault(w => w.Id == delivery.WebhookId && w.Enabled) : null);
				if (hook == null) continue;
				string error = Post(hook, delivery);
				delivery.Attempts++;
				if (error == null) delivery.Status = "DONE";
				else if (delivery.Attempts >= MaxAttempts) delivery.Status = "FAILED";
				else delivery.NextAt = Clock.Now().AddSeconds(30L << delivery.Attempts - 1);
				Work.Write(() => Work.Db.Execute("update webhook_delivery set status = ?, attempts = ?, next_at = ?, last_error = ? where id = ?",
					delivery.Status, delivery.Attempts, delivery.NextAt, error, delivery.Id));
			}
		}

		/// <summary>성공하면 null</summary>
		static string Post(Webhook hook, WebhookDelivery delivery)
		{
			try
			{
				using (var request = new HttpRequestMessage(HttpMethod.Post, hook.Url))
				{
					request.Content = new StringContent(delivery.Payload, new UTF8Encoding(false), "application/json");
					request.Headers.Add("X-DIMPage-Event", delivery.Event);
					request.Headers.Add("X-DIMPage-Event-Id", delivery.EventId);
					request.Headers.Add("X-DIMPage-Signature", "sha256=" + Sign(hook.Secret, delivery.Payload));
					using (var response = Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
					{
						return response.IsSuccessStatusCode ? null : "응답 " + (int)response.StatusCode;
					}
				}
			}
			catch (HttpRequestException e) { return "연결 실패: " + (e.InnerException ?? e).GetType().Name; }
			catch (TaskCanceledException) { return "연결 실패: 시간 초과"; }
			// 옮겨 온 주소가 올바르지 않아도 그 알림만 실패로 적고 나머지를 보낸다
			catch (UriFormatException) { return "주소가 올바르지 않습니다"; }
			catch (InvalidOperationException) { return "주소가 올바르지 않습니다"; }
		}

		public static string Sign(string secret, string payload)
		{
			using (var mac = new HMACSHA256(Encoding.UTF8.GetBytes(secret))) return Passwords.Hex(mac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
		}
	}
}
