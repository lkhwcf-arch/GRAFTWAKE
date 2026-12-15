# 기획자 가이드: 맵 JSON 검사와 기믹 테스트

> 기준: 2026-12-14

1-1 맵 JSON은 메인 서버, 전투 서버, 게임 클라이언트 세 곳에서 같은 규칙으로 검사합니다. 규칙에 어긋나면 서버가 켜지지 않거나 전투가 시작되지 않습니다.

- 기획 원본대로 `startPolicy.requiredPlayers`를 1로 반영했습니다. 방 시작은 생존자 1명, 씬 전환만 2명입니다.
- 맵 기믹을 씬에 놓을 수 있는 틀(`Gimmick` 컴포넌트)이 생겼습니다. 실제 동작(버튼 누르기, 서버 판정)은 아직 없습니다.
- Unity 메뉴 **N3 > 기믹 테스트** 창에서 문·게이트·석판 애니메이션과 기믹 상태를 바로 확인할 수 있습니다.

맵 JSON 원본 위치: `N3_tsServer` 저장소 `content/n3.v1.MapDefinition/GRAFTWAKE_1-1_Runtime_DESIGN_PROPOSAL_v08.json`

## 1. 맵 JSON이 거절되는 경우

아래 값은 **오류**입니다. 하나라도 있으면 메인 서버가 켜지지 않고, 전투 서버와 클라이언트는 그 맵으로 전투를 시작하지 않습니다.

| 항목 | 오류가 되는 값 | 올바른 예 (1-1) |
| --- | --- | --- |
| `mapId` | 비어 있음, 다른 맵 파일과 같음 | `stage_01_01` |
| `guideReview.mapMetadata.mapId.value` | `mapId`와 다름 | `stage_01_01` |
| `playerCount` | min이 max보다 큼, 범위에 2명이 없음 | min 2, max 2 |
| `startPolicy.requiredPlayers` | 0, 또는 3 이상 | 1 |
| `spawnPolicy.waves[].waveNumber` | 1부터 차례대로가 아님 | 1, 2, 3 |
| `spawnPolicy.waves[].totalCount` | 0 | 60, 70, 70 |
| `validation.normalWaveTotals` | 웨이브 `totalCount`와 다름 | [60, 70, 70] |
| `validation.normalPlannedSpawnCount` | 웨이브 합계와 다름 | 200 |
| `worldUnitToMeters` | 0 이하 (비워 두는 것은 괜찮음) | null |
| `playerStartLocations` | 역할(A/B)이 겹치거나 비어 있음, 앵커 ID가 겹침 | A, B |
| `objectivePressure.spawnAnchorIds` | 빈 값, 겹치는 ID, 개수가 `spawnPointCount`와 다름 | 4개 / 4개 |

아직 정해지지 않은 값은 **경고**만 나오고 전투는 막지 않습니다. 씬 파일(`sceneFile`), 좌표 단위, 시작 위치 앵커와 좌표, 이동·충돌 영역, 웨이브 스폰 좌표, 임시 이름인 압박 스폰 앵커가 여기에 해당합니다. 값을 채우면 경고가 사라집니다.

JSON을 고친 뒤에는 개발자에게 `npm run content:check`(N3_tsServer) 실행을 요청하면 오류·경고 목록을 바로 볼 수 있습니다.

## 2. 시작 인원 (`requiredPlayers`)

| 항목 | 값 | 뜻 |
| --- | --- | --- |
| `startPolicy.requiredPlayers` | 1 | 방 시작 구역에 생존자 1명이 들어오면 첫 웨이브가 시작됨 |
| `transitionPolicy.sameScene.requiredPlayers` | 1 | 기믹 해결 뒤 같은 씬의 다음 방은 1명만 지나가도 됨 |
| `transitionPolicy.sceneChange.requiredPlayers` | 2 | 다른 씬으로 넘어가려면 두 사람이 같은 전환 앵커에 있어야 함 |

- 방 인원은 항상 2명입니다. 시작 인원은 1~2명만 쓸 수 있습니다.
- 시작 인원 규칙을 바꾸려면 개발자에게 알려 주세요. 메인 서버(`mapCheck.ts`)와 Unity(`MapCheck.cs`) 두 곳을 함께 고쳐야 합니다.

## 3. 기믹 틀: `Gimmick` 컴포넌트

기믹 하나는 씬 오브젝트 하나에 붙인 `Gimmick` 컴포넌트입니다. 상태는 세 가지입니다.

| 상태 | 뜻 | 연출 예 |
| --- | --- | --- |
| `Locked` (잠김) | 아직 조작할 수 없음. 일반 웨이브 진행 중 등 | 버튼 불 꺼짐 |
| `Active` (활성) | 조작할 수 있음. 목표 압박 단계 등 | 버튼 깜빡임 |
| `Solved` (해결) | 해결됨. 통로가 열림 | 출구 게이트 상승 |

붙이는 법:

1. 기믹이 될 오브젝트(버튼, 압력판, 엘리베이터 등)를 씬에서 선택합니다.
2. Inspector에서 **Add Component > Gimmick**을 추가합니다.
3. `Gimmick Id`에 씬 안에서 겹치지 않는 이름을 넣습니다. 예: `S1_1_1_DoorButton`. 나중에 서버 상태와 연결하는 키입니다.
4. `Kind`에 맵 JSON의 기믹 값을 그대로 넣습니다. 예: `door_interaction`.
5. `On Locked` / `On Active` / `On Solved` 칸에 상태별 연출을 연결합니다. 예: `On Solved`에 출구 게이트의 Animator를 끌어다 놓고 `Animator.Play`에 상태 이름 `Transform`을 넣습니다.

`Kind`에 쓰는 값은 맵 JSON에 있는 것과 같습니다.

| 구역 | `Kind` 값 (JSON `campaignRoute.nodes[].gimmick`) |
| --- | --- |
| 1-1 | `door_interaction` |
| 1-2 | `elevator_interaction` |
| B1-1 | `simultaneous_pressure_plates` |
| B1-2 | `elevator_power_supply` |
| B2-1, B2-2 | 미정 |
| B2-3 | `elevator_details_undecided` |

## 4. 기믹 테스트 창 사용법

Unity 메뉴 **N3 > 기믹 테스트**로 엽니다. 열린 씬의 Animator(문, 게이트, 상승 석판 등)가 `1-1 시작문 왼쪽 문짝`, `1-1→1-2 연결문 오른쪽 문짝`처럼 한글 이름으로, 구역 순으로 나옵니다. 창에서만 바꿔 보여 주는 이름이고 실제 오브젝트 이름은 그대로입니다. 이름에 마우스를 올리면 실제 경로가 보입니다. 위쪽 검색 칸에는 한글 이름, 오브젝트 이름, 컨트롤러 이름(예: `연결문`, `GW_S1_19`) 어느 것이든 넣을 수 있습니다. "비활성 숨김"(기본 켜짐)은 씬에서 꺼 둔 오브젝트를 목록에서 뺍니다.

| 모드 | 할 수 있는 것 | 주의 |
| --- | --- | --- |
| 편집 모드 (Play 전) | 체크한 Animator를 시각 슬라이더·재생·처음·끝 버튼으로 미리 보기. 여러 기믹을 같은 시각에 맞춰 봄 | 씬에 저장되지 않는 임시 자세. 다른 작업 전 **원래대로**를 누름 |
| Play 모드 | 상태 재생, 끝 자세, 기본 상태로. 씬에 `Gimmick`이 있으면 상태(잠김/진행 중/해결)를 바꿔 연출 확인. 1-1→1-2 연결문은 "해결"로 바꾸면 열림 | 이 PC에서만 바뀜. 서버·다른 플레이어와 동기화되지 않음 |

- 목록의 이름을 누르면 Hierarchy에서 그 오브젝트가 선택됩니다.
- 각 줄의 상태 칸에서 재생할 애니메이션 상태를 고릅니다. 처음에는 기본 정지 자세(Rest)가 아닌 첫 상태가 골라져 있습니다.

## 5. 아직 안 되는 것과 기획에서 정해 줄 것

아직 구현되지 않은 것:

- 플레이어가 버튼을 누르거나 압력판을 밟는 입력
- 서버의 기믹 해결 판정, 해결 시 통로 개방과 승리 판정 연결
- 두 플레이어 사이의 기믹 상태 동기화
- 1-1 경계벽 4개의 움직임. 원본 애니메이션 클립이 없고, 지금은 씬에서 꺼 둔 상태입니다.

기믹을 구현하려면 기믹마다 아래 값이 필요합니다.

| 정할 것 | 예시 질문 |
| --- | --- |
| 조작 방법 | 버튼을 한 번 누르나, 몇 초 동안 누르고 있어야 하나 |
| 필요한 인원 | 1명으로 되나, 두 사람이 동시에 해야 하나 (압력판: 동시로 인정하는 시간 차는 몇 초인가) |
| 활성 시점 | 마지막 일반 웨이브가 끝나는 순간인가, 다른 조건이 있나 |
| 실패·취소 | 누르다 공격받거나 쓰러지면 처음부터인가 |
| 상태별 연출 | 잠김·활성·해결 때 각각 어떤 애니메이션·소리·UI를 보여 주나 |
| 리소스 | `clearPolicy.gimmickResourceId`, 씬 파일(`sceneFile`), 기믹 오브젝트 위치 |

## 6. 관련 파일

| 내용 | 위치 |
| --- | --- |
| 맵 JSON 원본 | `N3_tsServer/content/n3.v1.MapDefinition/` |
| 맵 JSON 규칙 표 (개발용) | `N3_tsServer/content/README.md` |
| 맵 검사 (Unity) | [MapCheck.cs](../Assets/3.Script/Shared/Content/MapCheck.cs) |
| 기믹 틀 | [Gimmick.cs](../Assets/3.Script/Shared/Gimmicks/Gimmick.cs) |
| 기믹 테스트 창 | [GimmickTestWindow.cs](../Assets/3.Script/Editor/GimmickTestWindow.cs) |
| Stage1 배치·애니메이션 기록 | [Stage1 README](../Assets/2.Model/Prefabs/Maps/Stage1/README.md) |
| 클라이언트·맵 데이터 전달 양식 | [CLIENT_DESIGNER_GUIDE.md](CLIENT_DESIGNER_GUIDE.md) |
