# DIMDesk 설계

요구사항은 [PRD.md](PRD.md). 기능의 정답은 DIMPage 소스(읽기만 한다), 창 모양의 정답은 DIMShell의 화면(읽기만 한다)이다.

## 지킬 것

- 순수 WPF 프로그램이다. 웹 서버, `HttpListener`, 브라우저, WebView2, `WebBrowser` 컨트롤을 쓰지 않는다. 외부 링크를 눌렀을 때만 Windows 기본 프로그램으로 연다.
- Windows 11에 들어 있는 것만 쓴다. NuGet, 내려받는 DLL을 쓰지 않는다. DB는 `winsqlite3.dll`(`src/Db.cs`)이다.
- 컴파일러는 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`라 **C# 5까지만** 된다. `$""`, `?.`, `nameof`, 식 본문 멤버, `out var`, 자동 속성 초기값, `when`, 튜플, 패턴 일치를 쓸 수 없다. XAML은 컴파일하지 못하므로 화면은 코드로 만든다.
- 화면은 SQL을 쓰지 않는다. 권한은 서비스가 확인한다.
- 탭 들여쓰기, UTF-8, LF. 주석과 문구는 한국어로 짧게 쓴다. 문구는 DIMPage와 같게 한다. 요청하지 않은 기능과 쓰지 않는 코드를 넣지 않는다.
- 사용자 PC의 실제 자료를 건드리지 않는다. 실행과 테스트는 늘 `DIMDESK_DATA`를 `build\` 아래 임시 폴더로 정하고 한다. 자기가 켠 프로세스만 끈다.

## 폴더

| 경로 | 내용 |
|---|---|
| `src/` | 기반: `Db` `Json` `Html` `Models` `Users` `Assets` `Program` `SelfTest` |
| `src/services/` | 문서, 이력, 첨부, 댓글, 알림, 작업, 관리. WPF를 참조하지 않는다 |
| `src/ui/` | 창, 공통 모양, 화면 |
| `res/` | `schema.sql`, `forms/`, `app.manifest`, 아이콘. exe에 넣는다 |
| `tests/` | 자체 테스트. `src`와 함께 컴파일하며 `--self-test`로 실행한다 |
| `build/`, `dist/` | 산출물 |

`build.ps1`은 `src`와 `tests`의 모든 `.cs`를 모아 `dist\DIMDesk.exe` 하나를 만든다. `-Test`는 자체 테스트까지 실행한다. `-Out 폴더`로 결과 위치를 바꿀 수 있다.

## 기반 규칙

```csharp
// 연결과 트랜잭션(src/Db.cs). 서비스 안에서는 Work.Db 를 쓴다. 겹쳐 부르면 바깥 트랜잭션에 들어간다
Work.Read(() => ...); Work.Write(() => ...); Work.Db.AfterCommit(action); Work.LoginId // 스레드마다 다르다
throw ApiException.NotFound("페이지가 없습니다.");   // 사용자에게 보일 오류. Status 는 400 401 403 404 409
Assets.Text("schema.sql"); Assets.Names("forms/page/") // 내장 자원. 이름은 res 아래 경로
Paths.Data, Paths.Files, Paths.Backups, Paths.Database
```

서비스는 DIMPage의 Java 서비스를 같은 이름의 static 클래스로 옮긴다(`Pages` `PageTree` `BoardData` `PageCopy` `Bulk` `Versions` `Publisher` `Drafts` `Files` `Trash` `Comments` `Notifications` `Social` `People` `Tasks` `Templates` `Forms` `Whiteboards` `Exporter` `Importer` `Markdown` `Admin` `Backups` `Extensions` `Webhooks` `Nightly`). 메서드 이름과 인수, 검사 순서, 오류 문구, 상태 번호는 Java와 같다. 이름은 C#식 대문자로 시작한다. `JsonNode`는 `object`(`Json.Parse` 결과), `MultipartFile`은 파일 이름과 `Stream`으로 바꾼다. 결과 record는 같은 이름의 클래스로 만든다.

DIMPage의 HTTP 층, `LiveService`, `TokenService`는 옮기지 않는다. 대신 `Pages.State(long id)`가 `PageState`를 돌려주고 화면이 0.5초마다 확인한다. 참여자는 프로세스 메모리의 `Presence`에 둔다.

## 화면 규칙

```csharp
/// 로그인한 사용자 하나. 창마다 따로 있어 한 프로그램에서 여러 계정의 창을 열 수 있다
class Session { string LoginId; AppUser User; T Read<T>(Func<T>); T Write<T>(Func<T>); void Write(Action);
	/// 오래 걸리는 일. 다른 스레드에서 하고 끝나면 화면 스레드에서 done 또는 오류 안내
	void Background<T>(string status, Func<T> job, Action<T> done); }

/// 주 창(src/ui/Shell.cs)
class Shell : Window { Session Session;
	void Open(string key);                 // 탭으로 연다. 이미 열려 있으면 그 탭으로 간다
	void CloseTab(string key);
	void ShowPanel(string title, UIElement content); void ClosePanel();   // 오른쪽 패널
	void Toast(string text, string actionLabel, Action action);           // 되돌리기 안내
	void Status(string text); void RefreshTree(); void RefreshTab();
	bool Try(Action job); }                // ApiException 을 안내 창으로 보여 주고 false

/// 탭 하나의 화면. [View("이름")]을 붙이면 Shell 이 찾아 만든다. 생성자는 (Shell shell, string argument)
abstract class View : UserControl { abstract string Title { get; }
	virtual void Refresh(); virtual bool Leave();  // 탭을 떠나거나 닫기 전. 저장하지 못하면 false
	virtual IDictionary<string, Action> Commands { get; } } // 메뉴와 도구 모음이 부른다. 없으면 비활성

/// 종류별 편집기. [Kind("whiteboard")]. 생성자는 (Shell shell)
abstract class KindEditor : UserControl { abstract void Load(Page page, object board, bool readOnly); abstract object Board { get; } event Action Changed; }
```

화면 이름: `home` `recent` `favorites` `drafts` `tasks` `blog` `people` `person:번호` `files` `notifications` `search` `archive` `trash` `settings` `admin` `page:번호` `history:번호` `space:번호` `manage:번호`.

명령 이름: `save` `history` `comments` `attach` `table` `template` `share` `favorite` `width` `print` `export` `exportAll` `copy` `move` `archive` `trash` `undo` `redo` `bold` `italic` `underline` `find`.

공통 모양은 `src/ui/Theme.cs`의 색과 만들기 함수만 쓴다. 화면마다 색을 새로 정하지 않는다. 모든 조작 요소에 `AutomationProperties.Name`을 붙인다.

본문 편집기(`src/ui/editor/`)는 저장 형식인 HTML 조각과 `FlowDocument`를 서로 바꾼다. 바꿨다 되돌린 결과가 `Sanitizer.Clean`을 거친 원문과 같아야 한다. 지원하지 않는 모양을 만나도 글자를 잃지 않는다.

## 확인 방법

- `DIMDesk.exe --self-test`: 서비스와 편집기 테스트. 결과를 `DIMDESK_DATA\self-test-results.json`에 쓰고 실패하면 종료 코드 1.
- `DIMDesk.exe --capture 폴더`: 예시 자료로 모든 화면을 화면 밖에서 그려 PNG로 저장한다. 사용자의 화면을 가리지 않는다.
- `DIMDesk.exe --restore 백업.zip`: 빈 DB에 복구한다.

## DIMPage와 자료 이전 (양방향)

DIMDesk와 DIMPage의 백업 ZIP은 서로 그대로 복구되어야 한다.

- `res/schema.sql`은 DIMPage 스키마 V8과 테이블, 열, 자료형, 글자 수 제한이 같다. 테이블이나 열을 더하거나 바꾸지 않는다. DIMDesk에만 필요한 값(창 위치 등)은 DB가 아니라 자료 폴더의 파일에 둔다.
- 글자 수 제한은 DB가 `check`로 거절한다. 서비스에서 먼저 검사해 알기 쉬운 오류를 낸다. H2는 UTF-16 단위로 세므로 서비스는 `string.Length`로 검사한다.
- 라벨과 그룹 이름은 DB에서 대소문자를 구분한다. 대소문자만 다른 중복은 서비스에서 막는다.
- `role`, `kind`, `reason`, `type`, `status`, 감사 `action`, 설정 이름 같은 코드 값은 DIMPage 소스에 있는 값만 쓴다. 본문 HTML, 보드 JSON, `file_ids`의 형식도 DIMPage와 같다.
- 백업의 `db/<테이블>.ndjson`은 boolean을 `true`/`false`로, 시각을 고른 타임존의 `2026-12-30T08:50:12.123` 형식으로 쓴다. `manifest.json`의 `schema`는 `"8"`이다. SQLite의 0과 1을 그대로 쓰면 안 된다.
- 비밀번호 해시는 `{bcrypt}`와 `{pbkdf2@SpringSecurity_v5_8}` 형식을 바꾸지 않고 옮긴다.
- 화면에서 쓰지 않는 자료(`api_token` 등)도 빠짐없이 백업하고 복구한다.
- 확인: DIMPage 백업 → DIMDesk 복구 → DIMDesk 백업 → 빈 DIMPage 복구(`--app.restore`). 모든 테이블의 행과 첨부 해시가 같고, 양쪽에서 로그인되고, 복구한 뒤 새로 만든 페이지의 번호가 기존 번호와 겹치지 않아야 한다.

## 테스트는 화면을 띄우지 않는다 (사용자 지시, 모든 단계에 적용)

개발, 테스트, 검증 중에 사용자의 화면에 어떤 창도 나타나면 안 된다. 작업 표시줄에도 나타나지 않고 포커스도 가져가지 않는다.

- 테스트와 `--self-test`, `--capture`, `--restore`에서는 `Window.Show`, `ShowDialog`, `MessageBox`, 파일 선택 창, `Popup` 열기를 쓰지 않는다. 창을 화면 밖 좌표로 옮기거나 최소화해 띄우는 것도 안 된다.
- 화면 확인은 창의 내용(`Content`)을 `Measure`, `Arrange`, `UpdateLayout`한 뒤 `RenderTargetBitmap`으로 PNG를 만들어서 한다.
- 동작 확인은 명령과 이벤트를 코드로 직접 부른다. SendKeys, 마우스 조작, 화면 캡처를 쓰지 않는다.
- 대화 상자는 테스트에서 답을 미리 정할 수 있게 한 곳(`Dialogs`)을 거친다. 이 모드에서 답이 없는 대화 상자가 열리려 하면 창 대신 예외를 내서 테스트가 실패하게 한다. 처리되지 않은 예외도 창이 아니라 결과 파일과 종료 코드로 알린다.
- `DIMDesk.exe`를 인자 없이 실행해 시험하지 않는다. 보조 프로그램(csc, java 등)은 콘솔 창 없이 실행하고 브라우저를 열지 않는다.
- 창을 띄워야만 확인할 수 있는 것(한글 입력기, 실제 포커스 이동, 끌어 놓기 등)은 시험하지 않고, 확인하지 못한 항목으로 보고한다.

## 로그인 유지 (사용자 지시)

- 이 PC에서 한 번 로그인하면 로그아웃할 때까지 풀리지 않는다. 만료 시간을 두지 않는다.
- `SavedLogin`이 자료 폴더의 `login.dat`에 아이디와 비밀번호를 DPAPI로 암호화해 저장한다. DB와 백업에는 넣지 않는다.
- 로그인 창의 자동 로그인 체크 상자는 기본으로 켜져 있다. 로그아웃하면 입력칸과 체크는 그대로 두고 다시 로그인할 때까지만 저절로 들어가지 않는다. 비밀번호를 바꾸는 곳에서는 `SavedLogin.Changed`를 부른다.

## 시각과 타임존 (사용자 지시)

- DB와 서비스의 시각은 모두 UTC다. `Clock.Now()`는 UTC를 준다. 화면은 `Theme.Stamp`, 오늘 날짜는 `Clock.Today()`를 쓴다. `DateTime.Now`를 쓰지 않는다(오류 기록은 예외).
- 타임존은 기본으로 Windows를 따르고 설정에서 바꾼다. DB 구조를 DIMPage와 같게 두려고 자료 폴더의 `timezone.txt`에 저장한다.
- DIMPage는 타임존 없이 서버의 현지 시각을 저장한다. 그래서 백업에는 고른 타임존의 시각으로 쓰고 ZIP에 `timezone.txt`를 더한다. 복구할 때는 그 타임존으로, 없으면(DIMPage 백업) 지금 고른 타임존으로 보고 UTC로 바꾼다.
- 서머타임이 끝날 때 한 시간이 겹치는 타임존에서는 그 한 시간의 시각이 백업을 거치며 한 시간 어긋날 수 있다. 한국은 해당하지 않는다.
- `pragma user_version`이 0인 DB는 현지 시각으로 저장하던 때의 것이다. 처음 열 때 한 번만 UTC로 바꾼다.

## 자료 폴더 (사용자 결정)

- `%LOCALAPPDATA%\DIMDesk`에 DB, 첨부, 백업, 설정을 모두 둔다. exe 옆에는 아무것도 쓰지 않는다. 테스트는 `DIMDESK_DATA`로 다른 곳을 쓴다.
