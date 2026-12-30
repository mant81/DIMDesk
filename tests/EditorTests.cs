using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;

namespace DIMDesk
{
	/// <summary>본문을 읽고 쓰는 것, 표, 병합. 화면이 없어도 되는 것</summary>
	class ConverterTests
	{
		const string File1 = "/api/files/11111111-1111-1111-1111-111111111111";

		static FlowDocument Load(string html)
		{
			var document = new FlowDocument();
			document.Blocks.AddRange(new FlowReader().Read(html));
			return document;
		}

		static string Saved(string html) { return new FlowWriter().Write(Load(html).Blocks, "top"); }

		/// <summary>원문을 쓰지 않고 요소만 보고 쓴 것</summary>
		static string Fresh(string html)
		{
			var document = Load(html);
			return new FlowWriter(document.ContentStart, document.ContentEnd).Write(document.Blocks, "top");
		}

		static readonly string[] Varied =
		{
			"<p>a</p>", "<p>a <b>b</b> c</p>", "<p><strong>a</strong><b>b</b><em>c</em><i>d</i><u>e</u><code>f</code></p>", "<p><b><i><u>겹친 서식</u></i></b> 뒤</p>",
			"<p><a href=\"https://a.kr/?a=1&amp;b=2\">링크 <b>굵게</b></a>&nbsp;</p>", "<p>a<br>b</p>", "<p>a<br><br></p>", "<p><br></p><p>b</p>", "<p>  앞뒤  공백  </p>", "<p>a&nbsp;&nbsp;b</p>",
			"<h1>1</h1><h2>2</h2><h3>3</h3><h4>4</h4>", "<h2>제목 <b>굵게</b></h2>", "<pre>a\n  b\n\nc</pre>", "<pre><br>빈 줄로 시작</pre>", "<pre><code>if (a &lt; b) {}\n</code></pre>",
			"<ul><li>a</li><li>b<ul><li>c</li></ul></li></ul>", "<ol><li>1</li><li><p>문단</p><p>둘</p></li></ol>", "<ul class=\"check\"><li data-done=\"1\">끝</li><li data-done=\"0\">아직</li><li>새것</li></ul>", "<ul><li></li></ul>",
			"<ul>\n <li>a</li>\n <li>b</li>\n</ul>\n<p>c</p>\n", "글만", "글 <b>굵게</b><p>문단</p>뒤 글", "a<br>b", "<div>a</div><div>b<p>c</p>d</div>", "<div><div><p>깊은</p></div></div>",
			"<table><tbody><tr><td>a</td><td>b</td></tr></tbody></table>", "<table class=\"info\" data-head=\"0\"><tbody><tr><th>이름</th><td><br></td></tr></tbody></table>",
			"<table data-head=\"1\" data-number=\"1\" width=\"700\"><colgroup><col width=\"30%\"><col width=\"70%\"></colgroup><thead><tr><th>a</th><th>b</th></tr></thead><tbody><tr><td data-tone=\"sand\" data-align=\"right\">1</td><td><ul><li>x</li></ul></td></tr></tbody></table>",
			"<table><tbody><tr><td rowspan=\"2\">a</td><td colspan=\"2\">b</td></tr><tr><td>c</td><td>d<br>e</td></tr></tbody></table>", "<table><tbody><tr><td>a</td></tr><tr><td>b</td><td>c</td></tr></tbody></table>", "<table></table>",
			"<table><tbody><tr><td><table><tbody><tr><td>안쪽</td></tr></tbody></table></td></tr></tbody></table>", "<p>앞<img src=\"" + File1 + "\" alt=\"그림 &quot;1&quot;\">뒤</p>", "<img src=\"" + File1 + "\" alt=\"\">",
			"<div data-macro=\"toc\"></div><p>a</p><div data-macro=\"include\" data-page=\"12\"></div>", "<p><span>그냥</span></p>", "<p></p>", "<b>a</b><p>b</p>", "<p>\uD83D\uDE00 이모지 &lt;태그&gt; &amp;amp; \"따옴표\"</p>", "<p><b></b>빈 서식</p>", "<ul>글이 바로<li>a</li></ul>", "<p>줄\n바꿈</p>"
		};

		[Test]
		public void BigTableKeepsItsCellsWhenTwoPeopleEdit()
		{
			Func<int, Func<int, int, string>, string> table = (cols, cell) => "<table><tbody>" + string.Concat(Enumerable.Range(0, 60).Select(r =>
				"<tr>" + string.Concat(Enumerable.Range(0, cols).Select(c => "<td>" + cell(r, c) + "</td>")) + "</tr>")) + "</tbody></table>";
			Func<int, int, string> text = (r, c) => "행" + r + " 열" + c + " 의 내용입니다";
			string origin = table(6, text);
			// 나는 맨 앞에 열을 넣고, 다른 사람은 한 칸을 고쳤다
			string mine = table(7, (r, c) => c == 0 ? "새" + r : text(r, c - 1));
			string theirs = table(6, (r, c) => r == 30 && c == 3 ? "고친 칸" : text(r, c));
			string merged = Merge.Contents(origin, mine, theirs);
			var rows = Html.Fragment(merged).Find("tr");
			Assert.Equal(60, rows.Count, "행이 그대로다");
			Assert.True(rows.All(r => r.Find("td").Count == 7), "모든 행에 넣은 열이 있다");
			Assert.True(merged.Contains("<td>고친 칸</td>") && merged.Contains("<td>새59</td>"));
			Assert.Equal(1, Html.Fragment(merged).Find("table").Count);

			// 모든 칸을 다시 써도 넣은 열은 남는다
			string other = table(6, (r, c) => "전혀 다른 글 " + (r * 7 + c));
			var all = Html.Fragment(Merge.Contents(origin, mine, other));
			Assert.Equal(1, all.Find("table").Count);
			Assert.True(all.Find("tr").Count == 60 && all.Find("tr").All(r => r.Find("td").Count == 7 && r.Find("td")[0].InnerText().StartsWith("새")));

			// 같은 칸을 한쪽은 둘로 나누고 한쪽은 고쳤으면 섞지 않고 둘 다 둔다. 섞으면 칸이 사라진다
			string first = "<td>" + text(0, 0) + "</td>";
			string split = origin.Replace(first, "<td>앞</td><td>뒤</td>"), edited = origin.Replace(first, "<td>고침</td>");
			Assert.Equal(edited + split, Merge.Contents(origin, split, edited));
		}

		[Test]
		public void EveryFormSurvives()
		{
			var forms = Work.Read(() => Forms.List());
			Assert.Equal(42, forms.Count);
			foreach (var form in forms) Survives(Sanitizer.Clean(form.Html), form.Id);
		}

		[Test]
		public void VariedHtmlSurvives()
		{
			foreach (string html in Varied) Survives(html, html);
		}

		/// <summary>셀 밖의 글은 표 앞에 보이고, 표를 고쳐도 남는다</summary>
		[Test]
		public void TextOutsideCellsIsShownBeforeTheTable()
		{
			string html = Sanitizer.Clean("<p>앞</p><table><caption>표1. 매출 현황</caption><tr><td>가</td></tr></table>");
			Assert.Equal("<p>앞</p>표1. 매출 현황<table><tbody><tr><td>가</td></tr></tbody></table>", Saved(html));
			Survives(Saved(html), html);
			Assert.Equal("하나둘셋<table><tbody><tr><td>가</td></tr></tbody></table>", Fresh("<table>하나<tbody>둘<tr>셋<td>가</td></tr></tbody></table>"));
			Assert.Equal("<table><tbody><tr><td>안<table><tbody><tr><td>가</td></tr></tbody></table></td></tr></tbody></table>", Fresh("<table><tbody><tr><td><table>안<tbody><tr><td>가</td></tr></tbody></table></td></tr></tbody></table>"));
			Assert.True(Fresh("<table>제목만</table>").StartsWith("제목만"));

			Dialogs.Quiet = true;
			var admin = Actor.Admin();
			long id = admin.Page(admin.Home(), "가져온 표");
			admin.Put(id, "가져온 표", "<p>앞</p><table>표1. 매출 현황<tbody><tr><td>가</td><td>나</td></tr></tbody></table>");
			var shell = Ui.SignIn("admin", "root");
			try
			{
				shell.Open("page:" + id);
				var view = Ui.Page(shell);
				string before = admin.Get(id).Content;
				Assert.True(view.Flush());
				Assert.Equal(before, admin.Get(id).Content, "열기만 해서는 바꾸지 않는다");
				Ui.Caret(view, 2);
				Ui.Type(view, "X");
				Assert.True(view.Flush());
				Assert.Equal("<p>앞</p>표1. 매출 현황<table><tbody><tr><td>가X</td><td>나</td></tr></tbody></table>", admin.Get(id).Content);
			}
			finally { shell.Close(); }
		}

		static void Survives(string html, string about)
		{
			Assert.Equal(html, Saved(html), about);
			// 원문을 쓰지 않아도 뜻이 같고, 한 번 더 읽고 써도 그대로다
			string fresh = Fresh(html);
			Assert.Equal(fresh, Fresh(fresh), about);
			Assert.Equal(Shape(html), Shape(fresh), about);
		}

		/// <summary>글, 요소의 순서와 속성. 껍데기(span)와 빈 서식은 뺀다</summary>
		static string Shape(string html)
		{
			var body = Html.Fragment(html);
			return Regex.Replace(body.InnerText(), @"\s+", " ") + "|" + string.Join(" ", body.All().Where(n => n.Name != "span" && n.Name != "br" && n.Name != "colgroup" && (n.InnerText() != "" || n.IsBlock || n.Name == "img") && !(n.Name == "p" && n.InnerText() == "") && !(n.Name == "table" && n.Children.Count == 0))
				.Select(n => n.Name + string.Join(",", n.Attributes.Select(a => a.Key + "=" + a.Value))));
		}

		[Test]
		public void OnlyTouchedPartsAreRewritten()
		{
			var document = Load("<p>a  b</p>\n<p><span>c</span></p>\n<table>\n<tr><td><span>1</span></td><td> 2 </td></tr></table>");
			((Paragraph)document.Blocks.FirstBlock).Inlines.Add(new Run("!"));
			Assert.Equal("<p>a b!</p>\n<p><span>c</span></p>\n<table>\n<tbody><tr><td><span>1</span></td><td> 2 </td></tr></tbody></table>", new FlowWriter().Write(document.Blocks, "top"));
			var cell = Place.Paragraphs(document.Blocks.LastBlock).First();
			cell.Inlines.Add(new Run("0"));
			Assert.True(new FlowWriter().Write(document.Blocks, "top").Contains("<td>10</td><td> 2 </td>"), new FlowWriter().Write(document.Blocks, "top"));
		}

		[Test]
		public void MarkersGoInTheRightPlace()
		{
			var document = Load("<p>가나<b>다라</b><br>마</p>");
			var paragraph = (Paragraph)document.Blocks.FirstBlock;
			for (int i = 0; i <= 6; i++)
			{
				var at = Place.At(paragraph, i);
				Assert.Equal(i, Place.Offset(paragraph, at));
				string text = new FlowWriter().Point(at, Merge.From).Unit(paragraph);
				Assert.Equal("<p>가나<b>다라</b><br>마</p>", Merge.Unmark(text));
				string plain = Regex.Replace(text.Replace("<br>", "\n"), "<[^>]*>", "");
				Assert.Equal(i, plain.IndexOf(Merge.From), text);
			}
			Assert.True(Flow.IsBlank("<p><br></p><h2>&nbsp;</h2>"));
			Assert.False(Flow.IsBlank("<ul><li></li></ul>"));
		}

		// ---- 표 ----

		static Node Table(string rows, string attributes = "") { return Html.Fragment("<table" + attributes + "><tbody>" + rows + "</tbody></table>").Children[0]; }

		/// <summary>"a b/c d" 처럼 쓴 표</summary>
		static Node Simple(string text, string attributes = "")
		{
			return Table(string.Concat(text.Split('/').Select(r => "<tr>" + string.Concat(r.Split(' ').Select(c => c.StartsWith("#") ? "<th>" + c.Substring(1) + "</th>" : "<td>" + c.Replace("_", "<br>") + "</td>")) + "</tr>")), attributes);
		}

		/// <summary>표의 글. 제목 셀은 # 을 붙이고 병합한 셀은 모든 칸에 쓴다</summary>
		static string Show(Node table)
		{
			// 저장한 글을 다시 읽어 병합 속성까지 본다
			var again = Html.Fragment(table.OuterHtml()).Children[0];
			return string.Join("/", TableGrid.Matrix(again).Select(r => string.Join(" ", r.Select(c => (c.Name == "th" ? "#" : "") + (TableGrid.Text(c) == "" ? "_" : TableGrid.Text(c).Replace("\n", "+"))))));
		}

		[Test]
		public void LinesAreAddedAndRemoved()
		{
			var table = Simple("#a #b/1 2/3 4", " data-head=\"1\"");
			TableGrid.Insert(table, false, 1, 2);
			Assert.Equal("#a #b/_ _/_ _/1 2/3 4", Show(table));
			TableGrid.Insert(table, false, 0);
			Assert.Equal("#_ #_/a b/_ _/_ _/1 2/3 4", Show(table));
			TableGrid.Insert(table, true, 2);
			Assert.Equal("#_ #_ #_/a b _/_ _ _/_ _ _/1 2 _/3 4 _", Show(table));
			Assert.True(TableGrid.Remove(table, false, 0, 0));
			Assert.True(TableGrid.Remove(table, false, 1, 2));
			Assert.True(TableGrid.Remove(table, true, 2, 2));
			Assert.Equal("#a #b/1 2/3 4", Show(table));
			Assert.False(TableGrid.Remove(table, true, 0, 1));
			// 첫 열이 제목이면 새 첫 열도 제목이다
			table = Simple("#a 1/#b 2");
			TableGrid.Insert(table, true, 0);
			Assert.Equal("#_ a 1/#_ b 2", Show(table));
		}

		[Test]
		public void SpansSurviveLineChanges()
		{
			var table = Table("<tr><td rowspan=\"2\">a</td><td colspan=\"2\">b</td></tr><tr><td>c</td><td>d</td></tr>");
			Assert.Equal("a b b/a c d", Show(table));
			TableGrid.Insert(table, false, 1);
			Assert.Equal("a b b/a _ _/a c d", Show(table));
			TableGrid.Insert(table, true, 2);
			Assert.Equal("a b b b/a _ _ _/a c _ d", Show(table));
			TableGrid.Remove(table, false, 0, 0);
			Assert.Equal("a _ _ _/a c _ d", Show(table));
			Assert.False(TableGrid.Duplicate(table, false, 0, 0));
			Assert.Equal(-1, TableGrid.Move(table, false, 0, 0, 2));
			Assert.False(TableGrid.Sort(table, 1, false));
			// 행을 넘는 병합은 표 안에서 자른다
			Assert.Equal("a b/a _", Show(Table("<tr><td rowspan=\"9\">a</td><td>b</td></tr><tr></tr>")));
		}

		[Test]
		public void LinesMoveAndDuplicate()
		{
			var table = Table("<tr><th>a</th><th>b</th><th>c</th></tr><tr><td>1</td><td>2</td><td>3</td></tr>");
			TableGrid.SetWidths(table, new double[] { 1, 2, 5 });
			Assert.Equal(1, TableGrid.Move(table, true, 0, 0, 2));
			Assert.Equal("#b #a #c/2 1 3", Show(table));
			Assert.Equal(new[] { 25.0, 12.5, 62.5 }, TableGrid.Widths(table).ToArray());
			Assert.Equal(-1, TableGrid.Move(table, true, 0, 1, 1));
			Assert.Equal(-1, TableGrid.Move(table, true, 0, 0, -1));
			Assert.Equal(0, TableGrid.Move(table, false, 1, 1, 0));
			Assert.Equal("#2 #1 #3/b a c", Show(table));
			Assert.True(TableGrid.Duplicate(table, true, 0, 1));
			Assert.Equal("#2 #1 #2 #1 #3/b a b a c", Show(table));
			Assert.Equal(5, TableGrid.Widths(table).Count);
			Assert.True(TableGrid.Duplicate(table, false, 1, 1));
			Assert.Equal("#2 #1 #2 #1 #3/b a b a c/b a b a c", Show(table));
		}

		[Test]
		public void CellsMergeAndSplit()
		{
			var table = Simple("#a #b #c/1 _ 3/4 5 6");
			TableGrid.Merge(table, new Area(1, 0, 2, 1));
			Assert.Equal("#a #b #c/1+4+5 1+4+5 3/1+4+5 1+4+5 6", Show(table));
			TableGrid.Split(table, new Area(1, 0, 2, 1));
			Assert.Equal("#a #b #c/1+4+5 _ 3/_ _ 6", Show(table));
			TableGrid.Clear(table, new Area(0, 0, 1, 1));
			Assert.Equal("#_ #_ #c/_ _ 3/_ _ 6", Show(table));
			TableGrid.Paint(table, new Area(2, 1, 2, 2), "data-tone", "sand");
			Assert.Equal(2, table.Find("td").Count(c => c["data-tone"] == "sand"));
			TableGrid.Paint(table, new Area(0, 0, 2, 2), "data-tone", null);
			Assert.False(table.OuterHtml().Contains("data-tone"));
		}

		[Test]
		public void SortReadsNumbersAndKorean()
		{
			var table = Simple("#이름/₩1,200/_/300원/45%/-7");
			Assert.True(TableGrid.Sort(table, 0, false));
			Assert.Equal("#이름/-7/45%/300원/₩1,200/_", Show(table));
			TableGrid.Sort(table, 0, true);
			Assert.Equal("#이름/₩1,200/300원/45%/-7/_", Show(table));
			table = Simple("#a/항목10/항목2/나/가");
			TableGrid.Sort(table, 0, false);
			Assert.Equal("#a/가/나/항목2/항목10", Show(table));
			Assert.Equal(-1234.5, TableGrid.Number(" -1,234.5 원"));
			Assert.True(double.IsNaN(TableGrid.Number("12,34")) && double.IsNaN(TableGrid.Number("2026-01-02")) && double.IsNaN(TableGrid.Number("")));
		}

		[Test]
		public void TextGoesToExcelAndBack()
		{
			var rows = TableGrid.Split("a\t\"b\n\"\"c\"\"\"\r\nd\te\r\n", '\t');
			Assert.Equal(2, rows.Count);
			Assert.Equal(new[] { "a", "b\n\"c\"" }, rows[0].ToArray());
			var grid = TableGrid.TextGrid(rows);
			Assert.Equal("a\t\"b\n\"\"c\"\"\"\r\nd\te", TableGrid.Lines(grid));
			Assert.Equal("a,\"b,c\"\r\n'=1+1,-5", TableGrid.Csv(Table("<tr><td>a</td><td>b,c</td></tr><tr><td>=1+1</td><td>-5</td></tr>")));
			Assert.Equal("a,,b", TableGrid.Csv(Table("<tr><td colspan=\"2\">a</td><td>b</td></tr>")));
			foreach (var encoding in new[] { new UTF8Encoding(true), Encoding.GetEncoding(949) })
				Assert.Equal("이름 값/가 1", Show(Plain(TableGrid.ReadFile(encoding.GetPreamble().Concat(encoding.GetBytes("이름;값\n가;1\n")).ToArray()))));
			Assert.Equal(null, TableGrid.ReadFile(Encoding.UTF8.GetBytes(" \n")));
		}

		static Node Plain(List<List<Node>> grid)
		{
			var table = new Node("table");
			TableGrid.Rebuild(table, grid);
			return table;
		}

		[Test]
		public void PastedTablesAreRead()
		{
			string excel = "<html xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><head><style>td{color:red}</style></head><body><table><!--StartFragment--><col width=72><tr height=22><td class=xl65 style='text-align:right'>1</td><td><font color=red>둘</font></td></tr><tr><td colspan=2><p>셋</p><p>넷</p></td></tr><!--EndFragment--></table></body></html>";
			var grid = TableGrid.Pasted(excel, "1\t둘\r\n셋\t");
			Assert.Equal("1 둘/셋+넷 셋+넷", Show(Plain(grid)));
			Assert.Equal("right", grid[0][0]["data-align"]);
			Assert.Equal("a b/c d", Show(Plain(TableGrid.Pasted("", "a\tb\nc\td"))));
			Assert.Equal(null, TableGrid.Pasted("", "a\tb\nc"));
			Assert.Equal(null, TableGrid.Pasted("", "\tif\n\tthen"));
			Assert.Equal(null, TableGrid.Pasted("<p>글</p><table><tr><td>a</td></tr></table>", "글 a"));
			Assert.Equal("1", TableGrid.Create(TableGrid.Pasted("", "이름\t값\nㄱ\t1"))["data-head"]);
			Assert.Equal("0", TableGrid.Create(TableGrid.Pasted("", "1\t2\n3\t4"))["data-head"]);
			Assert.Equal("<h2>제목</h2><table><tbody><tr><td>a</td></tr></tbody></table><p>뒤 <b>글</b></p>",
				TableGrid.Mixed("<h2>제목</h2><div><table><tr><td>a</td></tr></table></div><p></p>뒤 <b>글</b><script>x</script>"));
			Assert.Equal(null, TableGrid.Mixed("<p>표 없음</p>"));
			Assert.Equal("", TableGrid.Mixed("<table>" + string.Concat(Enumerable.Repeat("<tr><td>a</td></tr>", 1001)) + "</table>"));
		}

		[Test]
		public void FillGrowsTheTable()
		{
			var table = Simple("#a #b/1 2");
			var area = TableGrid.Fill(table, new Area(1, 1, 1, 1), TableGrid.Pasted("", "x\ty\nz\tw"));
			Assert.Equal("#a #b #_/1 x y/_ z w", Show(table));
			Assert.Equal(new[] { 1, 1, 2, 2 }, new[] { area.Top, area.Left, area.Bottom, area.Right });
			TableGrid.Fill(table, new Area(0, 0, 1, 1), new List<List<Node>> { new List<Node> { TableGrid.TextCell("k") } });
			Assert.Equal("#k #k #_/k k y/_ z w", Show(table));
			TableGrid.Fit(table, s => s.Length * 100);
			Assert.Equal(3, TableGrid.Widths(table).Count);
			Assert.Equal("#_ #_/_ _", Show(TableGrid.Create(2, 2, true)));
		}

		// ---- 병합 ----

		[Test]
		public void SeparateChangesAreBothKept()
		{
			var cases = new[,]
			{
				{ "<p>a</p><p>b</p>", "<p>a1</p><p>b</p>", "<p>a</p><p>b2</p>", "<p>a1</p><p>b2</p>" },
				{ "<p>a</p>", "<p>a</p><p>내 것</p>", "<p>a</p><p>남의 것</p>", "<p>a</p><p>남의 것</p><p>내 것</p>" },
				{ "<p>가나다</p>", "<p>내 가나다</p>", "<p>가나다 끝</p>", "<p>내 가나다 끝</p>" },
				{ "<p>a</p><p>b</p>", "<p>b</p>", "<p>a</p><p>b</p><p>c</p>", "<p>b</p><p>c</p>" },
				// 한쪽이 지운 문단을 다른 쪽이 고쳤으면 남는다
				{ "<p>a</p><p>b</p>", "<p>a</p>", "<p>a</p><p>b!</p>", "<p>a</p><p>b!</p>" },
				{ "<p>a</p><p>b</p>", "<p>a</p><p>b!</p>", "<p>a</p>", "<p>a</p><p>b!</p>" },
				// 커서만 두었던 문단은 지운다
				{ "<p>a</p><p>b</p>", "<p>a</p><p>b\uE000\uE001</p>", "<p>a</p>", "<p>a</p>" },
				{ "<p>값</p>", "<p>값 1</p>", "<p>값 1</p>", "<p>값 1</p>" },
				{ "<p>x</p>", "<p>내</p>", "<p>남</p>", "<p>남내</p>" },
				{ "", "<p>a</p>", "<p>b</p>", "<p>b</p><p>a</p>" },
				{ "<ul><li>a</li><li>b</li></ul>", "<ul><li>a1</li><li>b</li></ul>", "<ul><li>a</li><li>b2</li></ul>", "<ul><li>a1</li><li>b2</li></ul>" }
			};
			for (int i = 0; i < cases.GetLength(0); i++) Assert.Equal(cases[i, 3], Merge.Contents(cases[i, 0], cases[i, 1], cases[i, 2]), cases[i, 1] + " + " + cases[i, 2]);
		}

		static string Boards(string origin, string mine, string theirs, List<string> notes = null)
		{
			return Json.Write(Merge.Value(Json.Parse(origin), Json.Parse(mine), Json.Parse(theirs), notes ?? new List<string>()));
		}

		[Test]
		public void BoardsMergeByItem()
		{
			Assert.Equal("[{\"id\":\"1\",\"text\":\"a!\",\"x\":5},{\"id\":\"3\",\"text\":\"c\"},{\"id\":\"2\",\"text\":\"b\"}]", Boards("[{\"id\":\"1\",\"text\":\"a\",\"x\":1}]",
				"[{\"id\":\"1\",\"text\":\"a!\",\"x\":1},{\"id\":\"2\",\"text\":\"b\"}]", "[{\"id\":\"1\",\"text\":\"a\",\"x\":5},{\"id\":\"3\",\"text\":\"c\"}]"));
			// 번호가 없는 프로젝트 보드는 같은 자리끼리 합친다
			Assert.Equal("[{\"title\":\"a\",\"owner\":\"나\",\"phase\":2}]", Boards("[{\"title\":\"a\",\"owner\":\"\",\"phase\":0}]", "[{\"title\":\"a\",\"owner\":\"나\",\"phase\":0}]", "[{\"title\":\"a\",\"owner\":\"\",\"phase\":2}]"));
			Assert.Equal("null", Boards("[1]", "[1]", "null"));
			Assert.Equal("[2]", Boards("null", "[2]", "null"));
			var notes = new List<string>();
			string merged = Boards("{\"notes\":[{\"id\":\"n\",\"text\":\"안\",\"decision\":\"\"}]}", "{\"notes\":[{\"id\":\"n\",\"text\":\"안\",\"decision\":\"보류\",\"reason\":\"내 사유\"}]}", "{\"notes\":[{\"id\":\"n\",\"text\":\"안\",\"decision\":\"채택\",\"reason\":\"먼저\"}]}", notes);
			Assert.True(merged.Contains("\"decision\":\"채택\"") && merged.Contains("\"reason\":\"먼저\"") && merged.Contains("\"review\":true"), merged);
			Assert.Equal(1, notes.Count);
		}

		[Test]
		public void TitleFollowsTheChangedSide()
		{
			Func<string, string, PageDraft> draft = (title, content) => new PageDraft { Title = title, Content = content };
			var merged = Merge.Drafts(draft("a", "<p>1</p>"), draft("내 제목", "<p>1</p>"), draft("a", "<p>12</p>"), new List<string>());
			Assert.Equal("내 제목", merged.Title);
			Assert.Equal("<p>12</p>", merged.Content);
		}
	}

	/// <summary>본문 편집기. 창을 띄우지 않고 배치만 한다</summary>
	class PageEditorTests
	{
		internal static Editor Make(string html, double width = 900)
		{
			Dialogs.Quiet = true;
			var editor = new Editor(src => null, node => new TextBlock { Text = node["data-macro"] });
			Capture.Settle(new ScrollViewer { Content = editor, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, width, 700);
			editor.Load(html);
			Lay(editor);
			return editor;
		}

		static void Lay(Editor editor)
		{
			editor.UpdateLayout();
			Capture.Pump();
		}

		static Paragraph At(Editor editor, int paragraph) { return editor.Box.Document.Blocks.SelectMany(Place.Paragraphs).ElementAt(paragraph); }

		/// <summary>문단의 몇 번째 글자에 커서를 둔다</summary>
		static void Caret(Editor editor, int paragraph, int offset)
		{
			editor.Caret(Place.At(At(editor, paragraph), offset));
			Lay(editor);
		}

		static void Choose(Editor editor, int from, int start, int to, int end)
		{
			editor.Box.Selection.Select(Place.At(At(editor, from), start), Place.At(At(editor, to), end));
			Lay(editor);
		}

		/// <summary>글자를 하나씩 친다</summary>
		static void Write(Editor editor, string text)
		{
			if (editor.Type(text)) return;
			editor.Box.CaretPosition.InsertTextInRun(text);
			var at = editor.Box.CaretPosition;
			editor.Caret(at.GetTextInRun(LogicalDirection.Forward).StartsWith(text) ? at.GetPositionAtOffset(text.Length) : at);
			Lay(editor);
		}

		static void Press(Editor editor, Key key, ModifierKeys mods = ModifierKeys.None)
		{
			if (!editor.Press(key, mods))
			{
				var command = key == Key.Back ? EditingCommands.Backspace : key == Key.Delete ? EditingCommands.Delete : key == Key.Down ? EditingCommands.MoveDownByLine : key == Key.Up ? EditingCommands.MoveUpByLine : key == Key.Right ? EditingCommands.MoveRightByCharacter : EditingCommands.MoveLeftByCharacter;
				command.Execute(null, editor.Box);
			}
			Lay(editor);
		}

		static int CaretAt(Editor editor)
		{
			return editor.Box.Document.Blocks.SelectMany(Place.Paragraphs).ToList().IndexOf(editor.Box.CaretPosition.Paragraph);
		}

		[Test]
		public void TypingAndEnter()
		{
			var editor = Make("");
			Assert.Equal("", editor.Html);
			Write(editor, "가나다");
			Assert.Equal("<p>가나다</p>", editor.Html);
			Press(editor, Key.Enter);
			Write(editor, "라");
			Assert.Equal("<p>가나다</p><p>라</p>", editor.Html);
			Press(editor, Key.Enter, ModifierKeys.Shift);
			Write(editor, "마");
			Assert.Equal("<p>가나다</p><p>라<br>마</p>", editor.Html);
			Caret(editor, 0, 1);
			Press(editor, Key.Enter);
			Assert.Equal("<p>가</p><p>나다</p><p>라<br>마</p>", editor.Html);
			Press(editor, Key.Back);
			Assert.Equal("<p>가나다</p><p>라<br>마</p>", editor.Html);
		}

		[Test]
		public void HeadingAndCodeEnter()
		{
			var editor = Make("<h2>제목</h2><pre>a</pre>");
			Caret(editor, 0, 2);
			Press(editor, Key.Enter);
			Write(editor, "본문");
			Assert.Equal("<h2>제목</h2><p>본문</p><pre>a</pre>", editor.Html);
			Caret(editor, 2, 1);
			Press(editor, Key.Enter);
			Write(editor, "b");
			Assert.Equal("<h2>제목</h2><p>본문</p><pre>a\nb</pre>", editor.Html);
			Press(editor, Key.Enter, ModifierKeys.Shift);
			Write(editor, "밖");
			Assert.Equal("<h2>제목</h2><p>본문</p><pre>a\nb</pre><p>밖</p>", editor.Html);
			Caret(editor, 1, 0);
			editor.BlockName = "h3";
			Assert.True(editor.Html.Contains("<h3>본문</h3>"), editor.Html);
			Assert.Equal("h3", editor.BlockName);
			// 제목과 본문을 합쳐도 저장하지 않는 크기가 남지 않는다
			Press(editor, Key.Back);
			Assert.True(editor.Html.StartsWith("<h2>제목본문</h2>"), editor.Html);
		}

		[Test]
		public void InlineFormats()
		{
			var editor = Make("<p>가나다라</p><h2>제목 글</h2>");
			Choose(editor, 0, 1, 0, 3);
			editor.Bold();
			Assert.Equal("<p>가<b>나다</b>라</p><h2>제목 글</h2>", editor.Html);
			Assert.True(editor.IsBold);
			editor.Italic();
			editor.Underline();
			Assert.True(editor.Html.StartsWith("<p>가<b><i><u>나다</u></i></b>라</p>"), editor.Html);
			editor.Bold();
			editor.Italic();
			editor.Underline();
			Assert.Equal("<p>가나다라</p><h2>제목 글</h2>", editor.Html);
			Choose(editor, 1, 0, 1, 2);
			Assert.False(editor.IsBold);
			editor.Bold();
			Assert.True(editor.Html.EndsWith("<h2><b>제목</b> 글</h2>"), editor.Html);
			editor.Bold();
			Assert.True(editor.Html.EndsWith("<h2>제목 글</h2>"), editor.Html);
			for (int i = 0; i < 3; i++) editor.Undo();
			Assert.True(editor.Html.StartsWith("<p>가<b><i>나다</i></b>라</p>") || editor.CanRedo, editor.Html);
		}

		[Test]
		public void ListsAndChecks()
		{
			var editor = Make("<p>a</p><p>b</p><p>c</p>");
			Choose(editor, 0, 0, 1, 1);
			editor.ToggleList("ul");
			Assert.Equal("<ul><li>a</li><li>b</li></ul><p>c</p>", editor.Html);
			editor.ToggleList("ol");
			Assert.Equal("<ol><li>a</li><li>b</li></ol><p>c</p>", editor.Html);
			editor.ToggleCheck();
			Assert.Equal("<ul class=\"check\"><li>a</li><li>b</li></ul><p>c</p>", editor.Html);
			Lay(editor);
			var boxes = editor.CheckBoxes().ToList();
			Assert.Equal(2, boxes.Count);
			Assert.True(boxes[0].Value.X >= 0 && boxes[1].Value.Y > boxes[0].Value.Y);
			editor.Check(boxes[1].Key);
			Assert.True(editor.Html.Contains("<li data-done=\"1\">b</li>"), editor.Html);
			// 끝낸 항목 뒤에 만든 새 항목은 끝내지 않은 것이다
			Caret(editor, 1, 1);
			Press(editor, Key.Enter);
			Write(editor, "새 일");
			Assert.Equal("<ul class=\"check\"><li>a</li><li data-done=\"1\">b</li><li>새 일</li></ul><p>c</p>", editor.Html);
			editor.Assign(editor.CaretCheck, new[] { "김민지", "김" }, "김민지", "2026-01-02");
			editor.Assign(editor.CaretCheck, new[] { "김민지", "김" }, "김", "2026-03-04");
			Assert.True(editor.Html.Contains("<li>새 일 @김 2026-03-04</li>"), editor.Html);
			Caret(editor, 2, 17);
			Press(editor, Key.Enter);
			// 빈 항목에서 한 번 더 누르면 목록을 끝낸다
			Caret(editor, 3, 0);
			Press(editor, Key.Enter);
			Write(editor, "밖");
			Assert.True(editor.Html.EndsWith("2026-03-04</li></ul><p>밖</p><p>c</p>"), editor.Html);
			Caret(editor, 1, 0);
			Press(editor, Key.Back);
			Assert.True(editor.Html.StartsWith("<ul class=\"check\"><li>a</li></ul><p>b</p><ul class=\"check\"><li>새 일"), editor.Html);
			Caret(editor, 0, 0);
			editor.ToggleList("ul");
			Assert.True(editor.Html.StartsWith("<p>a</p><p>b</p>"), editor.Html);
		}

		[Test]
		public void NestedListsKeepTheirPlace()
		{
			var editor = Make("<ul><li>a<ul><li>b</li><li>c</li></ul></li><li>d</li></ul>");
			Caret(editor, 1, 0);
			Press(editor, Key.Back);
			Assert.Equal("<ul><li>a</li><li>b<ul><li>c</li></ul></li><li>d</li></ul>", editor.Html);
			editor.Undo();
			Assert.Equal("<ul><li>a<ul><li>b</li><li>c</li></ul></li><li>d</li></ul>", editor.Html);
		}

		[Test]
		public void LinksImagesAndMacros()
		{
			var editor = Make("<p>가나다</p>");
			Choose(editor, 0, 0, 0, 2);
			editor.SetLink("https://a.kr", "x");
			Assert.Equal("<p><a href=\"https://a.kr\">가나</a>다</p>", editor.Html);
			Caret(editor, 0, 1);
			Assert.Equal("https://a.kr", editor.Link);
			editor.SetLink("/pages/3", "x");
			Assert.Equal("<p><a href=\"/pages/3\">가나</a>다</p>", editor.Html);
			Choose(editor, 0, 0, 0, 3);
			editor.SetLink("https://b.kr", "x");
			Assert.Equal("<p><a href=\"https://b.kr\">가나다</a></p>", editor.Html);
			Caret(editor, 0, 3);
			editor.Load("<p>끝</p>");
			Caret(editor, 0, 1);
			editor.Paste(Clips.Make("https://c.kr/a", ""));
			Assert.Equal("<p>끝<a href=\"https://c.kr/a\">https://c.kr/a</a>&nbsp;</p>", editor.Html);
			editor.InsertImage("11111111-1111-1111-1111-111111111111", "그림 \"1\"");
			Assert.True(editor.Html.EndsWith("<img src=\"/api/files/11111111-1111-1111-1111-111111111111\" alt=\"그림 &quot;1&quot;\"></p>"), editor.Html);
			editor.InsertMacro("include", "7");
			Assert.True(editor.Html.EndsWith("</p><div data-macro=\"include\" data-page=\"7\"></div><p><br></p>"), editor.Html);
			Write(editor, "뒤");
			Assert.True(editor.Html.EndsWith("</div><p>뒤</p>"), editor.Html);
			Assert.Equal(editor.Html, Sanitizer.Clean(editor.Html));
		}

		[Test]
		public void UndoAndRedo()
		{
			var editor = Make("<p>a</p><p>b</p>");
			Caret(editor, 0, 1);
			Write(editor, "1");
			Write(editor, "2");
			editor.Commit();
			Write(editor, "3");
			Press(editor, Key.Z, ModifierKeys.Control);
			Assert.Equal("<p>a12</p><p>b</p>", editor.Html);
			Assert.Equal(0, CaretAt(editor));
			Assert.Equal(3, Place.Offset(At(editor, 0), editor.Box.CaretPosition));
			Press(editor, Key.Z, ModifierKeys.Control);
			Assert.Equal("<p>a</p><p>b</p>", editor.Html);
			Press(editor, Key.Y, ModifierKeys.Control);
			Press(editor, Key.Z, ModifierKeys.Control | ModifierKeys.Shift);
			Assert.Equal("<p>a123</p><p>b</p>", editor.Html);
			Assert.False(editor.CanRedo);
			editor.Undo();
			editor.Undo();
			editor.Undo();
			Assert.Equal("<p>a</p><p>b</p>", editor.Html);
		}

		static Editor Pasted(string html, string text, Action<string, double> progress = null)
		{
			var editor = Make(html);
			editor.Progress = progress;
			editor.Caret(Place.At(Place.Paragraphs(editor.Box.Document.Blocks.FirstBlock).First(), 1));
			var data = new DataObject();
			data.SetData(DataFormats.UnicodeText, text);
			editor.Paste(data);
			return editor;
		}

		[Test]
		public void ManyLinesPasteAtOnce()
		{
			// 몇 줄이든 같은 모양으로 들어간다. 첫 줄과 끝 줄은 커서 자리의 글에 잇는다
			Assert.Equal("<p>가a</p><p><br></p><p>b나</p>", Pasted("<p>가나</p>", "a\r\n\r\nb").Html);
			Assert.Equal("<p>가a</p><p><br></p><p>b</p><p>&nbsp;c &nbsp;d&nbsp;</p><p>e&lt;f&gt;&amp;</p><p>g나</p>", Pasted("<p>가나</p>", "a\r\n\r\nb\r\n c  d \r\ne<f>&\r\ng").Html);
			var one = Pasted("<p>가나</p>", "a\nb\nc\nd\ne");
			Assert.Equal("<p>가a</p><p>b</p><p>c</p><p>d</p><p>e나</p>", one.Html);
			Assert.Equal(one.Html, Make(one.Html).Html);
			one.Undo();
			Assert.Equal("<p>가나</p>", one.Html);
			// 목록 안에서는 항목으로 나뉜다
			Assert.Equal("<ul><li>가a</li><li>b</li><li>c</li><li>d나</li></ul>", Pasted("<ul><li>가나</li></ul>", "a\nb\nc\nd").Html.Replace("<p>", "").Replace("</p>", ""));
			// 천 줄을 넣어도 멈추지 않는다
			var watch = System.Diagnostics.Stopwatch.StartNew();
			var told = new List<string>();
			var parts = new List<double>();
			var big = Pasted("<p>가나</p>", string.Join("\r\n", Enumerable.Range(0, 1200).Select(i => "붙여넣는 줄 " + i + " 입니다.")), (text, part) => { told.Add(text); parts.Add(part); });
			// 많으면 얼마나 했는지 알리고, 끝나면 지운다
			Assert.True(told.Count > 3 && told[0].Contains("1200줄") && told.Last() == null, string.Join(" | ", told));
			Assert.True(parts.Take(parts.Count - 1).SequenceEqual(parts.Take(parts.Count - 1).OrderBy(x => x)) && parts[parts.Count - 2] == 1, "진행 정도는 늘기만 한다");
			Assert.Equal("붙여넣는 줄 1199 입니다.나", Place.Text((Paragraph)big.Box.Document.Blocks.LastBlock));
			Assert.Equal(1200, big.Box.Document.Blocks.Count);
			Assert.True(watch.ElapsedMilliseconds < 3000, "1200줄 붙여넣기 " + watch.ElapsedMilliseconds + " ms");
		}

		[Test]
		public void LineBreaksAndCaretSurviveSmallSlips()
		{
			// 문단 안의 줄바꿈은 목록으로 바꿔도 남는다
			var editor = Make("<p>가\n나</p>");
			Choose(editor, 0, 0, 0, 1);
			editor.ToggleList("ul");
			Assert.Equal("<ul><li>가<br>나</li></ul>", editor.Html);
			Assert.Equal(editor.Html, Make(editor.Html).Html);

			// 코드 블록 맨 앞에 커서가 있어도 첫 빈 줄이 남는다
			editor = Make("<pre><br>코드</pre>");
			Caret(editor, 0, 0);
			Write(editor, "x");
			editor.Undo();
			Caret(editor, 0, 0);
			Assert.Equal("<pre><br>코드</pre>", Merge.Unmark(editor.Marked()));

			// 표 아래 빈 줄에 둔 커서는 다른 사람의 변경이 들어와도 그 자리에 있다
			editor = Make("<p>a</p>" + Grid2);
			var below = (Paragraph)editor.Box.Document.Blocks.LastBlock;
			editor.Caret(below.ContentStart);
			editor.Accept(Merge.Contents(editor.Html, editor.Marked(), "<p>a!</p>" + Grid2));
			Assert.True(editor.Html.StartsWith("<p>a!</p>"));
			Assert.True(editor.Box.CaretPosition.Paragraph == below, "커서가 바뀐 문단으로 옮겨 갔다");
		}

		[Test]
		public void CaretMarksDoNotRewriteUntouchedBlocks()
		{
			// 마크다운에서 가져온 표처럼 태그 사이에 줄바꿈이 있고 빈 칸이 있다
			string table = "<table>\n<tbody>\n<tr>\n<td>a</td>\n<td></td>\n</tr>\n</tbody>\n</table>";
			var editor = Make(table + "<p>글</p>");
			string html = editor.Html;
			Assert.True(html.Contains("<td></td>"), html);
			editor.Caret(editor.Box.Document.Blocks.LastBlock.ContentEnd);
			Assert.Equal(html, Merge.Unmark(editor.Marked()), "커서만 두었는데 내가 고친 것으로 보인다");
			// 다른 사람이 글만 고치면 표는 그대로다
			Assert.Equal(html.Replace("<p>글</p>", "<p>글!</p>"), Merge.Unmark(Merge.Contents(html, editor.Marked(), html.Replace("<p>글</p>", "<p>글!</p>"))));
		}

		[Test]
		public void RemoteChangesKeepCaretAndUndo()
		{
			var editor = Make("<p>a</p><p>b</p>");
			Caret(editor, 1, 1);
			Write(editor, "내 글");
			var kept = At(editor, 0);
			string merged = Merge.Contents("<p>a</p><p>b</p>", editor.Marked(), "<p>새 문단</p><p>a</p><p>앞 b</p>");
			editor.Accept(merged);
			Assert.Equal("<p>새 문단</p><p>a</p><p>앞 b내 글</p>", editor.Html);
			// 그대로인 문단은 요소를 유지한다
			Assert.True(At(editor, 1) == kept);
			Assert.Equal(2, CaretAt(editor));
			Assert.Equal(6, Place.Offset(At(editor, 2), editor.Box.CaretPosition));
			// 내 입력만 되돌린다
			editor.Undo();
			Assert.Equal("<p>새 문단</p><p>a</p><p>앞 b</p>", editor.Html);
			editor.Redo();
			Assert.Equal("<p>새 문단</p><p>a</p><p>앞 b내 글</p>", editor.Html);
		}

		static string Show(Editor editor)
		{
			var table = Html.Fragment(editor.Html).Find("table")[0];
			return string.Join("/", TableGrid.Matrix(table).Select(r => string.Join(" ", r.Select(c => TableGrid.Text(c) == "" ? "_" : TableGrid.Text(c)))));
		}

		const string Grid2 = "<table><tbody><tr><td>a</td><td>b</td></tr><tr><td>1</td><td>2</td></tr></tbody></table>";

		[Test]
		public void TableKeys()
		{
			var editor = Make(Grid2 + "<p>밖</p>");
			var tools = editor.Tables;
			Caret(editor, 0, 0);
			Assert.True(tools.Current != null && !tools.Ranged);
			Press(editor, Key.Tab);
			Assert.Equal(1, CaretAt(editor));
			Press(editor, Key.Tab, ModifierKeys.Shift);
			Press(editor, Key.Tab, ModifierKeys.Shift);
			Assert.Equal(0, CaretAt(editor));
			Press(editor, Key.Down);
			Assert.Equal(2, CaretAt(editor));
			Press(editor, Key.Up);
			Assert.Equal(0, CaretAt(editor));
			Caret(editor, 3, 0);
			Press(editor, Key.Tab);
			Assert.Equal("a b/1 2/_ _", Show(editor));
			Assert.Equal(4, CaretAt(editor));
			Press(editor, Key.Up, ModifierKeys.Alt);
			Assert.Equal("a b/_ _/1 2", Show(editor));
			Caret(editor, 0, 0);
			Press(editor, Key.Enter, ModifierKeys.Control);
			Assert.Equal("a b/_ _/_ _/1 2", Show(editor));
			Caret(editor, 0, 0);
			Press(editor, Key.A, ModifierKeys.Control);
			Assert.False(tools.Ranged);
			Assert.Equal("a", editor.Quote);
			Press(editor, Key.A, ModifierKeys.Control);
			Assert.Equal(8, tools.Chosen().Count);
			Assert.False(editor.Press(Key.A, ModifierKeys.Control));
			Press(editor, Key.Escape);
			Assert.True(tools.Current == null);
			Caret(editor, 0, 0);
			Press(editor, Key.Down, ModifierKeys.Shift);
			Assert.True(tools.Ranged);
			Press(editor, Key.Right, ModifierKeys.Shift);
			Assert.Equal(4, tools.Chosen().Count);
			Press(editor, Key.Delete);
			Assert.Equal("_ _/_ _/_ _/1 2", Show(editor));
			editor.Undo();
			Assert.Equal("a b/_ _/_ _/1 2", Show(editor));
			// 셀에서 Enter 는 줄을 나눈다
			Caret(editor, 0, 1);
			Press(editor, Key.Enter);
			Write(editor, "z");
			Assert.True(editor.Html.Contains("<td>a<br>z</td>"), editor.Html);
		}

		[Test]
		public void TableActions()
		{
			var editor = Make(Grid2);
			var tools = editor.Tables;
			var notes = new List<string>();
			editor.Say = editor.Warn = notes.Add;
			Caret(editor, 0, 0);
			tools.Act("rowAbove");
			tools.Act("colRight");
			Assert.Equal("_ _ _/a _ b/1 _ 2", Show(editor));
			tools.Act("dropCols");
			Assert.Equal("열 1개를 삭제했습니다.", notes.Last());
			Assert.Equal("_ _/a b/1 2", Show(editor));
			tools.ClickLine(tools.Current, false, 2, false);
			tools.ClickLine(tools.Current, false, 1, true);
			Assert.Equal(4, tools.Chosen().Count);
			tools.Act("copyRows");
			Assert.Equal("_ _/a b/1 2/a b/1 2", Show(editor));
			tools.Act("drop");
			Assert.Equal("_ _/a b/1 2", Show(editor));
			tools.ClickLine(tools.Current, true, 0, false);
			tools.Act("sortUp");
			Assert.Equal("1 2/a b/_ _", Show(editor));
			tools.Act("sortDown");
			Assert.Equal("a b/1 2/_ _", Show(editor));
			tools.Move(true, 0, 0, 2);
			Assert.Equal("b a/2 1/_ _", Show(editor));
			tools.Pick(tools.Current, new Area(0, 0, 1, 1));
			tools.Act("merge");
			Assert.Equal("b\na\n2\n1 b\na\n2\n1/b\na\n2\n1 b\na\n2\n1/_ _", Show(editor));
			tools.Move(false, 0, 0, 2);
			Assert.Equal("병합한 셀을 분할하면 옮길 수 있습니다", notes.Last());
			tools.Act("split");
			Assert.Equal("b\na\n2\n1 _/_ _/_ _", Show(editor));
			tools.Paint("data-tone", "sand");
			tools.Paint("data-align", "right");
			tools.Act("head");
			tools.Act("number");
			tools.Act("side");
			tools.Act("fixed");
			var table = Html.Fragment(editor.Html).Find("table")[0];
			Assert.Equal("1", table["data-head"]);
			Assert.Equal("1", table["data-number"]);
			Assert.True(int.Parse(table["width"]) > 500, table["width"]);
			Assert.True(editor.Html.Contains("data-tone=\"sand\" data-align=\"right\""), editor.Html);
			Assert.Equal(editor.Html, Sanitizer.Clean(editor.Html));
			tools.Act("fit");
			Assert.Equal(2, TableGrid.Widths(Html.Fragment(editor.Html).Find("table")[0]).Count);
			tools.MoveBoundary(tools.Current, 1, 30);
			Assert.Equal(null, tools.Current);
			Caret(editor, 0, 0);
			tools.Act("even");
			Assert.False(editor.Html.Contains("colgroup"));
			tools.Act("remove");
			Assert.Equal("", editor.Html);
			Assert.Equal("표를 삭제했습니다.", notes.Last());
			while (editor.CanUndo) editor.Undo();
			Assert.Equal(Grid2, editor.Html);
			while (editor.CanRedo) editor.Redo();
			Assert.Equal("", editor.Html);
			editor.Tables.Create(3, 4, true);
			Assert.Equal("_ _ _ _/_ _ _ _/_ _ _ _", Show(editor));
			Assert.Equal(4, Html.Fragment(editor.Html).Find("th").Count);
		}

		[Test]
		public void EveryTableMenuWorks()
		{
			var editor = Make("<table><tbody><tr><td>3</td><td>b</td></tr><tr><td>1</td><td>2</td></tr></tbody></table>");
			string csv = null;
			editor.Tables.Csv += text => csv = text;
			Func<string, string, string> choose = (mode, item) =>
			{
				while (editor.CanUndo) editor.Undo();
				Caret(editor, 0, 0);
				Dialogs.Expect("메뉴 " + mode, item);
				Dialogs.Popup(editor.Tables.Menu(mode), null);
				Lay(editor);
				return editor.Html.Contains("<table") ? Show(editor) : "";
			};
			Assert.Equal("_ _/3 b/1 2", choose("행", "위에 행 추가"));
			Assert.Equal("3 b/_ _/1 2", choose("행", "아래에 행 추가"));
			Assert.Equal("3 b/3 b/1 2", choose("행", "행 복제"));
			Assert.Equal("1 2/3 b", choose("행", "아래로 이동"));
			Assert.Equal("_ _/1 2", choose("행", "내용 지우기"));
			Assert.Equal("1 2", choose("행", "행 삭제"));
			Assert.Equal("1 2/3 b", choose("열", "오름차순 정렬"));
			Assert.Equal("3 b/1 2", choose("열", "내림차순 정렬"));
			Assert.Equal("_ 3 b/_ 1 2", choose("열", "왼쪽에 열 추가"));
			Assert.Equal("3 _ b/1 _ 2", choose("열", "오른쪽에 열 추가"));
			Assert.Equal("3 3 b/1 1 2", choose("열", "열 복제"));
			Assert.Equal("b 3/2 1", choose("열", "오른쪽으로 이동"));
			Assert.Equal("b/2", choose("열", "열 삭제"));
			Assert.Equal("_ b/1 2", choose("셀", "내용 지우기"));
			choose("셀", "배경색 > 살구");
			Assert.True(editor.Html.Contains("data-tone=\"peach\""));
			choose("셀", "가운데 정렬");
			Assert.True(editor.Html.Contains("data-align=\"center\""));
			choose("표", "행 번호 표시");
			Assert.True(editor.Html.Contains("data-number=\"1\""));
			choose("표", "표 전체 선택");
			Assert.Equal(4, editor.Tables.Chosen().Count);
			choose("표", "표 복사 (엑셀에 붙여넣기)");
			Assert.Equal("3\tb\r\n1\t2", Clips.Text(editor.Copied));
			choose("표", "CSV로 저장...");
			Assert.Equal("3,b\r\n1,2", csv);
			Assert.Equal("", choose("표", "표 삭제"));
			Dialogs.Done();
		}

		[Test]
		public void CopyCutAndPasteCells()
		{
			var editor = Make("<table><tbody><tr><td>1</td><td><b>2</b></td></tr><tr><td>3,000원</td><td>x</td></tr></tbody></table><p>끝</p>");
			var tools = editor.Tables;
			Caret(editor, 0, 0);
			tools.Pick(tools.Current, new Area(0, 0, 1, 1));
			Assert.Equal("합계 3,003　평균 1,001", tools.Sum());
			editor.Copy();
			var copied = editor.Copied;
			Assert.Equal("1\t2\r\n3,000원\tx", Clips.Text(copied));
			Assert.True(Clips.Html(copied).Contains("<b>2</b>"));
			Caret(editor, 4, 1);
			editor.Paste(copied);
			Assert.Equal(2, Regex.Matches(editor.Html, "<table").Count);
			Assert.True(editor.Html.Contains("<b>2</b>"), editor.Html);
			editor.Undo();
			Caret(editor, 3, 0);
			editor.Paste(copied);
			Assert.Equal("1 2 _/3,000원 1 2/_ 3,000원 x", Show(editor));
			editor.Undo();
			Caret(editor, 0, 0);
			tools.Pick(tools.Current, new Area(0, 0, 0, 1));
			editor.Cut();
			Assert.Equal("_ _/3,000원 x", Show(editor));
			tools.Pick(tools.Current, new Area(0, 0, 0, 1));
			editor.Paste(Clips.Make("같은 값", ""));
			Assert.Equal("같은 값 같은 값/3,000원 x", Show(editor).Replace("같은\u00a0값", "같은 값"));
			// 셀 하나에는 글로 붙인다
			Caret(editor, 3, 1);
			editor.Paste(Clips.Make("y", ""));
			Assert.True(editor.Html.Contains("<td>xy</td>"), editor.Html);
			// 여러 줄은 문단으로 나눈다
			Caret(editor, 4, 1);
			editor.Paste(Clips.Make("1\r\n2", ""));
			Assert.True(editor.Html.EndsWith("<p>끝1</p><p>2</p>"), editor.Html);
			var warned = "";
			editor.Warn = text => warned = text;
			editor.Paste(Clips.Make(string.Join("\n", Enumerable.Repeat("a\tb", 1001)), ""));
			Assert.True(warned.Contains("1000행"));
			// 문단을 복사하면 글과 서식을 함께 준다
			editor.Load("<p>가<b>나</b></p><ul><li>다</li></ul>");
			Choose(editor, 0, 1, 1, 1);
			editor.Copy();
			Assert.Equal("나\r\n다", Clips.Text(editor.Copied));
			Assert.True(Clips.Html(editor.Copied).Contains("<p><b>나</b></p><ul><li>다</li></ul>"));
			editor.Cut();
			Assert.True(editor.Html.StartsWith("<p>가"), editor.Html);
		}

		[Test]
		public void GeometryFindsCells()
		{
			var editor = Make("<p>앞</p><table data-number=\"1\"><tbody><tr><th>a</th><th>b</th><th>c</th></tr><tr><td rowspan=\"2\">긴 글<br>둘째 줄</td><td>1</td><td>2</td></tr><tr><td colspan=\"2\">3</td></tr></tbody></table><p>뒤</p>");
			var lines = editor.Grids().Single();
			Assert.Equal(4, lines.Ys.Length);
			Assert.Equal(4, lines.Xs.Length);
			Assert.True(lines.Ys[0] < lines.Ys[1] && lines.Ys[1] < lines.Ys[2] && lines.Ys[2] < lines.Ys[3], string.Join(" ", lines.Ys));
			foreach (var spot in lines.Map.Spots)
			{
				var rect = lines.Of(spot.Area);
				var text = spot.Cell.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward);
				Assert.True(rect.Contains(text.TopLeft) && rect.Contains(text.BottomLeft), rect + " " + text);
				Assert.True(lines.At(new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2)) == spot);
			}
			Assert.Equal(new[] { 0, 1, 2 }, new[] { lines.Map.Number(0), lines.Map.Number(1), lines.Map.Number(2) });
			// 열이 많으면 줄이지 않고 옆으로 넘긴다
			editor.Load("<p>글</p><table><tbody><tr>" + string.Concat(Enumerable.Repeat("<td>a</td>", 13)) + "</tr></tbody></table>");
			Lay(editor);
			Assert.True(editor.Box.ActualWidth >= 1600, editor.Box.ActualWidth.ToString());
			Assert.True(At(editor, 0).Margin.Right > 600);
		}

		[Test]
		public void RemotePatchHoldsThePickedCells()
		{
			var editor = Make("<p>a</p>" + Grid2);
			Caret(editor, 1, 0);
			editor.Tables.Pick(editor.Tables.Current, new Area(1, 0, 1, 1));
			editor.Accept(Merge.Contents(editor.Html, editor.Marked(), "<p>a!</p>" + Grid2.Replace("<td>b</td>", "<td>b!</td>")));
			Lay(editor);
			Assert.Equal("a b!/1 2", Show(editor));
			Assert.True(editor.Tables.Ranged);
			editor.Accept(Merge.Contents(editor.Html, editor.Marked(), "<p>a!</p>" + Grid2.Replace("<td>2</td>", "<td>9</td>")));
			Lay(editor);
			Assert.False(editor.Tables.Ranged);
		}

		[Test]
		public void SearchAndQuote()
		{
			var editor = Make("<p>사과 바나나 사과</p><p>사과</p>");
			Assert.True(editor.Find("사과"));
			Assert.Equal("사과", editor.Quote);
			editor.Find("사과");
			Assert.Equal(7, Place.Offset(At(editor, 0), editor.Box.Selection.Start));
			editor.Find("사과");
			editor.Find("사과");
			Assert.Equal(0, Place.Offset(At(editor, 0), editor.Box.Selection.Start));
			editor.Find("사과", true);
			Assert.True(editor.Box.Selection.Start.Paragraph == At(editor, 1));
			Assert.False(editor.Find("포도"));
		}

		[Test]
		public void BigTableStaysUsable()
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			Func<string, long> lap = name =>
			{
				long ms = watch.ElapsedMilliseconds;
				File.AppendAllText(System.IO.Path.Combine(Paths.Data, "..", "big-table.txt"), name + " " + ms + "\r\n");
				watch.Restart();
				return ms;
			};
			string row = "<tr>" + string.Concat(Enumerable.Range(0, 10).Select(i => "<td>값 " + i + "</td>")) + "</tr>";
			var editor = Make("<table><tbody>" + string.Concat(Enumerable.Repeat(row, 1000)) + "</tbody></table>");
			long load = lap("load");
			Caret(editor, 5000, 1);
			lap("caret");
			Write(editor, "!");
			long type = lap("type");
			editor.Tables.Act("rowBelow");
			Lay(editor);
			long insert = lap("insert");
			Assert.Equal(1001, Regex.Matches(editor.Html, "<tr>").Count);
			lap("html");
			Assert.True(load < 15000 && type < 5000 && insert < 15000, "load " + load + " type " + type + " insert " + insert);
		}
	}

	/// <summary>문서 화면과 옆 패널. 창을 띄우지 않고 단추와 명령을 직접 부른다</summary>
	class PageViewTests
	{
		static int count;

		static void With(string loginId, string password, Action<Shell> job)
		{
			Dialogs.Quiet = true;
			var shell = new Shell(Session.Login(loginId, password), false);
			try
			{
				job(shell);
				Dialogs.Done();
			}
			finally { shell.Close(); }
		}

		/// <summary>관리자로 새 팀에 문서를 하나 만들어 연다</summary>
		static void Open(string content, string board, Action<Shell, PageView> job, string kind = "페이지")
		{
			var admin = Actor.Admin();
			long page = admin.Page(Team(admin), "문서", kind);
			if (content != "" || board != null) admin.Put(page, "문서", content, board);
			With("admin", "root", shell => job(shell, Show(shell, page)));
		}

		static long Team(Actor admin) { return admin.Write(() => Pages.CreateSpace("문서팀" + ++count)).Id; }

		static PageView Show(Shell shell, long page)
		{
			shell.Open("page:" + page);
			Capture.Settle((FrameworkElement)shell.Content, 1400, 900);
			return Below(shell.Content).OfType<PageView>().Single();
		}

		static IEnumerable<object> Below(object root)
		{
			yield return root;
			var element = root as DependencyObject;
			if (element == null) yield break;
			foreach (object child in LogicalTreeHelper.GetChildren(element)) foreach (object inner in Below(child)) yield return inner;
		}

		static List<T> All<T>(Shell shell, string name) where T : DependencyObject { return Below(shell.Content).OfType<T>().Where(c => AutomationProperties.GetName(c) == name).ToList(); }

		static T One<T>(Shell shell, string name) where T : DependencyObject
		{
			var found = All<T>(shell, name);
			Assert.Equal(1, found.Count, name);
			return found[0];
		}

		static void Press(Shell shell, string name) { Dialogs.Click(One<Button>(shell, name)); }

		static bool Shown(Shell shell, string text) { return Below(shell.Content).OfType<TextBlock>().Any(t => t.Text.Contains(text)); }

		static void Name(Shell shell, string text) { One<TextBox>(shell, "페이지 제목").Text = text; }

		static void Write(PageView view, string html) { view.Editor.Insert(html, false); }

		static string Temp(string name, string text)
		{
			string path = Path.Combine(Paths.Data, name);
			File.WriteAllText(path, text);
			return path;
		}

		static string Png(string name)
		{
			string path = Path.Combine(Paths.Data, name);
			var image = System.Windows.Media.Imaging.BitmapSource.Create(4, 4, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, new byte[64], 16);
			var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
			png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
			using (var stream = File.Create(path)) png.Save(stream);
			return path;
		}

		[Test]
		public void SavesDraftVersionAndNote()
		{
			var admin = Actor.Admin();
			Open("<p>처음</p>", null, (shell, view) =>
			{
				Assert.Equal("문서", view.Title);
				Name(shell, "새 제목");
				Write(view, "<p>더한 글</p>");
				Assert.True(view.Flush());
				Assert.Equal("<p>처음</p><p>더한 글</p>", admin.Get(view.Id).Content);
				Assert.Equal("새 제목", admin.Get(view.Id).Title);
				Assert.Equal(0, admin.History(view.Id).Count, "초안만 저장한다");
				shell.Run("save");
				Assert.Equal("저장", admin.History(view.Id)[0].Reason);

				Name(shell, "셋째");
				Dialogs.Expect("저장", new[] { " 오타 " });
				Press(shell, "변경 사유를 적고 저장");
				Assert.Equal("오타", admin.History(view.Id)[0].Note);
				Dialogs.Expect("저장", new[] { "또" });
				Dialogs.Expect("바뀐 내용이 없어");
				Press(shell, "변경 사유를 적고 저장");
				Assert.Equal(2, admin.History(view.Id).Count);
			});
		}

		[Test]
		public void LeavingKeepsAutoVersion()
		{
			var admin = Actor.Admin();
			Open("<p>a</p>", null, (shell, view) =>
			{
				shell.Open("home");
				Assert.Equal(0, admin.History(view.Id).Count, "고치지 않으면 남기지 않는다");
				shell.Open("page:" + view.Id);
				Write(view, "<p>b</p>");
				shell.Open("home");
				var version = admin.History(view.Id).Single();
				Assert.Equal("자동", version.Reason);
				shell.Open("page:" + view.Id);
				shell.Open("home");
				Assert.Equal(1, admin.History(view.Id).Count);
			});
		}

		[Test]
		public void MergesOtherWindows()
		{
			var admin = Actor.Admin();
			Open("<p>하나</p><p>둘</p>", null, (shell, view) =>
			{
				// 쓰는 동안 다른 사람이 먼저 저장했다
				admin.Put(view.Id, "문서", "<p>하나 남</p><p>둘</p>");
				Write(view, "<p>셋 나</p>");
				Assert.True(view.Flush());
				Assert.Equal("<p>하나 남</p><p>둘</p><p>셋 나</p>", admin.Get(view.Id).Content);
				// 고치지 않는 동안에는 읽어 온다
				admin.Put(view.Id, "남의 제목", "<p>하나 남</p><p>둘 남</p><p>셋 나</p>");
				view.Poll();
				Assert.Equal("남의 제목", view.Title);
				Assert.Equal("<p>하나 남</p><p>둘 남</p><p>셋 나</p>", view.Editor.Html);
				shell.Run("save");
				int saved = admin.History(view.Id).Count;
				// 남이 고친 것만 있으면 내 자동 버전을 만들지 않는다
				admin.Put(view.Id, "남의 제목", "<p>남만</p>");
				view.Poll();
				shell.Open("home");
				Assert.Equal(saved, admin.History(view.Id).Count);
			});
		}

		[Test]
		public void PresenceFilesAndArchiveArePolled()
		{
			var admin = Actor.Admin();
			long team = Team(admin);
			long page = admin.Page(team, "함께");
			var other = Actor.Member(admin, "minji", team, Role.EDITOR);
			With("admin", "root", shell =>
			{
				var view = Show(shell, page);
				other.Write(() => Presence.Visit(page, 0, "other"));
				other.Upload(page, "메모.txt", "a");
				view.Poll();
				Assert.Equal(1, view.Editor.Cursors.Count);
				Assert.Equal("minji", view.Editor.Cursors[0].Name);
				Assert.True(Shown(shell, "첨부파일 1"));
				admin.Write(() => Pages.Archive(page, true));
				view.Poll();
				Assert.False(view.Writable);
				Assert.True(view.Editor.ReadOnly);
				Assert.False(view.Commands.ContainsKey("save"));
			});
		}

		[Test]
		public void BoardsAndKinds()
		{
			var admin = Actor.Admin();
			Open("", null, (shell, view) =>
			{
				Press(shell, "프로젝트 보드");
				Assert.True(view.Flush());
				Assert.Equal("[]", admin.Get(view.Id).Board);
				Assert.Equal(0, admin.History(view.Id).Count);
				Dialogs.Expect("삭제", true);
				Press(shell, "보드 삭제");
				Assert.True(view.Flush());
				Assert.Equal(null, admin.Get(view.Id).Board);
				Assert.True(admin.Read(() => Versions.Get(view.Id, admin.History(view.Id)[0].VersionNo)).Board != null, "지우기 전 보드가 이력에 있다");
				Assert.Equal("삭제 전", admin.History(view.Id)[0].Reason);
			});
			foreach (string kind in new[] { "화이트보드", "데이터베이스", "스마트 링크", "폴더", "라이브 문서", "블로그" }) Open("", null, (shell, view) => Assert.Equal(kind != "라이브 문서" && kind != "블로그", view.Special, kind), kind);
			// 폴더에 예전 프로젝트 보드가 있으면 둘 다 보인다
			Open("", "[]", (shell, view) =>
			{
				Assert.True(view.Special);
				Assert.Equal(1, All<Button>(shell, "보드 삭제").Count);
			}, "폴더");
		}

		[Test]
		public void Attachments()
		{
			var admin = Actor.Admin();
			Open("<p>a</p>", null, (shell, view) =>
			{
				Dialogs.Expect("파일 첨부", new[] { Png("그림.png"), Temp("글.txt", "안녕") });
				shell.Run("attach");
				Assert.Equal(new[] { "그림.png", "글.txt" }.OrderBy(n => n), admin.FilesOf(view.Id).Select(f => f.Name).OrderBy(n => n));
				Press(shell, "그림.png 본문에 넣기");
				var picture = admin.FilesOf(view.Id).Single(f => f.Name == "그림.png");
				Assert.True(view.Editor.Html.Contains("/api/files/" + picture.Id));

				string to = Path.Combine(Paths.Data, "받은 글.txt");
				Dialogs.Expect("다른 이름으로 저장", to);
				Press(shell, "글.txt");
				Assert.Equal("안녕", File.ReadAllText(to));

				Dialogs.Expect("파일 교체", new[] { Png("새 그림.png") });
				Press(shell, "그림.png 교체");
				var next = admin.FilesOf(view.Id).Single(f => f.Name == "새 그림.png");
				Assert.True(view.Editor.Html.Contains("/api/files/" + next.Id), "본문이 새 파일을 가리킨다");
				Assert.True(view.Flush());

				Dialogs.Expect("글.txt 파일을 삭제할까요?", true);
				Press(shell, "글.txt 삭제");
				Assert.Equal(1, admin.FilesOf(view.Id).Count);

				string big = Path.Combine(Paths.Data, "큰 파일.bin");
				using (var stream = File.Create(big)) stream.SetLength(Files.Limit + 1);
				Dialogs.Expect("50 MB를 넘는 파일은");
				Assert.Equal(0, view.Attach(new[] { big }).Count);
			});
		}

		[Test]
		public void LabelsReactionsWatchFavoriteWidth()
		{
			var admin = Actor.Admin();
			Open("<p>a</p>", null, (shell, view) =>
			{
				Assert.True(view.Label(new List<string> { "설계", "2027" }));
				Press(shell, "설계 라벨 삭제");
				Assert.Equal(new[] { "2027" }, admin.Get(view.Id).Labels);
				string emoji = Social.Emojis[0];
				Press(shell, emoji);
				Assert.Equal(1, admin.Read(() => Social.Get(view.Id)).Reactions.Count);
				Press(shell, emoji + " 1");
				Assert.Equal(0, admin.Read(() => Social.Get(view.Id)).Reactions.Count);
				bool watching = admin.Read(() => Social.Get(view.Id)).Watching;
				Press(shell, watching ? "구독 중" : "구독");
				Assert.Equal(!watching, admin.Read(() => Social.Get(view.Id)).Watching);
				shell.Run("favorite");
				Assert.True(admin.Get(view.Id).Favorite);
				Assert.False(view.IsOn("width"));
				shell.Run("width");
				Assert.True(view.IsOn("width"));
			});
		}

		[Test]
		public void TemplatesFillAndStore()
		{
			var admin = Actor.Admin();
			Open("", null, (shell, view) =>
			{
				Press(shell, "회의록");
				Assert.False(view.Editor.Blank);
				Assert.False(view.Editor.Html.Contains("{{"));
				view.Editor.Load("");
				view.Apply("<p>{{제목}} {{작성자}} {{오늘}}</p>", false);
				Assert.Equal("<p>문서 " + shell.Session.User.Name + " " + Clock.Today() + "</p>", view.Editor.Html);
				Dialogs.Expect("양식 내용", new[] { "A<b>" });
				view.Apply("<p>{{고객}}-{{고객}}</p>", false);
				Assert.True(view.Editor.Html.EndsWith("<p>A&lt;b&gt;-A&lt;b&gt;</p>"), view.Editor.Html);
				string before = view.Editor.Html;
				Dialogs.Expect("양식 내용", null);
				view.Apply("<p>{{고객}}</p>", false);
				Assert.Equal(before, view.Editor.Html, "취소하면 넣지 않는다");

				shell.Run("template");
				Assert.Equal("템플릿", shell.PanelTitle);
				One<TextBox>(shell, "양식 검색").Text = "없는 양식 이름";
				Assert.True(Shown(shell, "해당하는 템플릿이 없습니다."));
				Press(shell, "＋ 현재 본문을 내 템플릿으로 저장");
				Assert.Equal(1, admin.Read(() => Templates.Library()).Templates.Count);
				Press(shell, "문서 즐겨찾기");
				Assert.Equal(1, admin.Read(() => Templates.Library()).Favorites.Count);
				Press(shell, "즐겨찾기");
				Dialogs.Expect("문서 템플릿을 삭제할까요?", true);
				Press(shell, "문서 삭제");
				Assert.Equal(0, admin.Read(() => Templates.Library()).Templates.Count);
				Press(shell, "블록");
				Assert.Equal(0, All<Button>(shell, "＋ 현재 본문을 내 템플릿으로 저장").Count);
			});
		}

		[Test]
		public void CommentsThreadMentionAndQuote()
		{
			var admin = Actor.Admin();
			long team = Team(admin), page = admin.Page(team, "댓글 문서");
			admin.Put(page, "댓글 문서", "<p>일정을 정합니다</p>");
			var other = Actor.Member(admin, "doyun", team, Role.VIEWER);
			With("admin", "root", shell =>
			{
				var view = Show(shell, page);
				Assert.True(view.FindQuote("일정을"));
				shell.Run("comments");
				var box = One<TextBox>(shell, "댓글");
				// 키보드로 친 것과 같은 길로 넣는다
				box.RaiseEvent(new TextCompositionEventArgs(InputManager.Current.PrimaryKeyboardDevice, new TextComposition(InputManager.Current, box, "확인 @doyun")) { RoutedEvent = TextCompositionManager.TextInputEvent });
				Capture.Pump();
				Dialogs.Click(Below(shell.Content).OfType<Button>().Single(b => (b.Content as string ?? "").StartsWith("doyun (")));
				Assert.Equal("확인 @doyun ", box.Text);
				Press(shell, "등록");
				var comment = admin.Read(() => Comments.List(page)).Single();
				Assert.Equal("일정을", comment.Quote);
				Assert.True(other.Notices().Count > 0, "멘션 알림");
				Press(shell, "일정을");

				Press(shell, "답글");
				All<TextBox>(shell, "댓글").Last().Text = "답입니다";
				Dialogs.Click(All<Button>(shell, "등록").Last());
				Assert.Equal(comment.Id, admin.Read(() => Comments.List(page)).Last().ParentId);
				Press(shell, "해결");
				Assert.True(admin.Read(() => Comments.List(page)).First().Resolved);
				Press(shell, "다시 열기");
				Dialogs.Click(All<Button>(shell, "수정").First());
				All<TextBox>(shell, "댓글").Last().Text = "고친 댓글";
				Dialogs.Click(All<Button>(shell, "수정").First(b => b.Style == Theme.Named("Primary")));
				Assert.Equal("고친 댓글", admin.Read(() => Comments.List(page)).First().Content);
				view.Editor.Load("<p>다른 글</p>");
				Dialogs.Expect("본문에서 이 문장을 찾을 수 없습니다");
				Press(shell, "일정을");
				Dialogs.Expect("댓글을 삭제할까요?", true);
				Dialogs.Click(All<Button>(shell, "삭제").Last());
				shell.Run("comments");
			});
		}

		[Test]
		public void ShareChangesAccess()
		{
			var admin = Actor.Admin();
			long team = Team(admin), page = admin.Page(team, "공유");
			var other = Actor.Member(admin, "seoyeon", team, Role.EDITOR);
			var outside = Actor.Member(admin, "outside", team, null);
			var group = admin.Write(() => Groups.Create("개발" + ++count));
			With("admin", "root", shell =>
			{
				Show(shell, page);
				shell.Run("share");
				One<ComboBox>(shell, "페이지 제한").SelectedValue = "EDIT";
				One<ComboBox>(shell, "seoyeon 권한").SelectedValue = "view";
				Press(shell, "제한 적용");
				Assert.Equal("EDIT", admin.Get(page).Restriction);
				Assert.Equal(Role.VIEWER, other.Get(page).Role);
				One<ComboBox>(shell, "페이지 제한").SelectedValue = "";
				Press(shell, "제한 적용");
				Assert.Equal(null, admin.Get(page).Restriction);
				outside.Denied(404, () => Pages.Get(page));
				One<ComboBox>(shell, "사용자").SelectedValue = outside.Id.ToString();
				Press(shell, "멤버 추가");
				Assert.Equal(Role.EDITOR, outside.Get(page).Role);
				One<ComboBox>(shell, "outside (" + outside.LoginId + ") 역할").SelectedValue = "VIEWER";
				Assert.Equal(Role.VIEWER, outside.Get(page).Role);
				One<ComboBox>(shell, "그룹").SelectedValue = group.Id.ToString();
				Press(shell, "그룹 추가");
				Assert.Equal(1, admin.Read(() => Members.GroupsOf(team)).Count);
				Dialogs.Expect("이 그룹을 제거할까요?", true);
				Dialogs.Click(All<Button>(shell, "제거").Last());
				Assert.Equal(0, admin.Read(() => Members.GroupsOf(team)).Count);
			});
			long mine = admin.Page(admin.Home(), "개인");
			With("admin", "root", shell =>
			{
				Show(shell, mine);
				shell.Run("share");
				Assert.True(Shown(shell, "나만 접근"));
				Assert.Equal(0, All<ComboBox>(shell, "페이지 제한").Count);
			});
		}

		[Test]
		public void ViewerCannotEdit()
		{
			var admin = Actor.Admin();
			long team = Team(admin), page = admin.Page(team, "읽기");
			admin.Put(page, "읽기", "<p>본문</p>");
			admin.Save(page);
			var viewer = Actor.Member(admin, "viewer", team, Role.VIEWER);
			With(viewer.LoginId, "pass1234", shell =>
			{
				var view = Show(shell, page);
				Assert.Equal("<p>본문</p>", view.Editor.Html);
				Assert.True(view.Editor.ReadOnly);
				foreach (string command in new[] { "save", "attach", "table", "template", "bold" }) Assert.False(view.Commands.ContainsKey(command), command);
				admin.Put(page, "읽기", "<p>초안</p>");
				view.Poll();
				Assert.Equal("<p>본문</p>", view.Editor.Html, "저장하기 전 글은 보이지 않는다");
				admin.Save(page);
				view.Poll();
				Assert.Equal("<p>초안</p>", view.Editor.Html);
				shell.Run("share");
				Assert.Equal(0, All<Button>(shell, "제한 적용").Count);
				shell.Run("comments");
				Assert.Equal("댓글", shell.PanelTitle);
			});
		}

		[Test]
		public void MacrosLinksAndAssign()
		{
			var admin = Actor.Admin();
			long team = Team(admin), page = admin.Page(team, "매크로"), child = admin.Page(page, "아래 문서"), source = admin.Page(team, "원본");
			admin.Put(source, "원본", "<p>원본의 글</p><div data-macro=\"include\" data-page=\"" + page + "\"></div>");
			admin.Put(page, "매크로", "<h2>첫 제목</h2><ul class=\"check\"><li>할 것</li></ul>");
			With("admin", "root", shell =>
			{
				var view = Show(shell, page);
				foreach (string name in new[] { "목차", "하위 문서 목록" })
				{
					Dialogs.Expect("본문에 넣기", name);
					Press(shell, "목차, 하위 문서, 다른 문서 넣기");
				}
				Dialogs.Expect("본문에 넣기", "다른 문서의 내용...");
				Dialogs.Expect("문서 넣기", source);
				Press(shell, "목차, 하위 문서, 다른 문서 넣기");
				Assert.True(Regex.IsMatch(view.Editor.Html, "data-macro=\"include\" data-page=\"" + source + "\""), view.Editor.Html);
				var boxes = Below(view.Editor.Box.Document).OfType<Border>().Where(b => b.Tag is Node).ToList();
				Assert.Equal(new[] { "첫 제목", "아래 문서" }, new[] { "목차", "하위 문서" }.Select(n => Below(boxes.Single(b => AutomationProperties.GetName(b) == n)).OfType<Button>().Single().Content));
				Assert.Equal(1, Below(boxes.First(b => AutomationProperties.GetName(b) == "삽입한 문서")).OfType<RichTextBox>().Count(), "서로 삽입해도 끝난다");

				var item = view.Editor.Box.Document.Blocks.OfType<System.Windows.Documents.List>().First().ListItems.FirstListItem;
				view.Editor.Caret(item.ContentStart);
				Press(shell, "할 일의 담당자와 기한");
				One<ComboBox>(shell, "담당자").SelectedValue = shell.Session.User.Name;
				Press(shell, "적용");
				Assert.True(view.Editor.Html.Contains("할 것 @" + shell.Session.User.Name), view.Editor.Html);
				view.Editor.Caret(view.Editor.Box.Document.ContentStart);
				Dialogs.Expect("할 일 항목에 커서를");
				Press(shell, "할 일의 담당자와 기한");

				Dialogs.Expect("링크", new[] { "example.com", "" });
				Press(shell, "링크");
				Assert.True(view.Editor.Html.Contains("href=\"https://example.com\""), view.Editor.Html);
			});
		}

		[Test]
		public void TablePanelAndCsv()
		{
			Open("<p>a</p>", null, (shell, view) =>
			{
				shell.Run("table");
				Press(shell, "2행 3열 표 삽입");
				var table = view.Editor.Box.Document.Blocks.OfType<Table>().Single();
				Assert.Equal(2, table.RowGroups.Sum(g => g.Rows.Count));
				Assert.Equal(null, shell.PanelTitle);
				shell.Run("table");
				Dialogs.Expect("CSV 파일에서 만들기", new[] { Temp("표.csv", "이름,값\n가,1\n나,2") });
				Press(shell, "CSV 파일에서 만들기");
				Assert.True(view.Editor.Html.Contains("나"));
				shell.Run("table");
				Dialogs.Expect("CSV 파일에서 만들기", new[] { Temp("빈.csv", "") });
				Dialogs.Expect("내용이 없는 파일입니다.");
				Press(shell, "CSV 파일에서 만들기");
			});
		}

		[Test]
		public void PrintsPages()
		{
			Open("<h2>제목</h2>" + string.Concat(Enumerable.Repeat("<p>긴 글입니다. 여러 쪽에 걸쳐 나옵니다.</p>", 90)) + "<table width=\"3000\"><tbody><tr><td>a</td><td>b</td></tr></tbody></table>", null, (shell, view) =>
			{
				var pages = ((IDocumentPaginatorSource)view.Paper(794, 1123)).DocumentPaginator;
				pages.ComputePageCount();
				Assert.True(pages.PageCount > 2, "쪽 수 " + pages.PageCount);
				Assert.Equal(794, (int)pages.GetPage(0).Size.Width);
				Dialogs.Expect("인쇄", false);
				shell.Run("print");
			});
		}
	}
}
