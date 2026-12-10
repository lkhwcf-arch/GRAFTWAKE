# 클라이언트 Mirror 연결·수명주기

기준: 2026-12-09, 기존 전투 서버 설계 문서와 현재 Protobuf 계약.

## 호출과 소유권

로비에서 메인 서버의 방 시작 상태를 확인한 뒤 `BattleClient.Connect(roomId, playerId)` 호출. 주소는 `NetworkProfiles.LoadActive()`에서 읽는다. 이 클래스는 클라이언트 접속과 서버 메시지 수신만 담당한다.

| 계약 | 클라이언트 처리 |
| --- | --- |
| `JoinBattleRequest` | 인증 콜백에서 메인 서버 `rooms/battle-ticket`으로 새 입장권을 받아 `ticket` 전송 (접속·재접속마다, 설계 5.1) |
| `JoinBattleResponse` | 승인 시 Mirror 인증 완료, `JoinResult` 알림 |
| `BattleStart` | `LatestBattleStart` 사본 보관, `IsBattleActive=true`, `BattleStarted` 알림 |
| `BattleEnd` | `LatestBattleEnd` 사본 보관, 활성 상태 해제, `BattleEnded` 후 연결 정리 |

수신 최신 상태 속성은 매번 사본을 반환한다. 소비자가 이벤트 데이터나 반환값을 변경해도 저장 상태를 바꾸지 않는다. 빈 ID·잘못된 입장 응답·정의되지 않은 입장 결과는 거절한다. 파싱 불가능한 시작·종료 메시지는 경고 후 무시한다.

핸들러 등록·해제와 지연 재접속은 자신이 속한 매니저를 확인한다. 이전 세션 콜백으로 새 세션의 핸들러·상태를 덮어쓰지 않는다.

## 종료 순서

```text
Disconnect / 서버 전투 종료 / 입장 실패
  → 세션 소유권·재접속 예약 해제
  → IsClosing=true (IsActive=true 유지)
  → Mirror 콜백 밖에서 StopClient → Offline 확인
  → 기존 매니저 GameObject Destroy → 실제 파괴 확인
  → IsClosing=false, IsActive=false
  → Closed(reason)
```

`Closed`는 비동기 알림이다. `Disconnect()` 직후 `Connect()`를 호출하면 종료 중 예외가 발생한다. 새 접속은 `Closed` 이후에 시작한다. 정리가 실패하면 오류를 남기고 새 접속을 차단한다. 종료 대기 5초 초과 시 로그를 남기고 Mirror 클라이언트 Shutdown을 요청한다.

입장 완료 후 끊기면 1초 뒤 재접속하며 누적 최대 3회 시도한다. 입장 전 실패는 바로 종료한다. 대기 중 직접 종료하거나 소유 세션이 바뀌면 이전 재접속은 실행하지 않는다. 구독자는 자신의 수명주기에 맞춰 이벤트를 해제한다.

## 로컬 검증

서버 전용 1개·클라이언트 전용 2개의 독립 Unity 프로세스로 실제 KCP·Protobuf 입장/시작/종료, 강제 끊김 후 재접속, `Closed` 안 새 접속, 새 세션 직접 종료를 확인했다. 세 프로세스 모두 결과 통과·종료 코드 0. 서버에 클라이언트 실행 없음, 클라이언트에 서버 실행 없음. Host 검증이 아니다.

테스트 서버는 기존 계약에 정해진 응답을 보내는 검증용 대역이다. 실제 서버의 인증·방 설정·DB·전투 판정 결과까지 검증한 것은 아니다. 실제 서버 주소가 제공되면 동일 클라이언트로 별도 연동 확인한다.

이동은 2026-12-09에 서버 권한 방식으로 추가했다 (`PlayerInput` → 서버 계산 → `BattleSnapshot`, `BattleWorld`가 표시·입력 전송, 설계 5.5). 공격·맵 변형 단계는 아직 계약이 없다. 서버 상태와 연결할 해당 패킷·필드가 확정되기 전에는 임의 메시지나 애니메이션 자동 시작 규칙을 추가하지 않는다. `BattleConnectTester`는 접속·참가자·맵 수신 여부·승자를 보여주는 임시 확인 UI다.
