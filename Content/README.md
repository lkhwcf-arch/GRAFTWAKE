# 콘텐츠 데이터 (JSON 작업 폴더)

기획 작업자는 먼저 [클라이언트·맵·플레이어·몬스터 데이터 안내서](CLIENT_DESIGNER_GUIDE.md)를 확인해 주세요. 화면 흐름과 JSON 작성 기준, 맵 구현 데이터, 플레이어/몬스터 스탯 및 행동 데이터 전달 양식을 정리했습니다. 맵 JSON 검사 규칙과 기믹 틀·기믹 테스트 창은 [맵 JSON 검사와 기믹 테스트 가이드](PLANNER_MAP_GIMMICK_GUIDE.md)에 있습니다.

N3의 데이터 기반은 Protobuf이고, 콘텐츠 작업은 이 폴더의 JSON으로 합니다.
빌드할 때 Protobuf 바이너리로 변환되어 들어가고, 이 폴더의 JSON은 빌드에 그대로 들어가지 않습니다.

## 규칙

```text
Content/
└─ <메시지 전체 이름>/          예: n3.v1.MapInfo
   └─ <이름>.json               예: forest.json
```

- 폴더 이름은 `.proto`에 정의된 메시지의 전체 이름(패키지 포함)입니다. 메시지 정의 원본은 `../N3_Server/proto/`입니다.
- 파일 하나가 메시지 하나입니다. 내용은 Protobuf 표준 JSON 형식입니다.
  - 필드 이름은 lowerCamelCase (`room_id` → `roomId`), enum은 이름 문자열 (`"ROOM_STATE_STARTED"`), int64는 문자열.
- `.proto`에 없는 필드나 형식이 틀린 값이 있으면 빌드가 실패합니다. 오류 메시지에 파일 이름이 나옵니다.

## 확인 방법

- Unity 메뉴 **N3 > 콘텐츠 > JSON 검사**: 빌드 없이 모든 JSON을 검사합니다.
- 에디터 플레이 중에는 JSON을 바로 읽으므로 수정 내용이 다음 로드부터 반영됩니다.
- 코드에서 읽기: `ContentStore.Load<MapInfo>("forest")`

## 폴더 목록

| 폴더 | 내용 |
| --- | --- |
| `n3.v1.NetworkProfile/` | 클라이언트 접속 설정 (local, team, cloud) |
| `n3.v1.BuildScenes/` | 빌드에 넣을 씬 목록 (client, server). 에디터 Scene List 대신 빌드 스크립트가 이 목록을 씀. 첫 번째가 시작 씬 |
| `n3.v1.TextTable/` | 클라이언트 화면 문구표. 파일 이름이 언어 (`ko.json`). 코드는 키로만 찾으므로 문구 수정은 이 JSON만 고침 |
