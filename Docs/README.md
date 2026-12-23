# 로그인·로비·방 UI 수정 안내 (기획·아트)

기준: 2026-12-22 (UI 구조 정리 반영. 구조·이유는 [UI_STRUCTURE.md](UI_STRUCTURE.md))

로그인·회원가입 화면, 로비 화면, 방 안 화면을 바꿀 때 보는 문서입니다.
코드는 기능(버튼 동작, 목록 채우기)만 맡고, **겉모습은 전부 프리팹에서 직접 바꿉니다.**
코드가 색·글꼴·크기를 덮어쓰지 않으므로, 프리팹에서 바꾼 그대로 게임에 나옵니다.

| 화면 | 프리팹 |
| --- | --- |
| 로그인 | `Assets/2.Model/Prefabs/UI/LoginPanel.prefab` |
| 회원가입 | `Assets/2.Model/Prefabs/UI/RegisterPanel.prefab` |
| 로비 (방 목록, 방 만들기) | `Assets/2.Model/Prefabs/UI/LobbyPanel.prefab` |
| 방 안 (참가자, 준비·시작·나가기) | `Assets/2.Model/Prefabs/UI/RoomPanel.prefab` |
| 타이틀 메뉴 | `Assets/2.Model/Prefabs/UI/TitlePanel.prefab` |
| 전투 결과 | `Assets/Resources/UI/ResultPanel.prefab` |
| 공용 안내 팝업 (회원가입 완료, 전투 동기화 실패 등) | `Assets/Resources/UI/MessagePopup.prefab` |
| 설정 창 (지금은 사운드 탭만) | `Assets/Resources/UI/SettingsWindow.prefab`, 부품은 `Assets/2.Model/Prefabs/UI/Settings/` |
| 전투 HUD | `Assets/Resources/UI/BattleHud.prefab` |

**폴더 규칙:** 씬에 놓는 화면과 부품은 `Prefabs/UI`, 코드가 실행 중에 불러 만드는 창은 `Resources/UI`에 있습니다. `Resources/UI`의 프리팹은 **파일 이름과 폴더를 바꾸지 마세요** (코드가 그 이름으로 불러옵니다).

## 1. 지켜야 할 것은 하나: 오브젝트 이름

코드는 프리팹 안의 오브젝트를 **이름으로** 찾습니다. 아래 표의 이름만 그대로 두면 나머지는 자유롭게 바꿔도 됩니다.

- 이름을 바꾸거나 지우면 그 기능이 동작하지 않습니다. 이때 Console 창에 `[UI] LobbyPanel에 'PrevButton' (Button)가 없습니다.`처럼 무엇이 없는지 빨간 오류가 나옵니다.
- 이름 오브젝트를 다른 부모 밑으로 옮기는 것은 괜찮습니다. 같은 프리팹 안이면 어디에 있어도 찾습니다.
- 표의 이름을 다른 오브젝트에 중복해서 쓰지 마세요 (같은 종류끼리 겹치면 어느 쪽이 잡힐지 알 수 없습니다).

### LoginPanel / RegisterPanel

| 이름 | 종류 | 역할 |
| --- | --- | --- |
| `Id` | InputField | 아이디 입력칸 |
| `Password` | InputField | 비밀번호 입력칸 |
| `Submit` | Button | 로그인 / 가입하기 (Enter 키도 같은 동작) |
| `RegisterButton` | Button | (LoginPanel) 회원가입 화면으로 |
| `QuitButton` | Button | (LoginPanel) 게임 종료. 에디터에서는 Play를 멈춤 |
| `BackToLoginButton` | Button | (RegisterPanel) 로그인 화면으로 |
| `Message` | Text | 결과·오류 문구 |

LoginPanel의 `RegisterButton`·`QuitButton`은 마우스를 올리면 글자 밑에 빨간 줄이 켜집니다. 줄은 버튼 `Label` 아래의 `Indicator` 이미지이고, 색·두께·위치는 그 이미지에서 바꾸면 됩니다 (너비는 글자 너비에 자동으로 맞춰짐). 버튼에 붙은 `ButtonHighlight`가 켜고 끕니다.

Tab 키는 `Id` → `Password` 순서로 옮겨 갑니다. 두 버튼을 가로로 묶은 `Actions`는 배치용이라 이름을 바꾸거나 없애도 됩니다.

회원가입 결과는 공용 팝업으로 알립니다. 성공하면 "회원가입에 성공하였습니다."가 뜨고 [확인](또는 Enter)을 누르면 로그인 화면으로 돌아가 가입한 아이디가 채워집니다. 실패하면 "회원가입에 실패했습니다."와 이유가 뜨고, 확인하면 회원가입 화면에 남습니다.

화면 모습은 프리팹에서만 바꿉니다. 씬(`Assets/1.Scene/Login.unity`)에서 바꾼 값은 그 씬에만 적용되어 프리팹과 실제 화면이 달라지므로 씬에서는 바꾸지 마세요. (타이틀 이미지 `TitleLabel`의 크기·위치를 씬에서 덮어쓰던 것은 프리팹으로 옮겼습니다. 입력칸·버튼 위치처럼 Layout Group이 자동으로 정하는 값은 씬에 기록되어도 괜찮습니다.)

### LobbyPanel

| 이름 | 종류 | 역할 |
| --- | --- | --- |
| `RoomList` | 빈 오브젝트(RectTransform) | 방 카드가 들어가는 영역 |
| `RoomItem` | Button | 방 카드 **원본**. 꺼 둔 상태로 둡니다. 게임 중에 이것을 복사해 카드를 만듭니다 |
| `Empty` | Text | 방이 없을 때 보이는 안내 |
| `PrevButton` / `NextButton` | Button | 이전 쪽 / 다음 쪽 |
| `Page` | Text | 쪽 번호 (예: 1 / 3) |
| `TitleInput` | InputField | 방 제목 입력칸 |
| `CreateButton` | Button | 방 만들기 |
| `Message` | Text | 오류·안내 문구 |

`RoomItem` 바로 아래 자식 글자(Text) 이름:

| 이름 | 들어가는 내용 |
| --- | --- |
| `No` | 방 번호 |
| `Title` | 방 제목 (비어 있으면 "아이디님의 방") |
| `Host` | 방장 아이디 |
| `Count` | 인원 (예: 1/2) |
| `State` | 상태 (대기중) |

카드 자식은 이 다섯 개가 없어도 오류는 나지 않고 그 칸만 비어 보입니다. 필요 없는 칸은 지워도 됩니다.

### RoomPanel

| 이름 | 종류 | 역할 |
| --- | --- | --- |
| `RoomTitle` | Text | "방 번호. 제목" |
| `HostMember` | Text | 방장 줄 (왼쪽 병사 아래, 오른쪽 정렬) |
| `MateMember` | Text | 참여자 줄과 준비 상태 (오른쪽 병사 아래, 왼쪽 정렬). 둘이 가운데를 두고 마주 봄 |
| `ReadyButton` | Button | 준비 / 준비 취소 (입장한 사람에게만 보임) |
| `StartButton` | Button | 시작 (방장에게만 보임) |
| `LeaveButton` | Button | 나가기 |
| `Message` | Text | 오류·안내 문구 |
| `SoldierA` | Image | 방장 군인 이미지 (항상 보임) |
| `SoldierB` | Image | 두 번째 플레이어 군인 이미지 (두 번째 플레이어가 있을 때만 보임, 프리팹에서는 꺼 둠) |
| `Host` | 오브젝트 | 방장 정보 묶음 (항상 보임) |
| `Mate` | 오브젝트 | 두 번째 플레이어 정보 묶음 (두 번째 플레이어가 있을 때만 보임, 프리팹에서는 꺼 둠) |
| `HostDesig` | Text | 방장 아이디 |
| `MateDesig` | Text | 두 번째 플레이어 아이디 |
| `ReadyLabel` | 오브젝트 | 두 번째 플레이어 준비 완료 배지 (예전 이름 끝에 있던 공백은 지웠습니다) |
| `WaitingLabel` | 오브젝트 | 두 번째 플레이어 대기 중 배지 |

### MessagePopup (공용 안내 팝업)

`Assets/Resources/UI/MessagePopup.prefab` 하나를 여러 곳에서 같이 씁니다. 여기서 바꾼 모양이 모든 안내 팝업에 적용됩니다. 실행 중에 불러오므로 **`Resources/UI` 폴더와 파일 이름을 바꾸지 마세요.**

| 이름 | 종류 | 역할 |
| --- | --- | --- |
| `Title` | Text | 제목. 제목이 없는 팝업(회원가입 완료)에서는 숨겨집니다 |
| `Message` | Text | 안내 문구 |
| `ConfirmButton` | Button | 확인·나가기 버튼. 아래 첫 Text가 버튼 글자입니다 |

`Dim`(뒤 화면을 어둡게 하고 클릭을 막는 판)과 `Window`(창 틀)는 이름을 바꾸거나 모양을 자유롭게 바꿔도 됩니다.

### 배치 기준점(Anchor) 규칙

캔버스는 가로 1920 기준으로 크기를 맞추므로, 화면이 16:9보다 길거나 짧으면 **세로 길이만** 달라집니다.
그래서 각 요소는 화면에서 붙어 있어야 할 가장자리를 기준점으로 잡아야 합니다. 예: 시작 버튼처럼 아래쪽에 있는 것은 아래 기준, 로고처럼 위쪽에 있는 것은 위 기준.
아래쪽에 있는 것을 위 기준으로 두면 화면 비율이 바뀔 때 다른 요소와 겹치거나 화면 밖으로 나갑니다 (방 화면에서 참가자 글자가 시작 버튼과 겹치던 원인).

## 2. 자유롭게 바꿔도 되는 것

- **이미지**: 버튼·패널·카드의 Image 컴포넌트에서 `Source Image`를 바꿉니다. 지금 들어 있는 회색은 임시 색입니다.
  - 늘어나는 이미지(버튼, 창 틀)는 Sprite Editor에서 Border(9분할)를 지정하고 Image Type을 `Sliced`로 하면 크기가 바뀌어도 모서리가 깨지지 않습니다.
  - Image의 `Color`는 이미지에 곱해집니다. 이미지 원래 색 그대로 쓰려면 흰색으로 두세요.
- **버튼 반응 색**: Button 컴포넌트의 `Transition`(Color Tint / Sprite Swap)으로 마우스 올림·누름·비활성 모양을 정합니다. 이전·다음 버튼은 더 넘길 쪽이 없으면 비활성 모양이 됩니다.
- **글꼴·글자 크기·색·정렬**: Text 컴포넌트에서 바꿉니다.
- **배치·크기·간격**: RectTransform, Layout Group, Layout Element에서 바꿉니다. 이름이 없는 오브젝트(배경, 로고, 장식, 줄 묶음 `Pager`·`CreateRow` 등)는 추가·삭제해도 됩니다.
- **카드 모양**: `RoomItem` 안 배치와 이미지를 마음대로 바꿉니다. 카드 크기와 카드 사이 간격은 `RoomList`의 Grid Layout Group(`Cell Size`, `Spacing`)에서 정합니다.

## 3. 한 쪽에 보이는 방 카드 수

한 쪽에 보여 줄 카드 수는 8개(`RoomList` 격자 2열 × 4행)로 코드에 정해져 있습니다 (`LobbyPanel.CardsPerPage`).
격자의 열·행 수를 바꾸려면 프로그래머에게 이 값도 같이 바꿔 달라고 해 주세요. 예: 3열 × 3행 = 9.

## 4. 화면 글자(문구) 바꾸기

버튼 글자와 안내 문구는 프리팹이 아니라 문구표에서 바꿉니다. 게임을 실행하면 프리팹에 적힌 글자 대신 문구표 내용으로 바뀝니다.

- 파일: `Content/n3.v1.TextTable/ko.json`
- 로그인·회원가입은 `auth.`, 로비는 `lobby.`, 방 안은 `room.`으로 시작하는 항목입니다. `{0}`, `{1}` 자리에는 아이디·번호 같은 값이 들어가므로 지우지 마세요.

| 항목 | 지금 문구 |
| --- | --- |
| `lobby.create` | 방 만들기 |
| `lobby.title_placeholder` | 방 제목 (비우면 기본 제목) |
| `lobby.default_title` | {0}님의 방 |
| `lobby.room_host` | 방장 {0} |
| `lobby.room_count` | {0}/{1} |
| `lobby.room_waiting` | 대기중 |
| `lobby.prev` / `lobby.next` | < 이전 / 다음 > |
| `lobby.page` | {0} / {1} |
| `room.header` | {0}. {1} |

## 5. 정해져 있어서 프리팹으로 못 바꾸는 것

바꾸려면 개발에 요청해 주세요 (서버도 같이 바꿔야 합니다).

- 방 제목 최대 20자
- 방 정원 2명
- 목록 갱신 주기 2초, 방 안 갱신 주기 1초
- 목록에는 들어갈 수 있는 방(대기 중이고 자리가 남은 방)만 나옵니다
