using System;
using System.Collections.Generic;

namespace DIMDesk
{
	/// <summary>공간에서의 역할. 뒤에 있을수록 권한이 크다</summary>
	enum Role { VIEWER, EDITOR, MANAGER }

	class AppUser
	{
		public const string Admin = "ADMIN", Normal = "USER";

		public long Id { get; set; }
		public string LoginId { get; set; }
		public string Name { get; set; }
		[Hidden] public string Password { get; set; }
		public string Role { get; set; }
		public bool Enabled { get; set; }
		public DateTime CreatedAt { get; set; }
	}

	class Page
	{
		public long Id { get; set; }
		public long? ParentId { get; set; }
		public bool Space { get; set; }
		public string Title { get; set; }
		public string Kind { get; set; }
		public string Content { get; set; }
		/// <summary>프로젝트 보드(JSON 배열) 또는 종류별 편집기의 내용(JSON 객체)</summary>
		public string Board { get; set; }
		/// <summary>조회한 사용자의 즐겨찾기 여부</summary>
		public bool Favorite { get; set; }
		/// <summary>개인 공간의 주인</summary>
		public long? OwnerId { get; set; }
		public long SortOrder { get; set; }
		public long? AuthorId { get; set; }
		public string Author { get; set; }
		/// <summary>초안을 마지막으로 고친 사람</summary>
		public long? EditedBy { get; set; }
		/// <summary>VIEW: 지정한 사람만 본다. EDIT: 지정한 사람만 고친다</summary>
		public string Restriction { get; set; }
		public List<string> Labels { get; set; }
		/// <summary>조회한 사용자가 이 페이지에서 갖는 역할</summary>
		public Role? Role { get; set; }
		public bool Deleted { get; set; }
		public DateTime? DeletedAt { get; set; }
		public bool Archived { get; set; }
		/// <summary>자신이나 상위가 보관돼 고칠 수 없는지</summary>
		public bool Frozen { get; set; }
		public long Revision { get; set; }
		public DateTime CreatedAt { get; set; }
		public DateTime UpdatedAt { get; set; }

		public bool CanEdit() { return Role >= DIMDesk.Role.EDITOR; }
	}

	class PagePermission
	{
		public long PageId { get; set; }
		public long UserId { get; set; }
		public bool CanEdit { get; set; }
	}

	class PageLabel
	{
		public long PageId { get; set; }
		public string Name { get; set; }
	}

	class PageVersion
	{
		public long Id { get; set; }
		public long PageId { get; set; }
		public int VersionNo { get; set; }
		public string Reason { get; set; }
		public int? FromNo { get; set; }
		public string Title { get; set; }
		public string Content { get; set; }
		public string Board { get; set; }
		/// <summary>첨부 ID 를 정렬해 쉼표로 이은 값</summary>
		public string FileIds { get; set; }
		public string Author { get; set; }
		public long? AuthorId { get; set; }
		/// <summary>저장한 사람 말고 함께 고친 사람 이름</summary>
		public string CoAuthors { get; set; }
		public string Note { get; set; }
		public DateTime CreatedAt { get; set; }
		public List<Attachment> Files { get; set; }

		public string[] FileList() { return FileIds.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries); }
	}

	class Attachment
	{
		public string Id { get; set; }
		public long PageId { get; set; }
		public string Name { get; set; }
		public string ContentType { get; set; }
		public long SizeBytes { get; set; }
		public bool Deleted { get; set; }
		public DateTime CreatedAt { get; set; }
	}

	class Comment
	{
		public long Id { get; set; }
		public long PageId { get; set; }
		public long? ParentId { get; set; }
		public long? AuthorId { get; set; }
		public string Author { get; set; }
		public string Content { get; set; }
		/// <summary>댓글을 단 본문 문장</summary>
		public string Quote { get; set; }
		public bool Resolved { get; set; }
		public bool Deleted { get; set; }
		public DateTime CreatedAt { get; set; }
		public DateTime UpdatedAt { get; set; }
	}

	class Notification
	{
		public long Id { get; set; }
		public long UserId { get; set; }
		public long ActorId { get; set; }
		public string Actor { get; set; }
		public long PageId { get; set; }
		public string PageTitle { get; set; }
		public long? CommentId { get; set; }
		public int? VersionNo { get; set; }
		public string Detail { get; set; }
		public string Type { get; set; }
		public string Content { get; set; }
		public bool Seen { get; set; }
		public DateTime CreatedAt { get; set; }
	}

	class Member
	{
		public long SpaceId { get; set; }
		public long UserId { get; set; }
		public Role Role { get; set; }
		public string LoginId { get; set; }
		public string Name { get; set; }
	}

	class SpaceGroup
	{
		public long SpaceId { get; set; }
		public long GroupId { get; set; }
		public Role Role { get; set; }
		public string Name { get; set; }
	}

	class UserGroup
	{
		public long Id { get; set; }
		public string Name { get; set; }
		public List<long> UserIds { get; set; }
	}

	class UserTemplate
	{
		public long Id { get; set; }
		public long UserId { get; set; }
		public string Title { get; set; }
		public string Html { get; set; }
		public DateTime CreatedAt { get; set; }
	}

	class Reaction
	{
		public long UserId { get; set; }
		public string Name { get; set; }
		public string Emoji { get; set; }
	}

	class Activity
	{
		public long UserId { get; set; }
		public long PageId { get; set; }
		public string PageTitle { get; set; }
		/// <summary>VERSION 또는 COMMENT</summary>
		public string Type { get; set; }
		public long? CommentId { get; set; }
		public DateTime CreatedAt { get; set; }
	}

	/// <summary>열린 화면이 다시 읽을지 정하는 값</summary>
	class PageState
	{
		public long Id { get; set; }
		public long Revision { get; set; }
		public int Version { get; set; }
		public bool Deleted { get; set; }
		public bool Archived { get; set; }
		public string Files { get; set; }
	}

	class AuditLog
	{
		public long Id { get; set; }
		public string Actor { get; set; }
		public string Action { get; set; }
		public string Target { get; set; }
		public string BeforeValue { get; set; }
		public string AfterValue { get; set; }
		public DateTime CreatedAt { get; set; }
		public string When { get { return Theme.Stamp(CreatedAt); } }
	}

	class Webhook
	{
		public long Id { get; set; }
		public string Url { get; set; }
		/// <summary>쉼표로 이은 이벤트 이름</summary>
		public string Events { get; set; }
		[Hidden] public string Secret { get; set; }
		public bool Enabled { get; set; }
		public DateTime CreatedAt { get; set; }
	}

	class WebhookDelivery
	{
		public long Id { get; set; }
		public long WebhookId { get; set; }
		public string EventId { get; set; }
		public string Event { get; set; }
		[Hidden] public string Payload { get; set; }
		public string Status { get; set; }
		public int Attempts { get; set; }
		public DateTime NextAt { get; set; }
		public string LastError { get; set; }
		public DateTime CreatedAt { get; set; }
	}

	/// <summary>사용자에게 이유를 알리는 오류</summary>
	class ApiException : Exception
	{
		public readonly int Status;
		public ApiException(int status, string reason) : base(reason) { Status = status; }
		public static ApiException BadRequest(string reason) { return new ApiException(400, reason); }
		public static ApiException Unauthorized(string reason) { return new ApiException(401, reason); }
		public static ApiException Forbidden(string reason) { return new ApiException(403, reason); }
		public static ApiException NotFound(string reason) { return new ApiException(404, reason); }
		public static ApiException Conflict(string reason) { return new ApiException(409, reason); }
	}

	static class Texts
	{
		public static string Cut(this string text, int length)
		{
			return text == null || text.Length <= length ? text : text.Substring(0, length);
		}

		public static bool Blank(this string text) { return string.IsNullOrWhiteSpace(text); }

		public static bool Same(this string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
	}
}
