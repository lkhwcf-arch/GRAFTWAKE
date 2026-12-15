# 방 화면 통신 분리 작업 점검 기록

기준: 2026-12-15 (커밋 전 작업 트리 기준)

방 화면(RoomPanel)에서 서버 통신을 분리한 작업과, 같이 들어간 생존 신호(presence) 변경을 점검한 기록입니다.
남은 문제는 [4. 남은 문제](#4-남은-문제)에 우선순위 순서로 정리했습니다.

## 1. 바뀐 내용

### 클라이언트 (GRAFTWAKE, `Assets/3.Script/Client/Lobby/`)

| 파일 | 담당 |
| --- | --- |
| `RoomApi.cs` | 메인 서버 HTTP 호출. 모든 예외를 `RoomApiError`(종류: Connection / Http / InvalidResponse / Unexpected)로 바꿔 돌려줌 |
| `RoomSessionController.cs` | 폴링, 준비·시작·나가기 요청, 세션 수명. UnityEngine을 참조하지 않음 |
| `RoomSnapshot.cs` | 서버 `Room`을 화면용 상태로 변환 (방장, 두 번째 플레이어, 내 준비 여부) |
| `RoomPanelView.cs` | 프리팹 오브젝트 찾기, 글자·이미지·배지·버튼 표시 |
| `RoomPanel.cs` | 위 클래스 연결, 로비 복귀, 전투 진입 |
| `RoomText.cs` | `RoomApiError`를 화면 문구로 변환 |

컨트롤러가 처리하는 상태 규칙:

- 요청마다 순번을 매겨, 명령(준비·시작·나가기)보다 먼저 출발한 폴링 응답은 버립니다. 늦게 온 응답이 최신 상태를 덮어쓰지 않습니다.
- 패널을 끄고 켤 때마다 세대 번호를 올립니다. 이전 세대의 응답은 버립니다. RoomPanel은 파괴되지 않고 재사용되기 때문입니다.
- 요청 플래그(`_refreshing`, `_busy`)는 `finally`에서 풉니다. 예외가 나도 폴링과 버튼이 멈추지 않습니다.
- 응답 코드별 처리:
  - 404: 세션을 끝내고 로비로 돌아갑니다. 사유 문구를 표시합니다.
  - 401: 폴링을 멈춥니다.
  - 429: 폴링 간격을 3초로 늘립니다. 성공하면 1초로 돌아옵니다.
- STARTED를 받으면 화면은 그리지 않고 전투 진입만 합니다.

화면: `SoldierA`와 `Host`는 항상 보입니다. `SoldierB`와 `Mate`는 두 번째 플레이어가 있을 때만 보입니다. 프리팹 기본값은 꺼짐입니다.

### 서버 (생존 신호)

| 위치 | 변경 |
| --- | --- |
| N3_Server `src/matchmaking/rooms.ts` | 대기 방 생존 기준 15초 → **10초**. 250ms 타이머로 만료를 정리함. 로비 목록·초대 조회는 생존 신호로 세지 않음 |
| N3_Server `internal.proto`, `routes/internal.ts` | `POST /internal/battles/presence` 추가. 첫 보고부터 시작된 방을 10초 기준으로 감시함 |
| GRAFTWAKE `Server/BattleServer.cs`, `MainServerApi.cs` | 전투 서버가 방마다 2초 간격으로 PREPARED/RUNNING을 보고함. 404를 받으면 방을 닫음 |
| GRAFTWAKE `Protocol/Generated/Internal.cs` | N3_Server 생성 코드와 같음 (비교 확인) |

## 2. 검증 결과

| 항목 | 결과 |
| --- | --- |
| Unity 컴파일 (`N3.Client`, `N3.Client.EditModeTests`) | 통과. 소스를 마지막으로 수정한 뒤 Unity가 DLL을 다시 만듦 |
| N3_Server `npm test` | 127개 통과, 실패 0 |
| Unity EditMode 테스트 (`RoomSessionControllerTests` 15개, `BattlePresenceScheduleTests`) | **실행 기록 없음.** Test Runner에서 실행해 확인해야 함 |
| 실제 2인 플레이 (입장 → 준비 → 시작 → 전투) | 미확인 |

## 3. 이전 점검 항목 처리 상태

| 항목 | 상태 |
| --- | --- |
| `OnLeft` 메서드 없음 (컴파일 에러) | 해결 |
| `RoomApi.Call`이 파싱 실패·IO·설정 오류를 그대로 내보냄 | 해결 (모든 예외를 변환, 예상 밖 오류는 로그) |
| 예외 시 `_refreshing`/`_busy`가 true로 고정됨 | 해결 (`finally`) |
| 늦은 폴링 응답이 최신 상태를 덮어씀 | 해결 (요청 순번) |
| 폴링 중 버튼 클릭이 무시됨 | 해결 |
| 요청 중 버튼이 비활성화되지 않음 | 해결 (`BusyChanged`) |
| 404로 로비에 돌아갈 때 사유가 없음 | 해결 (`Left`에 사유 전달) |
| 404 처리가 두 곳에 나뉨 | 해결 (컨트롤러로 모음) |
| 401·429에서도 1초마다 요청 | 해결 |
| 복구 뒤에도 오류 문구가 남음 | 해결 |
| 패널 재사용 시 이전 방 응답이 섞임 | 해결 (세대 번호) |
| 꺼진 패널에 콜백이 들어옴 | 해결 (세대 번호 + 활성 검사) |
| STARTED 때 화면을 먼저 그림 | 해결 |
| View `Dispose` null 안전성 | 해결 |

## 4. 남은 문제

### 높음

**H1. 배포 순서를 지키지 않으면 모든 전투가 시작 직후 끝남**
- 새 전투 서버는 `/internal/battles/presence`가 404를 돌려주면 "방이 만료됐다"고 보고 방을 닫습니다 (`BattleServer.UpdatePresence`).
- 이 경로가 없는 이전 메인 서버는 404를 돌려줍니다. 그래서 새 전투 서버를 먼저 올리면 모든 전투가 곧바로 무산됩니다.
- 조치:
  - **메인 서버(N3_Server)를 먼저 배포**합니다. 반대 순서(새 메인 서버 + 이전 전투 서버)는 문제없습니다. 메인 서버는 첫 보고가 와야 감시를 시작하기 때문입니다.
  - 가능하면 "방이 없음" 404와 "경로가 없음" 404를 구분하도록 응답 본문(ErrorCode)을 확인합니다.

**H2. 401(인증 만료)이 나면 방 화면에서 나갈 방법이 없음**
- 401을 받으면 세션이 끝나고 `Active`가 false가 되어, 나가기 버튼까지 모두 비활성화됩니다 (`RoomPanel.OnError`, `OnBusyChanged`).
- 로그인 화면으로 보내는 흐름도 없어서, 사용자는 게임을 다시 켜야 합니다.
- 조치: 401이면 로그인 씬으로 보내거나, 최소한 나가기 버튼은 살려서 로비로 돌아갈 수 있게 합니다.

**H3. 대기 방 생존 기준(10초)이 클라이언트 요청 제한 시간(10초)과 같음**
- 클라이언트는 응답을 받아야 다음 폴링을 보냅니다. `MainServerClient`의 HttpClient Timeout은 10초입니다.
- 요청 하나가 서버에 닿지 못하고 시간 초과될 때까지 기다리면, 그사이 생존 기준을 넘겨 방에서 쫓겨날 수 있습니다. 예전 15초 기준에는 여유가 있었습니다.
- 조치: 방 폴링 요청은 제한 시간을 짧게(예: 3초) 하거나, 서버 기준을 15초로 되돌립니다.

### 중간

**M1. 전투 중에 메인 서버 방이 만료되면 플레이어에게 "맵 로드 실패"가 표시됨**
- presence 404를 받으면 `FailLoading`을 호출합니다. 그래서 전투 중이어도 `BattleEnd`에 "맵 로드 실패: …"가 실리고, 무산 사유도 `LoadFailed`로 보고됩니다.
- 조치: 전투 중 만료용 종료 사유와 문구를 따로 둡니다.

**M2. 새 오류 문구 키가 문구표에 없음**
- `RoomText.Error`가 `network.invalid_response`, `network.unexpected_error`를 찾지만, `Content/n3.v1.TextTable/ko.json`에 없습니다.
- 지금은 "서버 오류가 발생했습니다. (0)"이 나옵니다.
- 조치: ko.json에 두 키를 추가합니다.

**M3. Unity 테스트 미실행**
- `RoomSessionControllerTests`가 위의 해결 항목을 대부분 확인하는 테스트입니다. 컴파일만 됐고 실행 결과가 없습니다.
- 조치: Window > General > Test Runner > EditMode에서 실행합니다.

### 낮음

- **L1.** 프리팹 오브젝트 이름 `ReadyLabel `에 끝 공백이 있습니다. 코드도 공백을 포함해 찾기 때문에, 누가 이름을 정리하면 배지가 동작하지 않습니다. 프리팹과 `RoomPanelView`에서 함께 `ReadyLabel`로 바꾸는 것을 권장합니다.
- **L2.** `BattlePresenceSchedule` 클래스가 `MainServerApi.cs` 안에 있고, 이 서버 테스트가 `N3.Client.EditModeTests` 어셈블리에 들어 있습니다. 파일과 테스트 어셈블리를 서버용으로 분리하면 찾기 쉽습니다.
- **L3.** `ApiBoundaryConvertsBodyReadException` 테스트가 리플렉션으로 `RoomApi`의 private 메서드 `Call`을 호출합니다. 메서드 이름을 바꾸면 컴파일 에러 없이 테스트만 실패합니다.
- **L4.** `RoomSnapshot.State`가 프로토콜 enum(`RoomState`)을 그대로 노출합니다. 화면이 프로토콜에 의존하지 않게 하려는 목적에는 조금 어긋납니다.
- **L5.** `Members` 글자(참가자 목록)와 새 `Host`/`Mate` 블록이 같은 정보를 함께 보여 줍니다. 디자인상 하나만 쓸지 정해야 합니다.

## 5. 함께 확인할 것

- 이번 작업은 GRAFTWAKE와 N3_Server **두 저장소**에 걸쳐 있습니다. 같이 커밋·배포해야 합니다(H1 순서).
- 프로토콜 생성 코드(`Internal.cs`)는 N3_Server의 `generated/csharp`와 같아야 합니다. proto를 바꾸면 양쪽을 같이 갱신합니다.
- 프리팹 이름 표: [README.md](README.md)의 RoomPanel 항목.
