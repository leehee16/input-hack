# 탭윈도우 (TabWindow)

에이전트와 입력창이 너무 많아서 만든 가벼운 윈도우 프로그램.
왼쪽 아이콘 줄 + 오른쪽 액자 영역으로 목적지 창들을 일괄 같은 크기로 넣고,
아이콘 클릭으로 오간다.

## 다운로드

1. [탭윈도우 Windows x64 설치 파일 다운로드](https://github.com/leehee16/input-hack/releases/latest/download/TabWindow-Setup.exe)
2. 받은 `TabWindow-Setup.exe`를 실행한다. 설치가 끝나면 탭윈도우가 열린다.
3. 이후에는 바탕화면이나 시작 메뉴의 **탭윈도우** 바로가기로 실행한다.

[GitHub Releases](https://github.com/leehee16/input-hack/releases)에서 버전별 설치 파일과 변경 내역을 볼 수 있다.

### 업데이트

설치된 앱은 실행할 때와 이후 30분마다 새 버전을 확인한다.
새 버전이 있으면 상단 헤더 오른쪽에 **`0.4.5 → 0.5.0`** 처럼 간단히 표시되고,
누르면 받아서 다시 시작한다(내려받는 동안 `0.4.5 → 0.5.0 · 42%`).
**설정 → 업데이트 확인**으로 직접 확인할 수 있고, 최신이면 잠깐 **`최신 v0.5.0`** 이 보인다(누르면 버전 기록).
새 버전을 적용하기 전에 내장 브라우저 탭을 닫고 관리 중인 앱 창을 되돌린 뒤 잠시 기다렸다가 설치하므로,
받은 버전이 옛 버전으로 다시 뜨는 일이 없다. 적용이 끝나지 못한 채 앱이 다시 켜지면 다음 실행 때 Velopack이 자동으로 적용한다.

**설정 → 버전 기록…** 창은 GitHub Releases의 공개 릴리스만 최신순으로 보여 주며(초안 제외), 현재 설치 버전과 같은 항목에 `현재` 배지를 붙이고,
항목마다 **GitHub에서 보기** 링크와 **새로 고침**을 제공한다. 오프라인·요청 한도 초과 등으로 불러오지 못해도 앱은 그대로이며
창 안에 안내와 **GitHub 릴리스 페이지 열기** 버튼을 보여 준다.

## 동작

- 항상 위에 표시되는 창. 왼쪽은 아이콘 줄, 오른쪽은 액자 영역이다. 목적지는 두 종류다.
  - **앱 목적지** (윈도우 앱): 창을 액자 영역 좌표/크기로 옮겨 크기를 강제한다.
  - **웹 목적지** (웹앱·웹): 자체 내장 브라우저(WebView2) 탭이 액자 안에 표시된다.
    목적지마다 탭을 유지해서 초안이 남고, 로그인은 프로그램 전용 프로필(`%AppData%\InputHack\WebView2Profile`)에 저장된다.
    파비콘은 WebView2가 가진 PNG(`GetFaviconAsync`)를 96×96 이하로 디스크 캐시(`%AppData%\InputHack\favicons`)에 저장해
    탭을 열지 않아도 보여 준다. 브라우저가 파비콘을 주지 못할 때만 목적지마다 한 번 Google 파비콘 서비스로 조용히 폴백한다.
- **＋ 등록**을 열면 복사해 둔 웹 주소가 자동으로 선택된다. `Enter`를 눌러 등록하거나, 사이드바에 포커스가 있을 때 `Ctrl+V`로 바로 등록할 수 있다.
  웹 주소, `.url`, `.lnk`, `.exe` 파일을 사이드바에 끌어 놓아도 등록된다. `.lnk`의 실행 인자와 작업 폴더는 앱을 열 때 사용한다.
  열린 창 목록에서 창을 한 번 누르면 그 창에 연결된다. 실행 파일을 직접 고르는 방식도 사용할 수 있다.
- **아이콘 클릭**: 웹 목적지는 내장 브라우저 탭을, 앱 목적지는 해당 창을 액자로 옮겨 앞으로 가져온다.
  다른 목적지로 바꾸면 이전 앱 창은 숨기지 않고 액자 바로 뒤(z-order)로 내려 둔다.
  액자가 클릭·우클릭으로 활성화될 때도 액자 영역의 빈 판이 드러나지 않고 우클릭 메뉴 팝업도 가려지지 않는다.
  모달 대화상자가 열려 있는 동안에는 앱 창을 액자 바로 뒤로 내려 대화상자가 덮이지 않게 하고, 닫히면 되돌린다.
  뒤에 가려 둔 앱이 스스로 앞으로 나오면 다시 액자 뒤로 내린다.
  등록을 해제하거나 프로그램을 닫으면 관리하던 앱 창의 처음 위치·크기·표시 상태·앞뒤 순서를 복원한다.
- 사이드바는 **2열**이다. 각 그룹은 등록하거나 끌어서 정한 순서대로 왼쪽부터 줄을 채운다.
  1px 구분선 아래에는 전환 단축키 순환에서 제외한 탭이 표시된다. 탭 선택, 실행 상태, 알림은 배치에 영향을 주지 않는다.
  탭이 화면 높이를 넘으면 사이드바 오른쪽에 얇은 스크롤바가 나타난다.
- 목적지 옆 상태 점은 항상 표시된다. 실행 중이면 초록색, 꺼져 있으면 회색이다(1초마다 확인).
  눈 아이콘 옆에 이번 방문 시간을 초록색으로 초 단위까지 표시한다. 탭을 떠나면 같은 자리에 되감기 시계와 경과 시간이 표시되며, 30분 미만은 청회색, 30분 이상은 빨간색이다.
  누적 사용 시간은 같은 줄 오른쪽의 모래시계 옆에 표시한다. 탭에 마우스를 올리면 옆에 상세 정보가 열리고, 두 시간을 초 단위로 확인할 수 있다.
  **설정 → 사용 기록**에서 세션별 탭·내용 이름, 시작·종료 시각, 사용 시간과 탭별·내용별 누적 시간을 볼 수 있다.
  현재 보는 탭을 약 1초마다 확인한다. 최소화하거나 다른 프로그램으로 전환하면 집계를 멈추고, 3초를 넘는 샘플 간격은 건너뛴다.
  사용 기록은 로컬에 저장하며 새 세션부터 탭과 내용의 ID를 함께 기록한다. 이전 기록은 세션 목록에서 볼 수 있다.
- **웹 이벤트 알림**: 내장 웹 탭의 우클릭 메뉴에서 켤 수 있다. 탭 제목 앞의 읽지 않은 개수(`(3) Inbox` 등)가 늘거나
  사이트가 알림을 보낼 때, ChatGPT에서는 답변 스트리밍이 끝나고 내용이 멈추면 그 탭의 점이 빨간색이 된다.
  빨간 점은 그 목적지를 다시 보면 꺼진다. 화면 캡처나 영역 지정은 하지 않는다.
- 아이콘 우클릭 메뉴에서 탭 이름과 아이콘을 바꾸고, 변경한 항목은 기본값으로 복원할 수 있다.
  **아래로 내리기 / 위로 올리기**는 탭을 구분선 아래 또는 위로 옮겨 전환 단축키 순환 대상을 바꾼다.
  **내용 등록 해제**를 누르면 연결된 웹이나 앱이 빠지고 이름과 배치, 누적 시간은 빈 탭에 유지된다.
  빈 탭의 **내용 연결…**로 앱이나 웹을 연결한다. **탭 삭제…**는 확인 후 탭을 목록에서 제거하고, 과거 사용 기록은 보존한다.
  **탭 닫기**는 웹 탭을 닫거나 외부 앱에 종료를 요청하며, 다시 열 수 있도록 연결을 유지한다.
  외부 앱 탭은 **창 다시 연결…**에서 다른 열린 창을 고를 수 있다.
  **액자 안 위치·크기 편집…**에서 영역을 이동하거나 오른쪽 아래 손잡이로 가로·세로 크기를 조절한다. **액자 안 표시 크기**에서 가운데 정렬 비율도 고를 수 있다.
- **전환 단축키**: 기본 `Ctrl+.`(다음 목적지), `Ctrl+,`(이전 목적지).
  `다음`은 실행 중이면서 지금 탭이 아닌 목적지 중 **가장 오래 안 본 탭**으로, `이전`은 **방금 보던 탭**으로 간다.
  순환에서 뺀 탭은 후보에서 빠지며, 그 탭을 보고 있다가 누르면 순환 대상 중 가장 오래 안 본/방금 보던 탭으로 간다.
  화면 순서로 한 칸씩 옮기지 않으므로 두 탭만 핑퐁하지 않고 실행 중인 탭을 한 바퀴씩 돈다.
  탭윈도우가 실행 중이면 다른 창에 포커스가 있어도 작동하고, 꺼진 목적지는 건너뛴다. 전환 후 입력칸을 찾으면 포커스를 준다.
  상단 **`단축키 설정`** 버튼(또는 **설정 → 단축키 설정…**)에서 다른 조합으로 바꿀 수 있다.
  키 상자를 누른 뒤 원하는 조합을 누르면 캡처한다(Ctrl·Alt·Shift·Win 중 하나 이상 포함, Esc 취소, 기본값 복원 버튼).
  매크로·커스텀 키보드용 `F13`~`F24`는 수정자 없이 단독으로도 지정할 수 있다.
  저장할 때 다른 프로그램이 그 키를 이미 쓰고 있거나 두 전환 키가 같으면 등록하지 않고 이유를 창에 보여 준다.
  숫자 키·Tab을 강제로 가로채는 저수준 키보드 훅은 두지 않는다.
- **고정 켜짐/꺼짐** 버튼으로 맨 위 고정을 끄고 켤 수 있다(상태 저장). 오른쪽 아래 모서리로 창 크기를 바꾸고, 사이드바와 액자 사이 경계를 끌어 두 영역의 너비를 조절한다.
- 등록 정보와 창 위치/크기는 `%AppData%\InputHack\destinations.json`에 저장된다.
  파일을 읽을 수 없으면 원본을 보존한다. 새 설정으로 시작할 때는 같은 폴더에 `destinations.<ID>.bak.json`을 남긴다.

## 설계

- C# + WPF, .NET 11 (`net11.0-windows`), 웹 목적지는 Microsoft.Web.WebView2 패키지, 업데이트는 Velopack 사용.
  실행하려면 WebView2 런타임이 필요하다(윈도우 11에는 기본 포함).
- 창 열거·이동은 Win32 API P/Invoke: `EnumWindows`, `GetWindowText`, `GetWindowThreadProcessId`, `SetWindowPos`,
  `SetForegroundWindow`, `IsWindow` 등. 보고 있지 않은 앱 창은 `ShowWindow(SW_HIDE)` 대신 액자 바로 뒤(topmost 밴드)로 끼워 가린다.
  원래 z-order 이웃을 함께 기록해 두고 복원 시 그 뒤로 되돌린다.
- 연결된 외부 창은 같은 세션에서 창 핸들로 추적한다. 다시 연결할 때는 같은 실행 파일의 미점유 창에서 제목 정확 일치, 제목 힌트 순으로 찾는다.
  같은 실행 파일의 후보가 여러 개라면 제목으로 구분할 수 있을 때만 연결한다.
  앱 아이콘은 `SHGetFileInfo`로 실행 파일에서 추출한다. 액자 안쪽의 표시 영역을 물리 픽셀로 얻고,
  `GetWindowRect`와 `DWMWA_EXTENDED_FRAME_BOUNDS`의 차이(보이지 않는 DWM 테두리, 좌·우·하단 약 7~8px)만큼
  창 사각형을 바깥으로 넓혀 앱 창의 보이는 테두리를 액자에 딱 맞춘다. 내장 웹 탭(WPF)은 보정하지 않는다.
- 순수 계산은 WPF에 의존하지 않는 정적 클래스로 빼고 단위 테스트로 검증한다.
  - `SidebarGroupLayout`: 수동 순서를 유지한 전환 그룹 분리와 구분선 위치 계산
  - `WindowMatcher`: 외부 창 제목 및 점유 상태 비교
  - `WindowFrameBounds`: 보이지 않는 DWM 테두리 폭 계산과 창 사각형 확장
  - `DestinationCycle`: 다음(가장 오래 안 본 탭)/이전(방금 보던 탭) 전환 대상 선택
  - `ProcessStartDirectory`: 자식 프로세스 작업 디렉터리 결정(설치 폴더 `%LOCALAPPDATA%\TabWindow` 회피 — Velopack 업데이트 잠금 방지)
  - `ReleaseHistoryParser`: GitHub Releases 응답 파싱
  - `UpdateIndicator`: 상단 업데이트 표시 문구(`0.4.5 → 0.5.0`, `· 42%`, `최신 v0.5.0`)
  - `WebUnreadBadge`: 탭 제목의 읽지 않은 개수 파싱

```
src/InputHack/
  InputHack.csproj
  App.xaml / App.xaml.cs            VelopackApp 훅 실행(자동 적용 포함)
  MainWindow.xaml / .xaml.cs        아이콘 줄 + 액자, 등록/실행/상태 표시
  MainWindow.Updates.cs             업데이트 확인·헤더 표시·다운로드 후 적용
  MainWindow.WebAlerts.cs           웹 이벤트 알림(제목·DOM·사이트 알림)
  MainWindow.SidebarSort.cs         사이드바 그룹 배치·포인터 표시
  MainWindow.Reorder.cs             목록 끌어 순서 바꾸기
  MainWindow.DropRegister.cs        사이드바에 파일·주소 놓기 및 주소 붙여넣기
  MainWindow.TabLifecycle.cs        탭 닫기 및 종료된 외부 창 정리
  MainWindow.WindowBinding.cs       외부 창 매칭 및 다시 연결
  MainWindow.Shortcuts.cs           전환 단축키 등록·전환
  MainWindow.Activity.cs            실행 중 표시·빨간 점
  MainWindow.Appearance.cs          사이드바 항목 모양
  MainWindow.InputFocus.cs          전환 후 입력칸 포커스 되돌리기
  MainWindow.FrameLayout.cs         액자 배치·z-order
  MainWindow.Icons.cs / Names.cs / Usage.cs
  ShortcutSettingsWindow.xaml / .xaml.cs  단축키 설정
  ReleaseHistoryWindow.xaml / .xaml.cs    버전 기록
  ReleaseHistoryParser.cs / Client.cs     GitHub Releases 파싱·요청
  RegisterWindow.xaml / .xaml.cs    열린 창 목록에서 등록
  WindowFinder.cs / NativeMethods.cs      창 열거·찾기·이동·아이콘
  ProcessStartDirectory.cs               자식 프로세스 작업 디렉터리(Velopack 설치 폴더 회피)
  Destination.cs / DestinationCycle.cs / SidebarGroupLayout.cs / WindowFrameBounds.cs / UpdateIndicator.cs / WebUnreadBadge.cs
```

## 빌드

윈도우에서 .NET 11 SDK가 필요하다. `dotnet --version`으로 확인한다.

```powershell
dotnet build src/InputHack -c Release
dotnet test tests/InputHack.Tests -c Release
dotnet run --project src/InputHack
```

### 설치 파일 만들기

```powershell
.\scripts\Build-Installer.ps1            # csproj의 <Version> 사용
.\scripts\Build-Installer.ps1 -Version 0.5.0
```

어셈블리·파일·정보 버전과 Velopack 패키지·피드(`releases.win.json`) 버전을 모두 같은 값으로 맞추고,
서로 다르면 빌드를 멈춘다. `artifacts/releases/<버전>/TabWindow-Setup.exe`를 실행하면 Windows x64 사용자 계정에 설치하고,
바탕화면과 시작 메뉴에 **탭윈도우** 바로가기를 만든다. .NET 런타임이 포함되며 WebView2가 없는 PC에서는 설치 프로그램이 다운로드한다.

### GitHub 릴리스 게시

배포할 `main` 커밋에서 `InputHack.csproj`의 `<Version>`과 배포 버전을 확인하고 Release 빌드와 테스트를 통과시킨다.
해당 커밋에 `vX.Y.Z` 태그를 만들어 푸시하면 [릴리스 워크플로](.github/workflows/release.yml)가 Windows x64 설치 파일과
Velopack 업데이트 자산을 빌드한다. GitHub Releases에 변경 기록과 자산을 게시하고 해당 릴리스를 최신으로 지정한다.

## 한계

- **관리자 권한 앱**: 관리자 권한으로 뜬 앱은 일반 권한 프로그램이 창을 옮기지 못할 수 있고,
  실행 파일 경로도 읽지 못해 목록에 안 나올 수 있다.
- **브라우저 창을 앱 목적지로 등록**: 브라우저 창은 크기 강제를 거부할 수 있다. 웹 화면은 주소로 등록해 내장 브라우저로 여는 쪽이 단단하다.
  내장 브라우저 로그인은 기존 브라우저와 별개라 처음에 다시 로그인해야 하고, 확장 프로그램은 붙지 않는다.
- 최소 크기가 액자보다 큰 앱은 숨겨진다. 액자를 넓힌 뒤 아이콘을 다시 누른다.
- 웹 이벤트 알림은 탭 제목 배지·사이트 알림·ChatGPT 답변 완료만 감지한다. 화면 캡처 기반 알림은 제공하지 않는다.
