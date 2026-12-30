namespace DIMDesk
{
	/// <summary>본문, 보드, 첨부를 복사해 새 페이지와 v1 을 만든다. 하위 페이지, 댓글, 이력은 복사하지 않는다</summary>
	static class PageCopy
	{
		public static Page Copy(long id)
		{
			// 원본의 제한 때문에 사본을 읽기만 하는 사람에게도 본문이 빠지지 않게 저장된 그대로 읽는다
			var copy = Pages.Row(Pages.Copy(id).Id);
			// 본문에 넣은 그림도 사본의 파일을 가리키게 한다
			foreach (var source in Files.List(id)) copy.Content = copy.Content.Replace(source.Id, Files.Duplicate(source, copy.Id).Id);
			Pages.UpdateDraft(copy);
			Versions.Snapshot(copy.Id, Reason.Copy, null, null);
			return Pages.Get(copy.Id);
		}
	}
}
