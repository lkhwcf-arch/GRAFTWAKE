# 수정 기록: 전투 대기방 시간 제한, 알트탭 시 세션 끊김

기준: 2026-12-22

> 2026-12-28: 재접속 기능을 없앴습니다. 아래의 "재접속 대기 5초·3번"은 당시 기준이며, 지금은 끊기면 바로 이탈 처리합니다.

프로젝트 점검에서 찾은 문제 두 가지를 고친 기록입니다. 각 항목에 무엇이 문제였는지, 왜 고쳐야 했는지, 어떻게 고쳤는지, 확인할 방법을 적었습니다.

| # | 문제 | 고친 파일 |
| --- | --- | --- |
| 1 | 상대가 들어오지 않으면 남은 사람이 최대 1시간 기다림 | `Assets/3.Script/Server/BattleServer.cs`, `Assets/3.Script/Server/BattleRoom.cs` |
| 2 | 창이 포커스를 잃으면(알트탭) 방·전투에서 끊김 | `ProjectSettings/ProjectSettings.asset`, `Assets/3.Script/Client/Flow/SceneFlow.cs` |

---

## 1. 전투 대기방(WaitingPlayers) 시간 제한

### 문제

전투 서버의 방은 `WaitingPlayers`(참가자 접속 대기) → `Loading`(맵·씬 준비) → `InBattle` → `Finished` 순서로 진행합니다.
`Loading`에는 30초 제한(`ReadyTimeoutSeconds`)이 있었지만 **`WaitingPlayers`에는 시간 제한이 없었습니다.**

그래서 아래 두 경우에 먼저 들어온 사람이 계속 기다렸습니다.

- **상대가 아예 접속하지 않음** (클라이언트 오류·강제 종료, 네트워크 문제 등)
  재접속 대기 시간 확인(`ReconnectWaitSeconds`)은 한 번이라도 접속한 사람(`EverConnected`)에게만 적용됩니다. 한 번도 들어오지 않은 사람에게는 아무 제한이 없었습니다.
- **상대가 접속했다가 시작 전에 나감**
  5초 뒤 이탈(`Left`) 처리되지만, 방을 닫는 조건이 "전원 이탈"(`AllLeft`)뿐이었습니다. 한 명은 남아 있으니 방이 닫히지 않습니다.
  이탈한 사람은 다시 들어올 수 없으므로(`JoinBattleResult.Left`) 이 방은 다시는 전원이 모일 수 없는데도 계속 기다렸습니다.

### 왜 고쳐야 했나

- 남은 플레이어는 화면에 아무 안내 없이 대기 상태로 멈춰 있게 됩니다.
- 메인 서버도 이 방을 정리하지 않았습니다. 전투 서버가 2초마다 `prepared` 생존 신호(`internal/battles/presence`)를 보내기 때문에, 메인 서버는 전투 결과 제한 시간인 `BATTLE_TIMEOUT_MS`(1시간)가 지나야 방을 지웁니다.
- 그동안 전투 서버에는 방과 방마다 따로 불러온 전투 씬 사본이 남아 자원을 씁니다.

### 고친 방법

1. **방을 만든 시각을 기록합니다.**
   `BattleRoom.CreatedAt`을 추가하고, `BattleServer.CreateRoom`에서 `Time.realtimeSinceStartup`을 넣습니다. 밀어 넣기·가져오기 두 경로 모두 `CreateRoom`을 거칩니다.

2. **입장 제한 시간 60초를 둡니다.**
   `JoinTimeoutSeconds = 60f`. `Update`에서 `WaitingPlayers`인 방이 만든 지 60초가 지나면 `CancelWaiting`을 부릅니다.
   60초는 클라이언트가 방 시작을 보고 전투 씬으로 넘어가 입장권을 받고 접속하는 데 넉넉한 시간입니다. 보통은 몇 초면 끝납니다.

3. **시작 전에 누가 나가면 기다리지 않고 바로 닫습니다.**
   `MarkLeft`에서 전원 이탈이 아니고 방이 `WaitingPlayers`이면 `CancelWaiting`을 부릅니다.

4. **`CancelWaiting`은 기존 실패 처리(`FailLoading`)와 같은 방식으로 닫습니다.**
   - 접속해 있는 사람에게 사유를 넣은 `BattleEnd`를 보냅니다: "함께할 플레이어가 입장하지 않아 전투가 취소되었습니다".
     클라이언트는 사유가 있는 `BattleEnd`를 받으면 재접속하지 않고 로비로 돌아갑니다 (`BattleClient.HandleBattleEnd`). 클라이언트는 고칠 필요가 없었습니다.
   - `AbortRoom`으로 메인 서버에 무산(`internal/battles/abort`)을 알리고, 최소 1초 뒤 방을 닫습니다. 메인 서버는 방을 지우고, 전적은 남지 않습니다.

5. **무산 보고가 두 번 가지 않게 막습니다.**
   두 사람이 모두 끊긴 채 대기 중이면, 같은 프레임에 첫 번째 이탈로 `CancelWaiting`이 방을 닫기 시작하고 두 번째 이탈로 "전원 이탈" 무산 보고가 한 번 더 나갈 수 있었습니다.
   `MarkLeft`에서 이미 `Finished`인 방이면 무산 처리를 건너뜁니다.

### 결정이 필요한 점

- 무산 사유 값: `internal.proto`의 `BattleAbortReason`에는 `LOAD_FAILED`, `ALL_LEFT`만 있습니다. 지금은 **`ALL_LEFT`(전투 미성립)로 보내고**, 자세한 이유는 `detail`에 적습니다. 예: "전투 시작 전 참가자 입장 시간 초과 (60초): player2".
  메인 서버 통계에서 두 경우를 나눠 보고 싶다면 N3_Server의 proto에 `BATTLE_ABORT_REASON_JOIN_TIMEOUT` 같은 값을 추가하고 양쪽 코드를 다시 생성해야 합니다.
- 60초가 길거나 짧으면 `BattleServer.JoinTimeoutSeconds` 하나만 바꾸면 됩니다.

### 확인 방법

1. 로컬 Docker로 메인 서버와 전투 서버를 띄우고, 클라이언트 두 개로 방을 만들어 시작합니다.
2. 시작 직후 한쪽 클라이언트를 강제 종료합니다 (전투 서버에 접속하기 전).
3. 남은 클라이언트가 약 60초 뒤 위 안내 문구와 함께 로비로 돌아오면 정상입니다.
   전투 서버 로그에 `전투 취소(전원 미입장)`이, 메인 서버 로그에 무산 처리가 남습니다.
4. 접속한 뒤 시작 전에 나가는 경우: 한쪽이 접속하고 `Loading`으로 넘어가기 전에 끊고 다시 들어오지 않으면, 재접속 대기 5초 + 1초 뒤 남은 사람이 로비로 돌아옵니다.
   다만 둘 다 접속하는 순간 바로 `Loading`으로 넘어가므로, 이 경우는 접속 시점이 엇갈릴 때만 생깁니다.

---

## 2. 알트탭(창 포커스 잃음) 시 세션 끊김

### 문제

Player Settings의 **Run In Background가 꺼져 있었습니다** (`ProjectSettings.asset`의 `runInBackground: 0`).
Windows 빌드에서 이 설정이 꺼져 있으면, 창이 포커스를 잃는 순간(알트탭, 다른 창 클릭, 작업 표시줄 클릭) 게임 루프가 멈춥니다. 그 사이 아래 일이 생깁니다.

| 상황 | 멈추는 것 | 결과 |
| --- | --- | --- |
| 방 화면(로비) | 방 생존 신호 `rooms/mine` (1초마다) | 10초 넘게 신호가 없으면 메인 서버가 방에서 내보냄 (`PRESENCE_TIMEOUT_MS`) |
| 전투 중 | 전투 서버와의 KCP 통신, 입력 전송 | 서버가 연결이 끊긴 것으로 보고, 5초 안에 돌아오지 않으면 이탈 처리. 재접속은 3번까지만 허용 |

`runInBackground = true`는 테스트 도구(`BattleSmoke`, `ClientSmokeRun`)에서만 켜고 있었습니다. 그래서 테스트에서는 이 문제가 보이지 않았습니다.

### 왜 고쳐야 했나

2인 협동 온라인 게임이라 한 사람이 끊기면 두 사람 모두의 판이 깨집니다. 알트탭은 메신저 확인처럼 평범한 행동이라 실제 플레이에서 자주 생깁니다.

### 고친 방법

1. **`ProjectSettings/ProjectSettings.asset`: `runInBackground: 0` → `1`**
   Unity의 Edit > Project Settings > Player > Resolution and Presentation > Run In Background 체크와 같습니다.
2. **`SceneFlow.KeepRunningInBackground()`를 추가했습니다.**
   `[RuntimeInitializeOnLoadMethod(BeforeSceneLoad)]`로 게임 시작 때 `Application.runInBackground = true`를 넣습니다.
   설정 파일만 바꾸면, 작업 중 Unity 에디터가 예전 값을 들고 있다가 설정을 저장하면서 다시 `0`으로 덮어쓸 수 있습니다. 코드로도 켜 두면 설정 값과 관계없이 빌드에서 항상 켜집니다.

### 참고

- 창이 뒤에 있어도 소리가 계속 나고, 프레임도 계속 그립니다. 뒤에 있을 때 소리를 줄이거나 프레임을 낮추고 싶다면 `OnApplicationFocus`에서 따로 처리해야 합니다 (이번에는 하지 않음).
- 전투 서버(Dedicated Server 빌드)는 화면이 없어 이 설정과 관계없습니다.

### 확인 방법

1. 클라이언트를 빌드해 실행하고 방에 들어갑니다.
2. 15초 이상 다른 창으로 알트탭했다가 돌아옵니다. 방에 그대로 있으면 정상입니다 (전에는 방에서 나가졌음).
3. 전투 중 10초 이상 알트탭했다가 돌아옵니다. 이탈 처리되지 않고 캐릭터가 그 자리에 있으면 정상입니다.

---

## 컴파일 확인

- `N3.Server.csproj`: `dotnet build` 오류 0개.
- `N3.Client.csproj`: 저장소에 있는 csproj의 파일 목록이 오래되어(지금은 없는 파일을 가리킴) 밖에서 빌드할 수 없습니다. Unity 에디터에서 컴파일을 확인해야 합니다.
