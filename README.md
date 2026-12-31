# 입력창 해킹 (input-hack)

에이전트와 입력창이 너무 많아서 만든 가벼운 윈도우 프로그램.
왼쪽 아이콘 줄 + 오른쪽 액자 영역으로 목적지 창들을 일괄 같은 크기로 넣고,
아이콘 클릭으로 오간다.

## 동작

- 항상 위에 표시되는 창. 왼쪽은 아이콘 줄, 오른쪽은 비어 있는 액자 영역이다.
  액자 영역은 투명해서 목적지 창이 그대로 보이고 클릭이 통과한다.
- **＋ 등록**: 열린 창 목록에서 골라 등록하거나(더블클릭), 실행 파일을 직접 골라 등록한다.
  창 제목과 실행 파일 경로를 저장한다.
- **아이콘 클릭**: 해당 앱 창이 있으면 액자 영역 좌표/크기로 옮기고 앞으로 가져온다.
  없으면 실행 파일을 실행하고, 창이 뜨면(최대 10초 대기) 액자에 넣는다.
- 켜져 있지 않은 목적지 아이콘은 흐리게 표시된다(1초마다 확인).
- 아이콘 오른쪽 클릭: 등록 해제.
- 아이콘 줄을 끌면 창이 움직이고, 오른쪽 아래 모서리로 크기를 바꾼다.
- 등록 정보와 창 위치/크기는 `%AppData%\InputHack\destinations.json`에 저장된다.

## 설계

- C# + WPF, .NET 8 (`net8.0-windows`), 외부 패키지 없음.
- 창 열거·이동은 Win32 API P/Invoke: `EnumWindows`, `GetWindowText`,
  `GetWindowThreadProcessId`, `SetWindowPos`, `SetForegroundWindow`, `IsWindow` 등.
- 창 찾기는 실행 파일 경로가 같은 창을 기준으로 하고, 등록 때 제목과 같은 창을 우선한다.
- 앱 아이콘은 `SHGetFileInfo`로 실행 파일에서 추출한다.
- 액자 좌표는 DPI 배율을 곱해 물리 픽셀로 바꿔 `SetWindowPos`에 넘긴다.

```
src/InputHack/
  InputHack.csproj
  App.xaml / App.xaml.cs
  MainWindow.xaml / .xaml.cs   아이콘 줄 + 액자, 등록/실행/상태 표시
  RegisterWindow.xaml / .xaml.cs  열린 창 목록에서 등록
  WindowFinder.cs              창 열거·찾기·이동·아이콘 추출
  NativeMethods.cs             Win32 P/Invoke
  Destination.cs               저장 모양
```

## 빌드

윈도우에서 .NET 8 SDK가 필요하다.

```powershell
dotnet build src/InputHack -c Release
dotnet run --project src/InputHack
```

실행 파일 하나로 배포하려면:

```powershell
dotnet publish src/InputHack -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

## 한계

- **관리자 권한 앱**: 관리자 권한으로 뜬 앱은 일반 권한 프로그램이 창을 옮기지 못할 수 있고,
  실행 파일 경로도 읽지 못해 목록에 안 나올 수 있다. 필요하면 이 프로그램도 관리자 권한으로 실행한다.
- **크롬 탭**: 탭 단위로는 창을 옮길 수 없다. 웹앱은 탭을 별도 창으로 분리한 뒤
  그 창을 등록하는 방식이 필요하며, 아직 지원하지 않는다.
- 같은 실행 파일의 창이 여러 개면 등록 때 제목과 같은 창을 우선하고, 없으면 첫 창을 쓴다.
- 최소 크기가 액자보다 큰 앱은 액자 크기를 거부할 수 있다.
- 입력값을 대신 넣어주거나 엔터를 누르는 기능은 없다. 창을 액자에 넣고 오가는 것까지가 최소 버전이다.
