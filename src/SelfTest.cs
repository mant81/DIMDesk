namespace DIMDesk
{
	/// <summary>--self-test. 테스트를 찾아 실행하고 결과를 쓰는 일은 tests/TestKit.cs 가 한다</summary>
	static class SelfTest
	{
		/// <summary>filter 가 있으면 이름에 그 글자가 든 테스트만 한다</summary>
		public static int Run(string filter)
		{
			Program.MakeApp();
			// 강제 종료 시험이 켜는 자식 프로세스다
			if (filter == ProcessTests.Child) return ProcessTests.SaveForever();
			return TestKit.RunAll(filter);
		}
	}
}
