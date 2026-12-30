using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DIMDesk
{
	class Form
	{
		/// <summary>page/meeting 처럼 폴더와 이름. 순서 번호는 뺀다</summary>
		public string Id { get; set; }
		public string Title { get; set; }
		public bool Block { get; set; }
		public string Html { get; set; }
	}

	/// <summary>문서 양식. res/forms 아래의 HTML 파일 하나가 양식 하나다. 파일 이름 앞의 번호는 순서에만 쓴다</summary>
	static class Forms
	{
		/// <summary>페이지 양식, 블록 양식 순서이며 각각 파일 이름 순이다</summary>
		public static List<Form> List() { return Read("page", false).Concat(Read("block", true)).ToList(); }

		static IEnumerable<Form> Read(string folder, bool block)
		{
			return Assets.Names("forms/" + folder + "/").Select(name =>
			{
				var doc = Html.Document(Assets.Text(name));
				return new Form
				{
					// 번호를 뺀 이름이 ID 다. 순서를 바꿔도 사용자의 즐겨찾기가 유지된다
					Id = folder + "/" + Regex.Replace(Path.GetFileNameWithoutExtension(name), "^[0-9]+-", ""),
					Title = Html.Title(doc),
					Block = block,
					// 파일을 읽기 좋게 나눈 줄바꿈은 본문에 넣지 않는다
					Html = Regex.Replace(doc.Children[1].InnerHtml(), @">[ \t\r]*\n[ \t\r\n]*<", "><").Trim()
				};
			});
		}
	}
}
