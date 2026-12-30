# 클라이언트 Mirror 연결·수명주기

기준: 2026-12-09, 기존 전투 서버 설계 문서와 현재 Protobuf 계약. 스냅샷·입력 보강 2026-12-10 (에디터 격리 검사 대기, 실제 2클라이언트 동기화 미검증).

## 호출과 소유권

로비에서 메인 서버의 방 시작 상태를 확인한 뒤 `BattleClient.Connect(roomId, playerId)` 호출. 주소는 `NetworkProfiles.LoadActive()`에서 읽는다. 이 클래스는 클라이언트 접속과 서버 메시지 수신만 담당한다.

| 계약 | 클라이언트 처리 |
| --- | --- |
| `JoinBattleRequest` | 인증 콜백에서 메인 서버 `rooms/battle-ticket`으로 새 입장권을 받아 `ticket` 전송 (접속마다, 설계 5.1) |
| `JoinBattleResponse` | 승인 시 Mirror 인증 완료, `JoinResult` 알림 |
| `BattleStart` | 맵 확인(아래) 통과 시에만 `LatestBattleStart`·`LatestMap` 사본 보관, `IsBattleActive=true`, `BattleStarted` 알림 |
| `BattleEnd` | `LatestBattleEnd` 사본 보관, 활성 상태 해제, `BattleEnded` 후 연결 정리 |
| `BattleSnapshot` | 전투 중에만 받음. 새 tick + 전체 검사 통과 시 `LatestSnapshot` 보관, `SnapshotReceived` 알림 (같은 객체, 읽기 전용) |
| `PlayerInput` | `SendInput`: 전투 중·연결 중에만 비신뢰 채널로 전송. null·NaN·무한대는 보내지 않고 길이 1 초과는 1로 줄임. 세션이 소유한 `seq`를 붙임 (아래) |

수신 최신 상태 속성은 매번 사본을 반환한다. 소비자가 이벤트 데이터나 반환값을 변경해도 저장 상태를 바꾸지 않는다. 예외: `SnapshotReceived` 인자는 GC 할당을 줄이려 보관본을 그대로 넘기므로 읽기만 한다. 빈 ID·잘못된 입장 응답·정의되지 않은 입장 결과는 거절한다. 파싱 불가능한 시작·종료 메시지는 경고 후 무시한다.

핸들러 등록·해제와 접속 재시도는 자신이 속한 매니저를 확인한다. 이전 세션 콜백으로 새 세션의 핸들러·상태를 덮어쓰지 않는다.

## 이동 스냅샷 (서버 권한)

- 순서: `tick`을 uint32 순환 비교(`(int)(tick - last) > 0`)해 더 새로운 것만 받는다. 늦게 온 것·중복은 조용히 버린다.
- 검사: 패킷 전체를 확인한 뒤에만 상태를 바꾼다. 파싱 실패, 빈/중복 `player_id`, `BattleStart` 명단 밖 id, `position` 없음, NaN/무한대 좌표는 경고 후 통째로 버리고 tick 기준도 그대로 둔다.
- 초기화: `BeginSession`·`BattleStart`·연결 끊김·`BattleEnd`·`Close`·정적 초기화 때 tick 기준과 `LatestSnapshot`을 비운다. 입장한 뒤 끊기면 재접속하지 않고 바로 닫는다.
- 한계: 순환 비교 특성상 직전보다 2^31 이상 앞선 정상 형식 tick은 과거로 본다. 정지(0) 입력도 비신뢰 채널이라 도착이 보장되지 않는다. 연결이 끊기면 서버가 해당 플레이어를 바로 이탈 처리한다.

## 맵 확인 실패 시 닫기 (2026-12-14)

- `BattleStart` 파싱 실패, `map_data` 없음·512KB 초과, `map_sha256` 길이 틀림·불일치, `MapDefinition` 파싱 실패, 빈 `map_id`이면 거절한다.
- 맵 내용도 검사한다 (`N3.Shared.Content.MapCheck`, 2026-12-14). 메인 서버 `src/content/mapCheck.ts`의 오류 규칙(인원 2명·`startPolicy.requiredPlayers` 1~2명, 웨이브 번호·수량·검증 합계, 좌표 단위, 시작 위치 역할·앵커 중복, 압박 스폰 앵커)과 같은 기준이며, 전투 서버 `BattleSetupCheck`도 같은 함수를 쓴다. 위치·영역처럼 타입이 정해지지 않은 항목(메인 서버 경고)은 검사하지 않는다. 규칙을 바꾸면 양쪽을 함께 바꾼다.
- 실제 서버로 이 경로를 확인하려면 스모크를 한쪽 `-n3SmokeBadMap`, 다른 쪽 `-n3SmokeExpectLoadFail`로 실행한다 (`ClientSmokeRun`, 메뉴 N3 > 빌드 > 자동 테스트용 클라이언트로 만든 빌드에서만 동작). 둘 다 전투 없이 `BattleEnd("맵 로드 실패: ...")`로 닫히면 성공.
- 거절 시 `BattleStarted` 없음, `IsBattleActive=false`, `LatestBattleStart`·`LatestMap`·`LatestSnapshot`을 비우고 `ReportReady(false, 사유)`로 서버에 알린다. 서버가 `BattleEnd{reason}`으로 방을 닫으면 기존 종료 경로(`Close` → 콜백 밖 `StopClient` → `Destroy` → `Closed`)로 닫히고, 3초 안에 오지 않으면 스스로 같은 경로로 닫는다. 패킷 콜백 안에서 직접 `StopClient`하지 않는다.
- 정상 `BattleStart`를 받은 뒤에 온 잘못된 `BattleStart`도 똑같이 거절한다. 이전 세션 매니저 콜백은 무시한다.
- 씬 로드 순서(SceneFlow)는 이번 범위가 아니며 바꾸지 않았다.

## 맵·씬 준비 결과 알림 (BattleReady, 2026-12-14)

- `SceneFlow`가 `BattleStart`를 받으면 맵에 맞는 전투 씬과 `BattleWorld`를 준비한다. 실패하면 5초 동안 1초 간격으로 다시 시도한다.
- 결과는 `BattleClient.ReportReady(ok, reason)`로 서버에 보낸다 (신뢰 채널). 서버는 두 사람 모두 ok여야 전투(이동 계산·스냅샷)를 시작한다.
- 실패면 서버가 "맵 로드 실패" 로그를 남기고 `BattleEnd{reason}`으로 방을 닫는다 → `Closed` → 로비. 결과 보고(전적)는 없다.

## 서버 tick과 입력 seq (2026-12-14)

- 서버는 방마다 `BattleNetwork.SimulationHz`(30, 기술 초기값) 고정 스텝으로 계산한다. 실제 경과 시간을 스텝 단위(double, `deltaTime × SimulationHz`)로 쌓아 1이 찰 때마다 한 번 계산하고 그때만 tick이 1 오른다 (정확히 1초 = 30스텝). 이동량만 float 스텝 시간으로 계산한다. 0·음수·NaN·무한대 `deltaTime`은 무시한다. 스냅샷 생성은 tick을 올리지 않는다.
- 스냅샷 전송은 그대로 초당 20회라 받은 tick이 1~2씩 건너뛸 수 있다. 클라이언트 순환 비교는 그대로 맞다.
- 따라잡기 상한은 따로 두지 않았다. 한 프레임 `deltaTime`은 Unity `Time.maximumDeltaTime`(기본 1/3초)로 잘리므로 그보다 긴 멈춤 시간은 계산되지 않고 버려진다.
- 고정 스텝은 프레임 나눔에 따른 이동량 차이를 없앨 뿐, 결정적 재현(리플레이)을 보장하지 않는다.
- `PlayerInput.seq` (optional uint32): `BattleClient`가 세션마다 0부터 붙이고 실제로 보낸 뒤에만 1 올린다 (uint32 순환). 호출자(`BattleWorld` 등)가 여럿이어도 같은 순번을 쓴다. 보내지 않은 호출(잘못된 값·비전투·미연결)은 순번을 쓰지 않는다. `BeginSession`·정적 초기화 때 0.
- 서버는 연결마다 마지막으로 받은 seq보다 새로운 것만(순환 비교) 쓴다. 값 검사(유한값)를 통과한 입력만 seq를 기록하므로 잘못된 입력의 높은 seq가 이후 정상 입력을 막지 못한다. 끊긴 연결의 입력은 연결 매핑이 없어 계속 버린다.
- 예전 클라이언트 호환: seq 없는 입력은 그 연결에서 seq 있는 입력을 받기 전까지만 받는다. 한 번 seq를 받은 뒤의 seq 없는 입력은 버린다. 첫 seq 0과 순환 후 0도 받는다. 직전보다 2^31 이상 앞선 seq는 과거로 본다.
- 기존 서버 규칙(6m/s, 64바이트·초당 40개 제한, 길이 1 제한, 방 분리)은 그대로다.
- 검증(2026-12-14): Unity 6000.3.30f1 컴파일 오류0. 실제 메서드 회귀277개 통과/실패0: 맵 거절·비동기 종료149, 서버 Tick·입력 순서101, 실제 SendInput 배치 바이트·순번27. 정확한1초의 여러 프레임 분할·부분 스텝·비유한 시간·tick/seq 순환·중복/역순·재접속·legacy 전환·유한값/크기/빈도 제한을 확인했다. Protobuf 코덱은 독립 Node 테스트4개 통과/실패0.
- 이번 검증은 격리 검사다. Play에서 실제 Close→Destroy→Closed를 확인했지만 매니저는 Offline이어서 활성 소켓의 StopClient·실제 KCP 왕복·2클라이언트 통합 검증은 하지 않았다. 테스트 객체·구독을 정리하고 원래 Stage4 편집 씬(clean), 네트워크 비활성, runInBackground=false로 복구했다.

`BattleWorld` (표시·입력, 2026-12-17 전투 전체):

- 그리기·입력·HUD·VFX는 LAN 전투 화면 `LanWorld`를 그대로 쓴다. `BattleWorld`는 서버 `BattleSnapshot`·`BattleEvents`를 `LanSnapshot`·`LanEvents`로, `LanWorld` 입력을 `PlayerInput`으로 바꾼다.
- HUD는 `Assets/Resources/UI/BattleHud.prefab`(기준 1710x920, 코드가 `Panels.LoadPrefab`으로 불러 만듦)이고 `BattleHud`가 이름으로 찾아 값을 넣는다. 그림은 `Assets/4.Sprite/UI/Ingame/Parts`(같은 `Ingame` 폴더의 검은 배경 시트에서 부품별로 잘라 투명하게 만든 것. 시트가 바뀌면 다시 잘라야 함. `Weapon_Machete.png`만 따로 그린 단색 그림)이고 체력 장식·`KILLS`·`RELOAD` 글자만 `Assets/4.Sprite/GRAFTWAKE_HUD_Parts`, 숫자 폰트는 `Assets/9.Font/GRAFTWAKE_Numbers_Font`. 킬 숫자 둘레의 붉은 고리(`KillWave`, 이미지 없이 메시로 그림. 뒤의 금속 눈금은 늘 보이는 `Kills_Ring_Track`)는 마지막 처치 뒤 콤보가 끊길 때까지 남은 시간(맵 JSON `music.combo.inactivityTimeoutSeconds`)이다. 광폭화 바는 내 게이지(`PlayerState.rage`)다. 둘 다 서 있으면 거리 단계(플레이어 수치 `teamDistance.tiers[].rageChangePerSecond`)로, 한 명이 쓰러져 있으면 맵 JSON `downedPolicy.rage.increasePerRealSecond`로 변하고, 소생된 사람은 `reviveRageResetTo`가 된다. 공격력·공격 속도 보너스는 게이지 단계(플레이어 수치 `rage`)의 값에 거리 단계의 `rageBonusApplicationFraction`을 곱한 만큼이고, 공격력은 맞는 순간의 게이지로 정한다. 게이지가 `maxGauge`까지 차면 그 사람은 소생 시간 없이 사망하고 전투는 "광폭화 한계"로 실패한다. 가득 차면 죽으므로 웨이브·기믹 중이 아닐 때는 거리로 오르지 않는다.
- 타이밍 재장전: 재장전 중 왼쪽 클릭이 성공 구간(재장전 시간의 50~65%, `Shared/Content/ActiveReload.cs`) 안이면 바로 끝난다. 재장전 한 번에 한 번만 시도하고, 놓치면 원래 시간에 끝난다. 판정은 서버가 하고, HUD 아래 가운데 `Reload` 게이지(`ReloadGauge`)는 받은 재장전 상태와 왕복 지연으로 맞춘 `ReloadTimer`를 보여 준다.
- player_id는 `BattleStart` 명단 순서대로 1, 2 번호로 바꾼다. 내 번호는 `PlayerSession.PlayerId`의 순서.
- 조작은 LAN과 같다: WASD, 마우스 조준, 왼쪽 클릭, R, 왼쪽 Shift, Q, 1~3, E. 입력은 초당 30회 + 누른 순간, 포커스가 없으면 0 입력.
- 씬의 테스트 큐브는 카메라 기준점으로만 남고(움직임·충돌 끔) 내 캐릭터 위치를 따라간다.
- 판정은 하지 않는다. 성공·실패 화면은 서버가 3초 보여 준 뒤 `BattleEnd`로 로비로 돌아간다.
- 기본 경로: 로그인 → 로비 → 메인 서버 방 → `BattleClient`(전투 서버 7777). LAN 방(7778)은 실행 인자 `-lan` 또는 에디터 메뉴 N3 > 에디터 접속 > LAN 방을 고른 때만 쓴다 (`LanRooms.Enabled`, cloud 빌드는 항상 서버).

## 동기화 실패 팝업 (`BattleSyncPopup`)

| 상황 | 기준 | 버튼 |
| --- | --- | --- |
| 다시 시도하는 중 | `BattleClient.SyncLostSeconds >= 2` | 나가기 → `Disconnect()` → 로비 |
| 실패로 종료 | `Closed` 때 `ClosedByFailure` (10초 만료, 입장 거절, 사유가 있는 `BattleEnd`, 접속 시작 실패 등) | 확인 |

동기화 기준은 메인 서버의 전투 생존 신호와 같다: **2초 간격으로 다시 시도하고, 마지막 성공 뒤 10초가 지나면 실패로 닫는다** (`SyncRetrySeconds`, `SyncExpireSeconds`).

- 입장 전에는 입장 승인, 전투 중에는 받아들인 스냅샷이 성공이다. 상대의 입장·씬 준비를 기다리는 동안은 시간을 세지 않는다.
- 입장 전 접속에 실패하면 2초마다 다시 시도한다. 입장권 요청이 연결 실패·5xx인 경우도 다시 시도한다. 입장 거절은 바로 닫는다.
- 연결은 살아 있는데 스냅샷만 없으면 다시 요청할 메시지가 계약에 없으므로 10초까지 기다린 뒤 닫는다.
- 재접속은 없다 (2026-12-28). 입장한 뒤 끊기면 클라이언트는 바로 로비로, 서버는 바로 이탈 처리한다. 전투 시작 전이면 방을 닫고, 전투 중이면 남은 사람은 계속한다.
- 앱이 멈춰 있던 시간은 최대 1초만 센다.
- 첫 번째 창은 복구되면 저절로 닫힌다. 두 번째는 로비로 돌아온 뒤에도 확인을 누를 때까지 남는다.
- 정상 종료(사유 없는 `BattleEnd`)와 직접 종료에는 뜨지 않는다.
- 첫 스냅샷 전에는 상대의 씬 준비를 기다리는 중일 수 있어 끊김으로 보지 않는다. 이 구간은 서버의 준비 제한 시간(30초)이 처리한다.
- 문구는 `Content/n3.v1.TextTable/ko.json`의 `battle.sync_*`. 화면은 코드로 만든 임시 모양이며, 전투 씬에 EventSystem이 없으면 팝업이 떠 있는 동안만 만든다.

## 종료 순서

```text
Disconnect / 서버 전투 종료 / 입장 실패
  → 세션 소유권·접속 재시도 예약 해제
  → IsClosing=true (IsActive=true 유지)
  → Mirror 콜백 밖에서 StopClient → Offline 확인
  → 기존 매니저 GameObject Destroy → 실제 파괴 확인
  → IsClosing=false, IsActive=false
  → Closed(reason)
```

`Closed`는 비동기 알림이다. `Disconnect()` 직후 `Connect()`를 호출하면 종료 중 예외가 발생한다. 새 접속은 `Closed` 이후에 시작한다. 정리가 실패하면 오류를 남기고 새 접속을 차단한다. 종료 대기 5초 초과 시 로그를 남기고 Mirror 클라이언트 Shutdown을 요청한다.

첫 접속에 실패하면 2초마다 다시 시도하고 10초 안에 성공하지 못하면 종료한다. 대기 중 직접 종료하거나 소유 세션이 바뀌면 이전 재시도는 실행하지 않는다. 구독자는 자신의 수명주기에 맞춰 이벤트를 해제한다.

## 로컬 검증

서버 전용 1개·클라이언트 전용 2개의 독립 Unity 프로세스로 실제 KCP·Protobuf 입장/시작/종료, 강제 끊김 후 재접속(지금은 없는 기능), `Closed` 안 새 접속, 새 세션 직접 종료를 확인했다. 세 프로세스 모두 결과 통과·종료 코드 0. 서버에 클라이언트 실행 없음, 클라이언트에 서버 실행 없음. Host 검증이 아니다.

테스트 서버는 기존 계약에 정해진 응답을 보내는 검증용 대역이다. 실제 서버의 인증·방 설정·DB·전투 판정 결과까지 검증한 것은 아니다. 실제 서버 주소가 제공되면 동일 클라이언트로 별도 연동 확인한다.

이동은 2026-12-09, 공격·몬스터·웨이브·문 기믹은 2026-12-17에 서버 권한 방식으로 추가했다 (`PlayerInput` → 서버 판정 → `BattleSnapshot`·`BattleEvents`, `BattleWorld`가 표시·입력 전송, 설계 5.5). 격벽 교대 등 맵 변형은 아직 계약이 없다. `BattleConnectTester`는 접속·참가자·맵 수신 여부·승자를 보여주는 에디터 전용 확인 UI다. 빌드에서는 로비의 방으로만 전투에 들어간다.

## 2026-12-10 수신 코어 검증

Unity 6000.3.30f1 컴파일 오류 0, 실제 컴파일된 메서드의 격리 검사 58개 통과·실패 0: 수신/뷰 37개, 입력 검증·정규화 21개. 사본 격리·역순/중복/순환 tick·잘못된 좌표/참가자·잘못된 높은 tick 이후 정상 수신·구독/재구독·표시 제거·자원 정리·큰 입력값 정규화를 확인했다. 정적 필드 19개와 기존 열린 씬·미저장 상태를 복원했다.

이번 코드의 실제 서버 왕복·비동기 종료/재접속·실제 입력 전송/프레임 보간은 재검증하지 않았다(격리 검사에서 2개 그룹 제외). 앞선 로컬 검증 기록과 구분한다.