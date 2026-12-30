# UI 구조 정리: 구조도, 바꾼 이유, 코드·프리팹 기능

기준: 2026-12-22

로그인부터 전투 결과까지 클라이언트 UI의 구조를 정리하고, 이번에 무엇을 왜 어떻게 바꿨는지 적은 문서입니다.
큰 기능(전체 구조)에서 작은 기능(오브젝트 하나, 함수 하나) 순서로 씁니다.
기획·아트가 프리팹을 고칠 때 지킬 이름 규칙은 [README.md](README.md)에 있습니다.

목차

1. 이번 정리의 원칙과 요약
2. 전체 구조도
3. 공통 기반: UiPanel, Panels, 문구표
4. 화면 흐름
5. 화면별 구조 (로그인·회원가입 → 타이틀 → 로비 → 방 → 전투 결과)
6. 공용 팝업 MessagePopup
7. 배치 기준점(Anchor)
8. 오디오(BGM)
9. 전역(static) 사용 기준
10. 오브젝트 수명 관리 (맺고 끊기)
11. 확인 방법과 남은 일

---

## 1. 이번 정리의 원칙과 요약

### 원칙

| 원칙 | 뜻 |
| --- | --- |
| 화면 구성 유지 | 1920×1080에서 보이는 모습(이미지·글자·위치)은 그대로 둡니다. 바꾼 것은 내부 구조와 코드입니다 |
| 겉모습은 프리팹, 동작은 코드 | 색·글꼴·크기·배치는 프리팹이 정하고, 코드는 값을 넣고 버튼 동작만 합니다 |
| 이름으로 찾기 | 코드는 인스펙터 연결 대신 오브젝트 이름으로 찾습니다. 이름 표는 README.md |
| 공통화·재사용 | 여러 화면이 같은 일을 하면 한 곳(UiPanel, Panels, MessagePopup)에 모읍니다 |
| 불필요한 전역 금지 | static은 꼭 필요한 곳(씬을 넘는 상태, 상태 없는 도움 함수)에만 둡니다 (9장) |
| 명시적 수명 관리 | 맺은 것(버튼 리스너, 이벤트 구독, 키 동작, 직접 만든 오브젝트)은 맺은 쪽이 사라질 때 직접 끊고 지웁니다 (10장) |

### 바꾼 것 요약

| # | 문제 | 바꾼 방법 | 관련 파일 |
| --- | --- | --- | --- |
| 1 | 화면이 16:9보다 길면 방 화면 참가자 글자가 시작 버튼과 겹치고, 방 제목·나가기 버튼이 화면 밖으로 나감 | 요소마다 붙어 있어야 할 가장자리를 기준점으로 다시 잡음 (7장) | `RoomPanel.prefab`, `LoginPanel.prefab`, `RegisterPanel.prefab` |
| 2 | 회원가입 결과를 작은 글자로만 알림 | 공용 팝업으로 알림. 성공 "회원가입에 성공하였습니다." → 확인 → 로그인 화면, 실패 "회원가입에 실패했습니다." + 이유 → 확인 → 그대로 (5.1, 6장) | `RegisterPanel.cs`, `MessagePopup` |
| 3 | 팝업마다 코드로 화면을 직접 그림 (전투 동기화 팝업) | 공용 팝업 프리팹 하나를 모든 안내 팝업이 같이 씀 (6장) | `MessagePopup.cs/.prefab`, `BattleSyncPopup.cs` |
| 4 | 패널마다 오브젝트 찾기·전환 방식이 다름 (`Panels.Child`, `Show`+`SetActive` 중복 등) | 공통 부모 `UiPanel`의 `Find`·`Open`으로 통일 (3장) | 모든 패널 코드 |
| 5 | EventSystem을 화면마다 따로 만듦 | `Panels.EnsureEventSystem()` 하나로 (3장) | `Panels.cs`, `ResultPanel.cs`, `MessagePopup.cs` |
| 6 | 결과 화면 문구가 코드에 한글로 박혀 있음 | 문구표 `result.*`로 옮김 (5.5) | `ResultPanel.cs`, `ko.json` |
| 7 | 오브젝트 이름 끝 공백(`ReadyLabel `), 자동 이름(`Text (Legacy)`) | `ReadyLabel`, `Label`로 정리 (5.4) | `RoomPanel.prefab`, `TitlePanel.prefab` |
| 8 | 타이틀 이미지 크기·위치를 씬에서 덮어써 프리팹과 실제 화면이 다름 | 값을 프리팹으로 옮기고 씬 덮어쓰기 삭제 (5.2) | `TitlePanel.prefab`, `Login.unity` |
| 9 | 코드 주석이 없는 문서(`Prefabs/UI/README.md`)를 가리킴 | 실제 문서 `Docs/README.md`로 | 패널 코드 |
| 10 | 창이 뒤에 있어도 BGM이 계속 나옴 (알트탭 수정으로 게임이 뒤에서도 돌게 되면서) | 포커스를 잃으면 BGM 음소거 (8장) | `BgmPlaylist.cs` |
| 11 | 전투 동기화 팝업이 매 프레임 문구를 새로 만듦 | 보여 줄 내용이 바뀔 때만 갱신 (6.5) | `BattleSyncPopup.cs` |
| 12 | 버튼 리스너·키 동작을 람다로 맺고 끊지 않음, 직접 만든 오브젝트를 추적하지 않음 | 이름 있는 메서드로 맺고 OnDestroy에서 끊음, 만든 쪽이 지움 (10장) | 패널·팝업 코드 |

---

## 2. 전체 구조도

씬 → 화면(프리팹) → 코드 → 공통 기반 순서입니다.

```mermaid
flowchart TB
    subgraph Login[Login 씬]
        LoginP[LoginPanel.prefab<br/>LoginPanel.cs]
        RegP[RegisterPanel.prefab<br/>RegisterPanel.cs]
        TitleP[TitlePanel.prefab<br/>TitleMenu.cs · ButtonHighlight.cs]
        TitleBgm[TitleBgm<br/>BgmPlaylist.cs]
    end
    subgraph Lobby[Lobby 씬]
        LobbyP[LobbyPanel.prefab<br/>LobbyPanel.cs]
        RoomP[RoomPanel.prefab<br/>RoomPanel.cs → RoomPanelView.cs<br/>RoomSessionController.cs]
        LobbyBgm[LobbyBgm<br/>BgmPlaylist.cs]
    end
    subgraph Battle[전투 씬]
        Result[ResultPanel.prefab<br/>ResultPanel.cs]
    end
    subgraph Persist[씬을 넘어 유지]
        Sync[BattleSyncPopup.cs]
    end
    subgraph Common[공통 기반 N3.Client.UI]
        Base[UiPanel<br/>Find · Open]
        Util[Panels<br/>Child · Show · SetLabel · SetPlaceholder · EnsureEventSystem]
        Popup[MessagePopup.prefab<br/>MessagePopup.cs]
        Texts[Texts<br/>문구표 ko.json]
    end
    LoginP & RegP --> Auth[AuthPanelBase.cs]
    Auth --> Base
    TitleP --> Base
    LobbyP --> Base
    RoomP --> Base
    Result --> Base
    Popup --> Base
    RegP -- 가입 완료 --> Popup
    Sync -- 재시도·실패 --> Popup
    Base --> Util
    Base -.문구.-> Texts
```

### 층별 책임

| 층 | 맡는 일 | 맡지 않는 일 |
| --- | --- | --- |
| 프리팹 | 겉모습(이미지·색·글꼴·크기·배치), 오브젝트 이름 | 동작 |
| 화면 코드 (LoginPanel 등) | 버튼 동작, 값 채우기, 다음 화면으로 넘어가기 | 색·위치 지정 |
| 공통 기반 (UiPanel·Panels) | 이름으로 찾기, 패널 전환, 버튼 글자, EventSystem | 화면별 규칙 |
| 공용 팝업 (MessagePopup) | 안내 팝업 하나의 표시·확인 | 언제 띄울지 (쓰는 쪽이 정함) |
| 문구표 (Texts·ko.json) | 화면에 나오는 모든 글자 | |
| 서버 요청 (AuthApi·RoomApi) | 메인 서버 호출, 결과 변환 | 화면 표시 |

---

## 3. 공통 기반: UiPanel, Panels, 문구표

파일: [Assets/3.Script/Client/UI/Panels.cs](../Assets/3.Script/Client/UI/Panels.cs)

### 3.1 UiPanel (화면 공통 부모)

모든 화면 코드가 상속합니다: `AuthPanelBase`(LoginPanel·RegisterPanel), `TitleMenu`, `LobbyPanel`, `RoomPanel`, `ResultPanel`, `MessagePopup`, `SettingsWindow`.

| 함수 | 하는 일 |
| --- | --- |
| `Find<T>(이름)` | 이 화면 아래(꺼진 것 포함)에서 이름과 컴포넌트가 맞는 오브젝트를 찾습니다. 없으면 어느 프리팹에 무슨 이름이 없는지 오류 로그를 남깁니다 |
| `Open<T>()` | 같은 씬의 T 화면을 준비시킨 뒤 켜고 이 화면을 끕니다 |
| `Prepare()` | 화면을 준비합니다 (한 번만). 여는 쪽이 켜기 전에 부릅니다 |
| `Bind(이름, 함수)` / `Bind(버튼, 함수)` | 버튼을 찾아 클릭을 연결합니다. 해제는 화면이 지워질 때 UiPanel이 합니다 |

**명시적 준비 (Unity의 Awake 순서에 기대지 않음).** 화면 코드는 `Awake`·`OnEnable`·`OnDisable`·`OnDestroy`를 직접 쓰지 않고 아래 단계만 덮어씁니다.

| 단계 | 언제 | 하는 일 |
| --- | --- | --- |
| `OnPrepare` | 한 번, 켜지기 전 | 자기 자식 찾기, `Bind`로 버튼 연결, 자기 키 동작 만들기. **다른 화면·오브젝트의 상태는 읽지 않음** |
| `OnShown` | 켜질 때마다 | 목록 갱신 시작, 키 동작 켜기, 입력칸 비우기 등 |
| `OnHidden` | 꺼질 때마다 | `OnShown`에서 켠 것 끄기 |
| `OnRelease` | 지워질 때 | `Bind` 밖에서 맺은 것만 끊기 (키 동작 Dispose, 이벤트 해제, 만든 오브젝트 지우기) |

```mermaid
flowchart LR
    O[여는 쪽<br/>Open·Show·Create] -->|1. Prepare| P[OnPrepare<br/>한 번]
    O -->|2. SetActive true| S[OnShown]
    S --> H[OnHidden<br/>꺼질 때]
    H --> S
    H --> R[OnRelease<br/>지워질 때<br/>Bind 해제는 UiPanel]
    F[씬에 처음부터 켜진 화면<br/>만들자마자 켜지는 화면] -.->|켜질 때 준비 전이면<br/>UiPanel이 Prepare| P
```

- **누가 Prepare를 부르나:** 화면을 여는 쪽입니다 (`Panels.Show`/`Open<T>`). 씬에 처음부터 켜져 있는 화면(LoginPanel·LobbyPanel)과, 만들자마자 켜지는 화면(공용 팝업·설정 창·결과 화면)은 여는 쪽이 부를 틈이 없어서, 켜질 때 아직 준비 전이면 UiPanel이 부릅니다. 어느 쪽이든 `OnShown` 전에 꼭 한 번 준비됩니다.
- **왜:** Unity는 오브젝트끼리 `Awake` 순서를 보장하지 않습니다. 준비 시점을 여는 쪽이 정하게 해서, 켜자마자 함수를 불러도(예: 회원가입 뒤 `Open<LoginPanel>()` → `Prefill`) 항상 준비가 끝나 있습니다. 버튼 해제를 UiPanel이 모아 하므로 화면마다 반복하던 해제 코드와 빠뜨릴 위험도 없어졌습니다.
- **실수 막기:** UiPanel의 `OnEnable`·`OnDisable`·`OnDestroy`는 protected라, 화면 코드가 같은 이름을 다시 쓰면 컴파일 경고(숨김)가 납니다.

**왜:** 전에는 화면마다 `Panels.Child<T>(this, ...)`, `Show<T>(this)`, `Show` 뒤에 `gameObject.SetActive(false)`를 한 번 더 부르는 코드 등이 섞여 있었습니다. 같은 일을 같은 이름으로 하게 해서, 새 화면을 만들 때 `UiPanel`만 상속하면 되게 했습니다.

### 3.2 Panels (상태 없는 도움 함수)

| 함수 | 하는 일 | 쓰는 곳 |
| --- | --- | --- |
| `Child<T>(패널, 이름)` | `Find`의 실제 구현. 전투 HUD처럼 UiPanel이 아닌 코드도 씀 | UiPanel, BattleHud |
| `Show<T>(from)` | `Open`의 실제 구현 | UiPanel |
| `SetLabel(버튼, 글자)` | 버튼 아래 첫 Text에 글자를 넣음. 버튼 글자 오브젝트 이름과 상관없음 | 모든 화면, MessagePopup |
| `SetPlaceholder(입력칸, 글자)` | 입력칸 안내 문구 | 로그인·회원가입·로비 |
| `EnsureEventSystem()` | 지금 씬에 EventSystem이 없으면 만들어 돌려줌 (있으면 null) | MessagePopup, ResultPanel |
| `LoadPrefab<T>(이름)` | `Resources/UI/이름` 프리팹을 불러옴. 없으면 경로를 오류 로그로 남기고 null | MessagePopup, SettingsWindow, BattleHud, ResultPanel |

### 3.2a UI 프리팹 위치 규칙

UI 프리팹은 어떻게 화면에 나오는지에 따라 두 곳 중 하나에 둡니다.

| 위치 | 무엇 | 어떻게 나오나 |
| --- | --- | --- |
| `Assets/2.Model/Prefabs/UI/` | 씬에 미리 놓는 화면(Login·Register·Title·Lobby·Room), 다른 프리팹 안에 들어가는 부품(`Settings/` 폴더의 버튼·행·탭) | 씬이나 부모 프리팹에 들어 있음 |
| `Assets/Resources/UI/` | 코드가 실행 중에 만드는 창(MessagePopup·SettingsWindow·BattleHud·ResultPanel) | `Panels.LoadPrefab<T>("이름")`으로 불러 만듦 |

```mermaid
flowchart LR
    Code[화면 코드<br/>Show·Open·Create] --> Load["Panels.LoadPrefab&lt;T&gt;(이름)"]
    Load --> Res["Resources/UI/이름.prefab"]
    Res -.들어 있음.-> Parts["Prefabs/UI/Settings/*<br/>(부품)"]
    Scene[씬] -.놓여 있음.-> Placed["Prefabs/UI/*Panel.prefab"]
```

**왜:** 예전에는 코드가 만드는 창을 불러오는 방법이 두 가지였습니다. 결과 화면·전투 HUD는 `BattleAssets.asset`의 칸(인스펙터 연결)으로, 팝업·설정 창은 `Resources/UI` 경로로 불렀습니다. 위치만 보고 어떻게 쓰이는지 알 수 있게 경로 방식 하나로 맞추고, BattleAssets의 `resultPanel`·`battleHud` 칸은 지웠습니다. 불러오고 없을 때 오류를 남기는 코드도 `LoadPrefab` 하나로 모았습니다.

**지킬 것:** `Resources/UI`의 프리팹은 파일 이름이 곧 코드가 부르는 이름입니다(`nameof(클래스)`). 파일 이름을 바꾸거나 다른 폴더로 옮기면 불러오지 못하고 Console에 `[UI] 프리팹이 없습니다: …`가 나옵니다. 새로 코드가 만드는 창을 추가할 때도 여기에 두고 `LoadPrefab`으로 부릅니다.

**왜 EnsureEventSystem을 만들었나:** 전투 씬에는 EventSystem이 없어서 결과 화면과 동기화 팝업이 각자 `new GameObject(..., typeof(EventSystem), typeof(InputSystemUIInputModule))`를 했습니다. 한 곳으로 모아 입력 모듈을 바꿀 때 한 군데만 고치면 되게 했습니다.

### 3.3 문구표

화면 글자는 모두 [Content/n3.v1.TextTable/ko.json](../Content/n3.v1.TextTable/ko.json)에서 옵니다. 코드는 키만 압니다 (`AuthText`, `RoomText`, `Texts.Get`).

이번에 추가한 키:

| 키 | 문구 | 쓰는 곳 |
| --- | --- | --- |
| `ui.confirm` | 확인 | 공용 팝업 기본 버튼 글자 |
| `auth.register_done` | 회원가입에 성공하였습니다. | 회원가입 성공 팝업 |
| `auth.register_failed` | 회원가입에 실패했습니다.\n{0} | 회원가입 실패 팝업 (둘째 줄에 이유) |
| `result.cleared` | 현재 구역을 클리어했습니다. | 결과 화면 |
| `result.failed` | 팀이 전투에 실패했습니다. | 결과 화면 (사유 없을 때) |
| `result.time` | 플레이 시간 {0} | 결과 화면 |
| `result.team_kills` | 팀 총 처치: {0} | 결과 화면 |
| `result.rescues` | 동료 구조 {0} | 결과 화면 (서버 값이 없어 지금은 —) |

---

## 4. 화면 흐름

```mermaid
flowchart LR
    subgraph LoginScene[Login 씬]
        L[LoginPanel] -- 회원가입 --> R[RegisterPanel]
        R -- 로그인으로 --> L
        R -- 가입 성공 --> P[MessagePopup<br/>회원가입에 성공하였습니다.]
        P -- 확인 --> L
        R -- 가입 실패 --> F[MessagePopup<br/>회원가입에 실패했습니다. + 이유]
        F -- 확인 --> R
        L -- 로그인 성공 --> T[TitlePanel]
        T -- 로그아웃 --> L
    end
    subgraph LobbyScene[Lobby 씬]
        LB[LobbyPanel] -- 방 만들기·입장 --> RM[RoomPanel]
        RM -- 나가기·방 사라짐 --> LB
    end
    subgraph BattleScene[전투 씬]
        B[전투] --> RS[ResultPanel]
    end
    T -- 작전 시작 --> LB
    RM -- 방 시작 --> B
    RS -- 돌아가기 --> LB
    B -- 동기화 실패 --> SP[BattleSyncPopup<br/>로비 위에 표시]
```

- 같은 씬 안의 이동은 `Open<T>()`(패널 켜고 끄기), 씬 사이 이동은 `SceneFlow`가 합니다.
- 공용 팝업은 띄운 씬에 속해 씬이 바뀌면 같이 사라집니다. 전투 동기화 팝업만 씬을 넘어 남습니다 (9장).

---

## 5. 화면별 구조

각 화면은 "프리팹 구조 → 코드가 하는 일 → 이번에 바꾼 것" 순서입니다.

### 5.1 로그인·회원가입

프리팹: `LoginPanel.prefab`, `RegisterPanel.prefab` (구조가 같음)

```
LoginPanel            [Canvas, CanvasScaler, LoginPanel.cs]
├─ Background         전체 배경
├─ Logo               게임 로고 (위 가운데 기준)
├─ Window             입력 창. Vertical Layout Group이 아래 순서대로 쌓음
│  ├─ Id              아이디 입력칸
│  ├─ Password        비밀번호 입력칸
│  ├─ Submit          로그인 / 가입하기 (Enter와 같음)
│  ├─ RegisterButton  (RegisterPanel은 BackToLoginButton)   [ButtonHighlight: LoginPanel만]
│  │  └─ Label
│  │     └─ Indicator  마우스를 올리면 켜지는 글자 밑줄 (LoginPanel만)
│  ├─ QuitButton      게임 종료 (LoginPanel만)               [ButtonHighlight]
│  │  └─ Label
│  │     └─ Indicator
│  └─ Message         결과·오류 문구
└─ StudioLogo         스튜디오 로고 (LoginPanel만, 오른쪽 아래 기준)
```

코드:

| 파일 | 하는 일 |
| --- | --- |
| [AuthPanelBase.cs](../Assets/3.Script/Client/Auth/AuthPanelBase.cs) | 두 화면 공통: 이름으로 찾기, 제출(버튼·Enter, 중복 제출 방지), Tab으로 다음 칸, 결과 문구. `ShowPopup`으로 결과 팝업을 띄우고, 떠 있는 동안 제출 버튼과 Enter 동작을 끔. 실패 처리는 `OnFailure`를 덮어써서 바꿈 |
| [LoginPanel.cs](../Assets/3.Script/Client/Auth/LoginPanel.cs) | 로그인 요청(같은 공유기 방 모드면 3초 뒤 오프라인 로그인), 성공 시 TitlePanel. `Prefill`: 가입한 아이디를 채우고 비밀번호 칸으로 이동. `OnPrepareMore`에서 [게임 종료]를 `Bind`로 `SceneFlow.QuitGame`에 연결 (해제는 UiPanel) |
| [RegisterPanel.cs](../Assets/3.Script/Client/Auth/RegisterPanel.cs) | 가입 요청, 성공 시 공용 팝업 |
| [AuthApi.cs](../Assets/3.Script/Client/Auth/AuthApi.cs) | 메인 서버 `auth/login`, `auth/register` 호출과 입력 검사 |

회원가입 성공 순서:

```mermaid
sequenceDiagram
    participant U as 사용자
    participant R as RegisterPanel
    participant S as 메인 서버
    participant P as MessagePopup
    participant L as LoginPanel
    U->>R: 가입하기 (버튼 또는 Enter)
    R->>S: auth/register
    S-->>R: 결과
    R->>R: ShowPopup: 제출 버튼·Enter 동작 끄기, 문구 비움
    alt 성공
        R->>P: Show("회원가입에 성공하였습니다.")
        U->>P: 확인 (버튼 또는 Enter)
        P->>R: 확인 콜백 → 제출 다시 켬
        R->>L: Open<LoginPanel>() → Prefill(아이디)
        L->>L: 아이디 채우고 비밀번호 칸으로
    else 실패 (입력 규칙, 아이디 중복, 연결 실패)
        R->>P: Show("회원가입에 실패했습니다.\n이유")
        U->>P: 확인
        P->>R: 확인 콜백 → 제출 다시 켬, 비밀번호 칸으로
    end
```

**바꾼 것과 이유**

- 성공 알림을 팝업으로 (요청 사항). 전에는 로그인 화면으로 바로 넘어가 작은 글자로만 알려 놓치기 쉬웠습니다.
- 팝업이 떠 있는 동안 가입 버튼·Enter를 막습니다. 막지 않으면 Enter 한 번에 같은 아이디로 다시 가입 요청이 나가 "이미 사용 중인 아이디"가 뜰 수 있습니다.
- 로고 기준점: `Logo`가 왼쪽 위 기준에 x=960(가운데)으로 놓여 있던 것을 위 가운데 기준으로, `StudioLogo`를 오른쪽 아래 기준으로 바꿨습니다 (7장). 1920×1080 위치는 같습니다.

### 5.1a 로그인 화면의 글자 밑줄과 게임 종료 버튼

**왜:** 회원가입처럼 배경이 투명한 글자 버튼은 마우스를 올려도 버튼인지 알기 어렵습니다. 게임을 끄는 방법도 로그인 화면에 없었습니다.

**방식:** 타이틀 메뉴에 있던 강조 부품을 공용 `ButtonHighlight`로 바꿔 두 화면이 같이 씁니다. 새 부품을 만들지 않고, 로그인 화면만 `LoginPanel.OnPrepareMore`가 두 글자 버튼(`RegisterButton`, `QuitButton`)에 `UseAsTextLink()`를 직접 불러 동작 두 가지를 바꿉니다. 인스펙터에서 고르는 값은 없습니다 (화면마다 정해진 동작이라 프리팹마다 맞출 필요가 없음).

```mermaid
flowchart LR
    H[ButtonHighlight] -->|기본| T[TitlePanel 메뉴<br/>마우스를 올리면 그 버튼을 선택<br/>표시 하나만 켜짐]
    H -->|UseAsTextLink| L[LoginPanel 글자 버튼<br/>마우스를 올리면 밑줄만 켬<br/>입력칸 선택은 그대로]
```

| 동작 (코드 안 값) | TitlePanel | LoginPanel | 이유 |
| --- | --- | --- | --- |
| `selectOnHover` | 켬 | 끔 | 로그인 화면에서 켜 두면 마우스만 지나가도 입력칸 선택이 풀려 글자가 안 들어감 |
| `fitIndicatorToLabel` | 끔 | 켬 | 밑줄 너비를 글자 너비에 맞춤 (문구표에서 글자가 바뀌어도 맞음) |

- 표시 = 마우스가 올라가 있음 **또는** 선택됨. 꺼질 때(`OnDisable`) 마우스 상태를 지워 다시 켰을 때 밑줄이 남지 않습니다.
- 밑줄(`Indicator`)은 처음에 꺼진 Image입니다 (색 0.58, 0.02, 0.02, 두께 2, 글자 아래 5). 타이틀 메뉴 표시와 같은 빨간색입니다.
- **게임 종료:** `QuitButton`은 `RegisterButton`과 같은 모양의 글자 버튼입니다. 누르면 `SceneFlow.QuitGame()`이 게임을 끕니다. 에디터에서는 `Application.Quit`이 아무 일도 하지 않으므로 Play를 멈춥니다. 다른 화면에서도 같은 함수를 쓰면 됩니다.
- **수명:** 버튼은 `LoginPanel.OnPrepareMore`에서 `Bind`로 연결하고 해제는 UiPanel이 합니다. `OnPrepareMore`는 AuthPanelBase가 공통 준비를 끝낸 뒤 부르는 확장 지점입니다.
- 버튼이 하나 늘어 Window가 아래로 한 줄(버튼 40 + 간격 20) 길어집니다. 나머지 배치는 같습니다.

### 5.2 타이틀 메뉴

프리팹: `TitlePanel.prefab`

```
TitlePanel                 [Canvas, CanvasScaler, TitleMenu.cs]
└─ Background
   ├─ TitleLabel           타이틀 이미지
   ├─ StartButton          작전 시작 → Lobby 씬   [ButtonHighlight]
   │  └─ Label             버튼 글자
   │     └─ Indicator      선택 표시 (선택된 버튼만 켜짐)
   ├─ TutorialButton       (기능 미정)
   ├─ SettingButton        → 설정 창 (5.6)
   └─ LogoutButton         로그아웃 → LoginPanel
```

코드:

| 파일 | 하는 일 |
| --- | --- |
| [TitleMenu.cs](../Assets/3.Script/Client/Title/TitleMenu.cs) | 작전 시작(`SceneFlow.ToLobby`), 로그아웃(`Open<LoginPanel>`) |
| [ButtonHighlight.cs](../Assets/3.Script/Client/UI/ButtonHighlight.cs) (공용) | 버튼마다 붙음. 마우스를 올리면 그 버튼을 선택하고(기본, 로그인 화면은 `UseAsTextLink()`로 끔), 선택된 버튼의 Indicator만 켬 → 마우스·방향키 어느 쪽이든 표시가 하나만 켜짐. 아래 5.1a 참고 |

**바꾼 것과 이유**

- `TitleMenu`를 `UiPanel` 상속으로. 쓰지 않는 튜토리얼·설정 버튼 찾기와 빈 함수, 직렬화되지 않는 필드에 붙은 `[Header]`를 지웠습니다. 기능이 정해지면 그때 연결합니다.
- `MenuButtonHighlight`가 네임스페이스 없이(전역) 있던 것을 옮겼고, 로그인 화면도 쓰게 되어 공용 `N3.Client.UI.ButtonHighlight`(Client/UI 폴더)로 이름을 바꿨습니다. 스크립트 guid를 그대로 두어 TitlePanel의 연결은 유지됩니다. Indicator가 없으면 오류 로그를 남깁니다 (전에는 NullReferenceException). 글자와 Indicator는 Awake가 아니라 처음 쓸 때 찾습니다: 로그인 화면은 꺼진 채 준비되며 Awake보다 먼저 `UseAsTextLink()`를 부르기 때문입니다.
- 버튼 글자 오브젝트 `Text (Legacy)`(유니티 자동 이름) 4개를 `Label`로 바꿨습니다. 코드는 이름이 아니라 "버튼 아래 첫 Text"로 찾으므로 동작은 같고, 다른 프리팹과 이름이 같아집니다.
- `TitleLabel`의 크기(1.2, 1.8, 1.25)·위치(-450, 240)를 Login 씬이 덮어쓰고 있어서, 프리팹을 열면 실제 화면과 다르게 보였습니다. 값을 프리팹으로 옮기고 씬 덮어쓰기를 지웠습니다. 실제 화면은 같습니다.

### 5.3 로비

프리팹: `LobbyPanel.prefab` (방 카드 격자, 쪽 넘기기, 방 만들기). 이번에 구조는 바꾸지 않았습니다.

코드 [LobbyPanel.cs](../Assets/3.Script/Client/Lobby/LobbyPanel.cs): 2초마다 방 목록을 받아 카드 격자를 채우고(카드는 한 번 만들어 계속 다시 씀), 방을 만들거나 고르면 `Open<RoomPanel>()`.

**바꾼 것:** `UiPanel` 상속, `Find`·`Open`으로 통일.

### 5.4 방

프리팹: `RoomPanel.prefab`

```
RoomPanel                  [Canvas, CanvasScaler, RoomPanel.cs]
├─ Background              배경 (화면 전체)
│  ├─ SoldierA             방장 군인 이미지
│  └─ SoldierB             두 번째 플레이어 군인 이미지 (있을 때만)
├─ PlayRoomLabel           왼쪽 위 머리글 (로고 · 구분선 · OPERATION ROOM)   위 기준
├─ Host                    방장 정보 (HostDesig 아이디, HostLabel 배지)      왼쪽 가운데 기준
├─ Mate                    두 번째 플레이어 정보 (MateDesig, ReadyLabel/WaitingLabel 배지)  오른쪽 가운데 기준
├─ Message                 오류·안내 문구                                   위 가운데 기준
├─ HostMember · MateMember 방장 줄(왼쪽 병사 아래) · 참여자 줄(오른쪽 병사 아래), 가운데를 두고 마주 봄   아래 가운데 기준 (-220 / +220, 298)
├─ ReadyButton             준비 / 준비 취소 (방장이 아닐 때)                  아래 가운데 기준
├─ StartButton             시작 (방장일 때)                                 아래 가운데 기준
├─ RoomTitle               방 번호. 제목                                    왼쪽 아래 기준
└─ LeaveButton             나가기                                           오른쪽 아래 기준
```

코드는 세 갈래로 나뉘어 있습니다 (이번에 나눈 것이 아니라 원래 구조, 유지).

| 파일 | 하는 일 |
| --- | --- |
| [RoomPanel.cs](../Assets/3.Script/Client/Lobby/RoomPanel.cs) | 잇는 곳. 버튼 이벤트를 세션에 넘기고, 세션 상태를 화면에 넘김. 시작되면 전투로, 방이 사라지면 `Open<LobbyPanel>()` |
| [RoomPanelView.cs](../Assets/3.Script/Client/Lobby/RoomPanelView.cs) | 화면만: 이름으로 찾기, 방 상태를 글자·이미지·버튼 표시로. 버튼 연결은 RoomPanel이 `Bind`로 함 |
| [RoomSessionController.cs](../Assets/3.Script/Client/Lobby/RoomSessionController.cs) | 서버 세션만: 1초마다 `rooms/mine`, 준비·시작·나가기 요청, 오래된 응답 버리기 |

**바꾼 것과 이유**

- 기준점 (요청 사항, 7장): 아래쪽 요소가 위 기준으로 놓여 있어 화면이 16:9보다 길면 참가자 글자가 시작 버튼 위로 내려오고, 방 제목·나가기 버튼은 화면 밖으로 나갔습니다.
- `ReadyLabel `(이름 끝 공백)을 `ReadyLabel`로. 누가 이름을 정리하면 배지가 안 나오는 함정이었습니다 ([ROOM_SESSION_REVIEW.md](ROOM_SESSION_REVIEW.md) L1에서 권장했던 것).
- 시작 버튼 글자 `Text (Legacy)` → `Label` (준비·나가기 버튼과 같게).

### 5.5 전투 결과

프리팹: `Assets/Resources/UI/ResultPanel.prefab` (`Panels.LoadPrefab`으로 불러 만듦, 3.2a 참고).

코드 [ResultPanel.cs](../Assets/3.Script/Client/Battle/ResultPanel.cs): 전투가 끝나면 전투 씬 위에 띄워 서버 기록으로 글자를 채웁니다. 이름: `Progress`, `ClearTime`, `TotalKillCount`, `HostName`/`MateName`, `HostKillCount`/`MateKillCount`, `HostRescueCount`/`MateRescueCount`, `ReturnButton`.

**바꾼 것과 이유**

- 코드에 박혀 있던 한글 문구를 문구표 `result.*`로 (3.3). 다른 화면과 같이 문구표만 고치면 되게.
- EventSystem 만들기를 `Panels.EnsureEventSystem()`으로.
- 없는 글자 오브젝트가 있으면 NullReferenceException 대신 오류 로그만 남기고 나머지를 채웁니다.

### 5.6 설정 창 (만드는 중)

프리팹: 창은 `Resources/UI/SettingsWindow.prefab`(공용 팝업처럼 코드가 불러 만듦), 부품은 `Prefabs/UI/Settings/`. 아트 그림은 아직 없고 기능부터 짭니다. 전투 중에는 열지 않습니다 (전투는 2인이라 멈출 수 없어서). 탭별로 따로 부르지 않고 창 전체를 하나로 씁니다.

**구조:** 작은 프리팹을 조립합니다. 여러 번 쓰는 것만 프리팹으로 두고, 한 번만 쓰는 머리·탭 바·푸터는 창 안 오브젝트입니다.

```mermaid
flowchart TB
    W[SettingsWindow<br/>SettingsWindow.cs] --> H[Header: Title, HeaderRule]
    W --> B[TabBar<br/>ToggleGroup + Horizontal Layout]
    W --> C[Content]
    W --> F[Footer: FooterRule, Back, Apply]
    B --> T[SettingsTab × 4<br/>Toggle + Indicator + Label]
    C --> P[GameplayTab · DisplayTab · SoundTab · ControlsTab<br/>Vertical Layout]
    P --> CR[ChoiceRow: Label, ValuePlate/Value, ◀ ▶]
    P --> RR[RangeRow: Label, Slider, Value]
    CR --> SB[SettingsButton]
    F --> SB
```

| 프리팹 | 쓰는 곳 | 내용 |
| --- | --- | --- |
| `SettingsButton` | ◀ ▶, 돌아가기, 적용 | Button + Label(버튼 크기에 맞춰 늘어남). 기본 배경은 투명이고 적용만 빨간 배경(붓질 그림 자리) |
| `SettingsTab` | 탭 4개 | Toggle. 켜지면 `Indicator`(붓질 그림 자리)가 보임 |
| `ChoiceRow` | 목록에서 고르는 설정 | 이름, 값 칸(`ValuePlate` 안 `Value`), ◀ ▶ |
| `RangeRow` | 0~100 설정 | 이름, Slider, 값 숫자 |
| `GameplayTab` 등 4개 | `Content` | 행 묶음. Vertical Layout이 첫 행 y=100부터 50 간격으로 놓음 |

**탭 전환:** [SettingsWindow.cs](../Assets/3.Script/Client/Settings/SettingsWindow.cs)가 이름으로 탭 버튼(`GameplayButton`…)과 페이지(`GameplayTab`…)를 같은 순서로 짝짓습니다. 탭 Toggle이 켜지면 그 페이지만 켭니다. 하나만 켜 두는 것은 ToggleGroup이 맡아 코드가 하지 않습니다. 처음에는 프리팹에서 켜 둔 탭(게임플레이)을 보여 줍니다. 코드에서 특정 탭으로 열 때는 `Select(Page)`를 부릅니다.

**왜 Toggle인가:** 탭은 누른 뒤에도 켜진 채 남아야 하고 하나만 켜져야 합니다. Unity 기본 Toggle·ToggleGroup이 정확히 그 동작이라 따로 상태 코드를 만들지 않았습니다.

**열고 닫기:** 타이틀 [세팅]을 누르면 `TitleMenu`가 `SettingsWindow.Open(자기 Canvas)`로 창을 만들고, 메뉴 버튼 4개만 숨깁니다 (배경·로고는 그대로, 뒤 메뉴를 못 누르게). [ESC] 돌아가기 버튼이나 Esc 키로 닫으면 창이 스스로 지워지며 `Closed`를 알리고, 타이틀은 메뉴를 다시 보이고 [세팅]을 선택합니다. 씬과 TitlePanel 프리팹에 창을 미리 넣어 두지 않아, 열 때만 만들어지고 닫으면 사라집니다.

```mermaid
sequenceDiagram
    participant T as TitleMenu
    participant W as SettingsWindow
    T->>W: Open(Canvas) — Resources/UI에서 만듦
    T->>T: 메뉴 버튼 숨김, Closed 구독
    Note over W: 탭 Toggle → 페이지 전환
    W->>W: Back 버튼 / Esc → Close(): 스스로 지움
    W-->>T: Closed
    T->>T: 메뉴 버튼 다시 보임, [세팅] 선택
```

**지금은 사운드 탭만:** `SettingsWindow` 프리팹에서 게임플레이·화면·조작 탭 버튼과 게임플레이 페이지를 꺼 두고, 사운드 탭을 켠 채로 시작합니다. 프리팹과 코드는 그대로라 나중에 탭 버튼을 다시 켜면 바로 씁니다 (TabBar의 Horizontal Layout이 보이는 탭만 가운데로 모음).

**사운드 탭 → 실제 소리:** 슬라이더를 움직이면 바로 소리에 반영합니다. [적용]은 저장, [ESC] 돌아가기(버튼·Esc 키)는 저장하지 않은 변경을 되돌리고 닫습니다.

```mermaid
flowchart LR
    S[사운드 탭 슬라이더<br/>Master·Music·Effects·UIVolume] -->|움직임| P[SoundPage]
    P -->|Set: 바로 반영| SS[(SoundSettings<br/>0~100, PlayerPrefs)]
    A[적용] -->|Save| SS
    B[ESC 돌아가기] -->|Revert 후 닫기| SS
    SS -->|Changed| BGM[BgmPlaylist<br/>음량 = 0.6 × 전체 × 배경 음악]
    SS -.->|아직 소리 없음| FX[효과음·UI 소리: 값만 저장]
```

| 코드 | 하는 일 |
| --- | --- |
| [SoundSettings.cs](../Assets/3.Script/Client/Settings/SoundSettings.cs) | 음량 4개(처음 값 100). `Set`은 반영만, `Save`는 PlayerPrefs 저장, `Revert`는 저장값으로. 바뀌면 `Changed`. 소리 쪽은 `MusicScale`(전체 × 배경 음악) 같은 배율을 곱함 |
| [SoundPage.cs](../Assets/3.Script/Client/Settings/SoundPage.cs) | SoundTab의 행 이름(Master·Music·Effects·UIVolume)으로 Slider와 숫자를 찾아 SoundSettings에 이음. 열 때 저장값을 넣음 (프리팹의 90·65 등은 자리값) |
| [BgmPlaylist.cs](../Assets/3.Script/Client/Audio/BgmPlaylist.cs) | 곡 기본 음량(0.6) × `MusicScale`. 켜져 있는 동안 `Changed`를 구독해 바로 따라감 |

- 처음 값을 100으로 둔 이유: 설정을 한 번도 안 바꾼 사람은 지금까지와 같은 크기로 들립니다.
- 효과음·UI 소리는 아직 없어 값만 저장합니다. 나중에 소리를 낼 때 `SoundSettings.EffectsScale`·`UiScale`을 곱하고 `Changed`를 구독하면 됩니다.

**남은 일:** 다른 탭의 설정 연결, 조작 탭 방식, 아트 그림.

---

## 6. 공용 팝업 MessagePopup

파일: [Assets/Resources/UI/MessagePopup.prefab](../Assets/Resources/UI/MessagePopup.prefab), [Assets/3.Script/Client/UI/MessagePopup.cs](../Assets/3.Script/Client/UI/MessagePopup.cs)

### 6.1 왜 만들었나

- 요청: 팝업은 공용 프리팹 하나로.
- 전에는 팝업이 전투 동기화 팝업 하나뿐이었는데, 그것도 코드가 이미지·글자를 하나씩 만들어 그렸습니다. 아트가 모양을 바꿀 수 없고, 다른 곳에서 다시 쓸 수도 없었습니다.

### 6.2 프리팹 구조

```
MessagePopup          [Canvas(정렬 1000, 다른 UI 위), CanvasScaler(1920×1080, 가로·세로 반반), MessagePopup.cs]
└─ Dim                화면 전체 반투명 검정. 뒤 화면 클릭을 막음
   └─ Window          창 틀 (760×360)
      ├─ Title        제목. 비우면 숨김
      ├─ Message      안내 문구
      └─ ConfirmButton  확인 버튼 (방 화면 시작 버튼과 같은 이미지)
         └─ Label     버튼 글자
```

- `Resources/UI`에 둔 이유: 어느 씬에서든 씬 연결 없이 불러오기 위해서입니다(3.2a 위치 규칙). 그래서 폴더와 파일 이름을 바꾸면 안 됩니다.
- 모양(색·크기·이미지·글꼴)은 프리팹에서 자유롭게 바꿔도 됩니다. 이름 `Title`, `Message`, `ConfirmButton`만 지킵니다.

### 6.3 쓰는 방법 두 가지

| 방법 | 언제 | 예 |
| --- | --- | --- |
| `MessagePopup.Show(문구, 확인 뒤 할 일, 제목, 버튼 글자)` | 한 번 알리고 끝 | 회원가입 완료 |
| `MessagePopup.Create()` → `Set` / `Hide` / `Confirmed` | 계속 두고 내용을 바꿈 | 전투 동기화 팝업 (남은 초를 계속 바꿈) |

| 멤버 | 하는 일 |
| --- | --- |
| `Show(...)` | 만들고 내용을 넣어 띄움. 확인하면 지우고 콜백. 프리팹이 없으면 오류 로그 후 콜백을 바로 불러 다음 화면으로는 넘어가게 함 |
| `Create()` | 꺼진 팝업을 만듦 |
| `Set(문구, 제목, 버튼 글자)` | 내용을 넣고 켬. 켜진 채 다시 불러 문구만 바꿀 수 있음 |
| `Hide()` | 끔 (만들었던 EventSystem도 지움) |
| `Confirmed` | 확인했을 때 이벤트 |
| `DestroyOnConfirm` | 확인하면 지울지 (Show는 true) |
| `KeyboardConfirm` | Enter·Esc로도 확인할지 (기본 true, 전투 팝업은 false) |

### 6.4 키보드 확인 설계

Enter로 팝업을 닫을 때, 같은 Enter가 다른 곳에서 한 번 더 처리되면 안 됩니다.
- 팝업을 띄운 Enter로 팝업이 바로 닫히는 경우
- 팝업 확인 → 로그인 화면이 켜짐 → 같은 Enter로 로그인 요청이 나가는 경우

**방식: 키 동작(Input System `InputAction`)을 팝업이 보이는 동안에만 켭니다.** 매 프레임 키를 확인하지 않습니다.

```mermaid
sequenceDiagram
    participant U as 플레이어
    participant RP as RegisterPanel 제출 동작
    participant P as MessagePopup 확인 동작
    participant LP as LoginPanel 제출 동작
    U->>RP: Enter (가입 요청)
    Note over RP: 서버 응답 대기 → 몇 프레임 뒤 팝업 표시
    RP->>P: 팝업 켬 → OnEnable에서 확인 동작 Enable
    Note over P: 이미 눌려 있던 Enter에는 반응 안 함
    U->>P: 새로 Enter
    P->>P: 팝업 끔 → OnDisable에서 확인 동작 Disable
    P->>LP: 로그인 화면 켬 → 제출 동작 Enable
    Note over LP: 방금 그 Enter는 켜지기 전 입력이라 반응 안 함
```

- 버튼형 동작(`InputActionType.Button`)은 켜진 뒤에 새로 누른 키에만 반응합니다. 그래서 켜고 끄는 시점만 지키면 "이번 프레임에 눌렸나"를 따로 검사하지 않아도 두 번 처리되지 않습니다.
- 수명: 동작은 `OnPrepare`에서 만들고, `OnShown`·`OnHidden`에서 켜고 끄며, `OnRelease`에서 구독 해제 후 `Dispose`합니다. 로그인·회원가입 화면(AuthPanelBase)과 같은 방식입니다.
- `KeyboardConfirm`을 false로 하면 보이는 동안에도 동작을 켜지 않습니다 (전투 동기화 팝업).
- 버튼 클릭과 Enter가 같은 프레임에 와도 한 번만 확인합니다 (`Confirm`은 보일 때만 동작).
- 팝업이 뜨면 선택을 확인 버튼으로 옮겨, 뒤 화면 입력칸에 글자가 들어가지 않게 합니다.
- 이전에는 `Update`에서 매 프레임 키를 읽고 띄운 프레임을 건너뛰었습니다. 켜고 끄는 시점으로 같은 문제를 막을 수 있어 없앴습니다.

### 6.5 전투 동기화 팝업 (BattleSyncPopup)

파일: [BattleSyncPopup.cs](../Assets/3.Script/Client/Battle/BattleSyncPopup.cs). 모양은 공용 팝업을 쓰고, 언제 무엇을 보일지만 정합니다.

| 상태 | 표시 | 버튼 |
| --- | --- | --- |
| 재시도 중 (동기화 끊긴 지 2초부터) | 남은 초 | 나가기 → 연결 끊고 로비 |
| 전투가 동기화 실패로 끝남 | 사유 (로비 위에 남음) | 확인 → 닫기 |
| 그 외 | 숨김 | |

**바꾼 것과 이유**

- 코드로 그리던 화면을 공용 팝업으로 (6.1).
- 매 프레임 문구를 새로 만들어 넣던 것을, 남은 초나 상태가 바뀐 때만 넣도록 했습니다. 평소에는 메모리 할당이 없습니다.
- Enter·Esc는 전투 조작과 겹칠 수 있어 키보드 확인을 끕니다.

---

## 7. 배치 기준점(Anchor)

### 7.1 원인

모든 UI 캔버스는 기준 해상도 1920×1080, **가로에 맞춤**(Match Width)입니다. 그래서 화면 비율이 바뀌면 캔버스 가로는 항상 1920이고 **세로만** 달라집니다.

```
16:9 (1920×1080)                 더 긴 화면 (예: 1834×892 → 캔버스 1920×934)
┌──────────────────────┐          ┌──────────────────────┐
│ 위 기준 요소 ▲        │          │ 위 기준 요소 ▲        │  ← 위에서 같은 거리
│                      │          │                      │
│   Members (위에서 782)│          │                      │
│                      │          │   Members (위에서 782)│  ← 아래 버튼과 겹침
│   [ 시작 ] (아래 100) │          │   [ 시작 ] (아래 100) │
└──────────────────────┘          │ RoomTitle·나가기 ↓ 화면 밖
                                  └──────────────────────┘
```

방 화면의 `Members`, `RoomTitle`, `LeaveButton`은 화면 아래쪽에 있는데 **위 기준**이었습니다. 세로가 줄면 위에서 잰 거리는 그대로라 아래로 밀려 내려갔습니다.

### 7.2 규칙

**화면에서 붙어 있어야 할 가장자리를 기준점으로 잡습니다.** 위치 값은 그 가장자리에서 잰 거리로 바꿔, 1920×1080에서는 전과 같은 자리에 오게 했습니다.

| 프리팹 | 요소 | 전 (기준, 위치) | 후 (기준, 위치) |
| --- | --- | --- | --- |
| RoomPanel | Members | 왼쪽 위, (960, -782) | 아래 가운데, (0, 298) |
| RoomPanel | StartButton·ReadyButton | 왼쪽 아래, (960, 100) | 아래 가운데, (0, 100) |
| RoomPanel | RoomTitle | 왼쪽 위, (329, -983) | 왼쪽 아래, (329, 97) |
| RoomPanel | LeaveButton | 왼쪽 위, (1800, -1000) | 오른쪽 아래, (-120, 80) |
| RoomPanel | Host | 왼쪽 위, (330, -530) | 왼쪽 가운데, (330, 10) |
| RoomPanel | Mate | 왼쪽 위, (1650, -540) | 오른쪽 가운데, (-270, 0) |
| RoomPanel | Message | 왼쪽 위, (960, -260) | 위 가운데, (0, -260) |
| RoomPanel | PlayRoomLabel | 가운데, (-500, 420) | 위 가운데, (-500, -120) |
| LoginPanel·RegisterPanel | Logo | 왼쪽 위, (960, -350) | 위 가운데, (0, -350) |
| LoginPanel | StudioLogo | 가운데, (800, -500) | 오른쪽 아래, (-160, 40) |

로비·결과·타이틀 화면은 가운데 기준이거나 Layout Group으로 쌓여 있어 이 문제가 없어 그대로 뒀습니다.

---

## 8. 오디오(BGM)

파일: [BgmPlaylist.cs](../Assets/3.Script/Client/Audio/BgmPlaylist.cs), [BgmOrder.cs](../Assets/3.Script/Client/Audio/BgmOrder.cs). 전체 구조는 [BGM_STRUCTURE.md](BGM_STRUCTURE.md).

### 구조 (유지)

```mermaid
flowchart LR
    LoginScene[Login 씬 TitleBgm] --> P1[BgmPlaylist<br/>자기 AudioSource]
    LobbyScene[Lobby 씬 LobbyBgm] --> P2[BgmPlaylist<br/>자기 AudioSource]
    P1 & P2 --> O[BgmOrder.Next<br/>다음 곡 번호, 상태 없음]
```

- 씬마다 `BgmPlaylist`가 자기 AudioSource를 가지고, 씬이 바뀌면 같이 사라집니다. 전투 씬에는 BGM이 없습니다.
- **전역 재생기를 두지 않은 이유:** 씬마다 다른 곡을 처음부터 틀고 씬이 끝나면 멈추는 지금 동작에는 씬 오브젝트가 가장 단순합니다. 전역 재생기를 두면 "언제 멈출지"를 따로 관리해야 해서 얻는 것이 없습니다 (9장 기준).
- 곡 파일은 이미 스트리밍(Load Type: Streaming)으로 불러오고 있어 메모리 문제는 없습니다. 불러오기 설정은 바꾸지 않았습니다.

### 바꾼 것과 이유

- **창이 포커스를 잃으면 BGM 음소거**, 돌아오면 이어서 재생. 앞선 알트탭 수정([FIX_WAIT_TIMEOUT_AND_ALTTAB.md](FIX_WAIT_TIMEOUT_AND_ALTTAB.md))으로 게임이 뒤에서도 돌게 되면서 다른 창을 보고 있을 때도 음악이 나오게 됐기 때문입니다.
- 멈춤(Pause) 대신 음소거(mute)를 쓴 이유: 음소거는 재생 위치와 `isPlaying`을 바꾸지 않아서, "곡이 끝났다"고 잘못 보고 다음 곡으로 넘어가지 않습니다.

---

## 9. 전역(static) 사용 기준

**원칙: 불필요하게 전역으로 쓰지 않는다. 전역이 유리한 경우에만 쓴다.**

| 전역이 맞는 경우 | 예 |
| --- | --- |
| 상태 없는 도움 함수 (같은 입력 → 같은 결과) | `Panels`, `AuthText`, `RoomText`, `BgmOrder`, `RoomApi`·`AuthApi` 호출 함수 |
| 앱 전체가 같이 쓰는 읽기 데이터 | `Texts` (문구표 캐시), `SoundSettings` (음량 설정. 씬·화면과 수명이 같지 않고 소리 내는 쪽 모두가 읽음) |
| 씬을 넘어 유지해야 하는 상태 | `PlayerSession`(로그인한 아이디), `SceneFlow`(씬 이동 흐름), `BattleSyncPopup` 인스턴스(실패 안내가 전투 씬이 내려간 뒤 로비 위에 떠야 함) |
| 만들기 함수 (상태 없음) | `MessagePopup.Show`·`Create`, `ResultPanel.Show` |

이번 점검 결과:

- UI 코드에서 위 기준에 맞지 않는 전역 **상태**는 없었습니다.
- 공통 재생기(BgmPlayer)를 전역으로 만드는 안을 검토했지만, 위 이유(8장)로 만들지 않았습니다.
- `BattleSyncPopup`의 전역 인스턴스는 기준에 맞아 유지하고, 그 이유를 코드 주석에 남겼습니다. 대신 매 프레임 일하던 것을 바뀔 때만 하도록 줄였습니다.
- 서버 통신의 전역(`MainServerClient` 토큰 등)은 서버 통신부 정리 때 따로 봅니다.

---

## 10. 오브젝트 수명 관리 (맺고 끊기)

**원칙: 맺은 쪽이 끊는다. 켤 때(OnShown) 맺은 것은 끌 때(OnHidden), 준비할 때(OnPrepare) 맺은 것은 지울 때(OnRelease) 끊는다. `Bind`로 연결한 버튼은 UiPanel이 끊는다. 직접 만든 오브젝트는 만든 쪽이 지운다.** (UiPanel이 아닌 코드는 Unity의 Awake/OnEnable/OnDisable/OnDestroy로 같은 짝을 지킵니다.)

이렇게 해야 화면이 지워진 뒤에 남은 구독이 지워진 화면을 부르거나(MissingReferenceException), 같은 화면이 다시 켜질 때 구독이 두 번 걸리거나, 만든 오브젝트가 씬에 남아 다음 화면에 영향을 주지 않습니다.

### 10.1 람다 대신 이름 있는 메서드

람다(`() => ...`)로 맺으면 같은 람다를 다시 가리킬 수 없어 끊을 수 없습니다. 그래서 버튼·키 동작은 이름 있는 메서드로 맺습니다.
방 카드처럼 카드마다 다른 값이 필요하면 람다로 맺되 `Bind(카드, 람다)`를 써서, UiPanel이 보관했다가 그것으로 끊게 합니다.

### 10.2 화면별 맺고 끊기 표

| 코드 | 맺는 곳 | 맺는 것 | 끊는 곳 |
| --- | --- | --- | --- |
| UiPanel (모든 화면 공통) | `Bind` | 버튼 클릭 | 화면이 지워질 때 UiPanel이 모두 제거 |
| AuthPanelBase (로그인·회원가입) | OnPrepare | Submit·전환 버튼(`Bind`), Enter·Tab 키 동작과 그 구독 | OnRelease: 구독 해제, 키 동작 Dispose |
| | OnShown / OnHidden | 키 동작 켜기 | 키 동작 끄기 |
| AuthPanelBase | 결과 팝업을 띄울 때 (`ShowPopup`) | 결과 팝업 (`_popup`), 제출 Enter 동작 끔 | 확인하면 팝업이 스스로 지워지고 제출을 다시 켬. 그 전에 패널이 지워지면 OnRelease에서 팝업을 지움 |
| TitleMenu | OnPrepare | 시작·세팅·로그아웃 버튼(`Bind`) | UiPanel |
| LobbyPanel | OnPrepare | 만들기·이전·다음 버튼(`Bind`) | UiPanel |
| | 카드를 만들 때 | 카드 클릭(`Bind(카드, 람다)`) | UiPanel |
| | OnShown / OnHidden | 2초 목록 갱신 (InvokeRepeating) | CancelInvoke |
| RoomPanel | OnPrepare | 준비·시작·나가기 버튼 `Bind`(View가 찾은 버튼), 세션(RoomSessionController) 이벤트 5개 | 버튼은 UiPanel이 끊음. OnRelease: 세션 이벤트 해제 후 Dispose |
| | OnShown / OnHidden | 방 세션 시작 | 세션 멈춤 |
| RoomPanelView | 생성자 | 이름으로 찾기만 함 (맺는 것 없음) | 없음 |
| MessagePopup | OnPrepare | 확인 버튼(`Bind`), 확인 키 동작(보일 때만 Enable) | OnRelease (키 동작은 OnHidden에서 Disable, OnRelease에서 Dispose) |
| | 밖에서 | `Confirmed` 구독 | OnRelease에서 비움 (구독한 쪽이 먼저 끊어도 됨) |
| | 켤 때 | EventSystem (씬에 없을 때만 만듦) | 끌 때(Hide)와 OnRelease에서 지움 |
| BattleSyncPopup | Create가 부르는 Prepare | 공용 팝업 만들기, `Confirmed` 구독 | OnDestroy: 구독 해제, 팝업 지움, 전역 인스턴스 비움 |
| ResultPanel | OnPrepare | 돌아가기 버튼(`Bind`) | UiPanel |
| | Show | EventSystem (`_eventSystem`) | OnRelease에서 지움 |
| BgmPlaylist | Awake | AudioSource (자기 오브젝트에 붙임) | 오브젝트와 함께 지워짐 |
| SettingsWindow | OnPrepare | 탭 Toggle 4개 리스너(`_changed`에 보관), 돌아가기·적용 버튼(`Bind`), Esc 키 동작 | OnRelease: 탭 리스너 제거, 키 동작 Dispose, `Closed` 비움 |
| | OnShown / OnHidden | Esc 키 동작 켜기 | 끄기 |
| SoundPage | 생성자 (SettingsWindow.OnPrepare) | 사운드 슬라이더 4개 리스너 | Dispose (SettingsWindow.OnRelease) |
| BgmPlaylist | OnEnable / OnDisable | `SoundSettings.Changed` 구독 | 해제 |
| TitleMenu | 세팅을 누를 때 | 설정 창 (`_settings`), `Closed` 구독 | 창이 닫히면 비움. 그 전에 타이틀이 지워지면 OnRelease에서 구독 해제 후 창을 지움 |

### 10.3 기다리는 동안 화면이 사라질 때

서버 응답을 기다리는(async) 동안 씬이 바뀌어 화면이 지워질 수 있습니다. 기다림이 끝난 뒤에는 화면이 아직 있는지 먼저 봅니다 (`if (this == null) return;`, RoomSessionController는 세대 번호로 오래된 응답을 버림).

### 10.4 수명 그림

```mermaid
flowchart LR
    subgraph Scene[씬에 속함: 씬이 바뀌면 함께 지워짐]
        Panels[로그인·회원가입·타이틀·로비·방 패널]
        Popup1[MessagePopup.Show로 띄운 팝업]
        Result[ResultPanel + 만든 EventSystem]
        Bgm[BgmPlaylist + AudioSource]
    end
    subgraph App[앱 끝까지: DontDestroyOnLoad]
        Sync[BattleSyncPopup] --> Popup2[자식 MessagePopup]
    end
    Register[RegisterPanel] -- 만들고 지움 --> Popup1
```

---

## 11. 확인 방법과 남은 일

### 확인 방법

| 항목 | 방법 | 기대 결과 |
| --- | --- | --- |
| 방 화면 겹침 | Game 창을 Free Aspect로 가로로 길게 늘리고 방에 들어감 | 참가자 글자와 시작 버튼이 겹치지 않고, 방 제목·나가기 버튼이 화면 안에 있음 |
| 1920×1080 모습 | Game 창 1920×1080 | 전과 똑같음 |
| 회원가입 팝업 | 새 아이디로 가입 → Enter | 팝업 → Enter → 로그인 화면, 아이디 채워짐, 비밀번호 칸 선택됨. 가입 요청은 한 번만 |
| 동기화 팝업 | 전투 중 전투 서버를 멈춤 | 2초 뒤 공용 팝업 모양으로 남은 초 표시 |
| 결과 화면 | 전투 끝 | 문구가 전과 같음 (`BattleResultTests`가 같은 문구를 확인) |
| BGM | 타이틀에서 다른 창으로 알트탭 | 소리 꺼짐, 돌아오면 이어서 나옴 |

컴파일: 클라이언트 코드 전체(65개 파일)를 임시 프로젝트로 빌드해 오류 0개를 확인했습니다. 실제 Play 확인은 아직 하지 않았습니다.

### 주의

- Unity 에디터가 열린 상태에서 프리팹·씬 파일을 밖에서 고쳤습니다. 에디터에서 Login 씬이나 해당 프리팹이 열려 있다면, 저장하지 말고 다시 불러온 뒤 확인해 주세요 (에디터가 예전 값으로 덮어쓸 수 있음).
- `MessagePopup.cs.meta`와 프리팹은 서로를 가리키므로 함께 커밋해야 합니다.

### 남은 일

- 서버 통신부 정리 (요청됨, 다음 작업).
- 전투 HUD(`BattleHud`)는 구독이 없고 전역도 없습니다. 예전에 실행 중 코드로 만들던 모양(1P/2P 글자, 머리 위 화살표 그림, 대시 채움 칸, 머리 위 표시 캔버스)은 모두 프리팹으로 옮겼습니다 (아래 "전투 HUD 모양은 프리팹에" 참고). 전투 판정·연결(BattleClient·BattleWorld) 쪽은 다른 작업자 범위라 건드리지 않았습니다.
- 튜토리얼·설정 버튼은 기능이 정해지면 `TitleMenu`에 연결합니다.

## 전투 HUD 모양은 프리팹에

**왜:** UI는 이미지와 프리팹으로 모양을 짜는 것이 원칙인데, `BattleHud`가 실행 중에 글자 오브젝트·그림·채움 칸을 코드로 만들고 색과 크기까지 정하고 있었습니다. 프리팹을 열어도 실제 화면과 달라 고치기 어려웠습니다.

**방식:** 코드가 만들던 것을 같은 값 그대로 `BattleHud.prefab`(지금 위치 `Assets/Resources/UI/`)에 넣고, 코드는 이름으로 찾아 값(채움 양·투명도)만 바꿉니다.

```mermaid
flowchart LR
    subgraph 전[예전: Prepare에서 코드로 만듦]
        L1[Letter: 1P/2P 그림 숨기고 글자 생성]
        C1[CrispChevron: 화살표를 픽셀로 그림]
        R1[Recharge: 대시 채움 이미지 생성]
        V1[머리 위 표시에 Canvas 추가]
    end
    subgraph 후[지금: 프리팹에 있음]
        L2[Label · Label_1P/2P = Text + Shadow]
        C2[Chevron = Player_Chevron_Crisp.png]
        R2[Dash_1_Fill · Dash_2_Fill]
        V2[Marker_1P/2P의 Canvas]
    end
    L1 --> L2
    C1 --> C2
    R1 --> R2
    V1 --> V2
```

| 프리팹 오브젝트 | 내용 (예전 코드 값 그대로) |
| --- | --- |
| `Marker_nP/Label`, `Label_nP` | Image 대신 Text: HUD 폰트(Info와 같음), 굵게 18(칸 높이 26의 70%), 가운데, 넘침 허용, 1P 베이지(0.93, 0.85, 0.69)·2P 청록(0.31, 0.85, 0.80). Shadow (0, 0, 0, 0.6), 거리 (1, -1) |
| `Marker_nP/Chevron` | 그림을 `4.Sprite/GRAFTWAKE_HUD_Parts/Player_Chevron_Crisp.png`(100×76, 원본 25×19의 4배, 색 162, 220, 232를 그림에 넣음)로 교체. 밉맵·Trilinear, Pixels Per Unit 400 |
| `Dash_n/Dash_n_Fill` | 부모 칸을 꽉 채우는 Image. 부모와 같은 그림, 가로 채우기(Filled·Horizontal), 처음 채움 0 |
| `Marker_nP` | Canvas (Pixel Perfect 켬). 매 프레임 움직여도 HUD 전체를 다시 그리지 않고, 정수 픽셀에 맞춰 글자가 흐리지 않게 |

- 2026-12-30: `Label`·`Label_nP`는 다시 Image(`4.Sprite/UI/Ingame/Parts/Label_nP.png`, 높이 350px라 또렷함)이고, `Chevron`은 `Marker_1P.png`(파랑)·`Marker_2P.png`(빨강)입니다. 위 표의 해당 줄은 그 전 상태이고, `Player_Chevron_Crisp.png` 등 교체된 옛 HUD 그림 20장은 지웠습니다.
- 예전 1P/2P 그림(24px 추출본 `Label_1P.png`·`Label_2P.png`·`Player_Label_1P.png`)과 `Player_Chevron.png`는 쓰는 곳이 없어 지웠습니다.
