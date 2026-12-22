# Stage4 Extraction Field — 모듈 프리팹

기준: 2026-12-10, GRAFTWAKE `9568d38`.

## 열기

- 플레이 씬은 `Assets/1.Scene/Stage4_Extraction_Field.unity`이며 원본 검수 씬은 `Assets/1.Scene/Review/Stage4_Extraction_Field_Preview.unity`에 보관한다.
- 전체 프리팹: `GW_Stage4_ExtractionField_Visual.prefab`
- 원본: `Assets/2.Model/Stage4_Extraction_Field/Stage4_Extraction_Field.prefab`

기존 씬의 미저장 변경을 보존한 뒤 검수 씬을 단독으로 연다. 원본 씬의 카메라·조명·환경은 유지하고 맵 루트만 새 전체 프리팹으로 교체했다.

## 구성

| 그룹 | 모듈 수 | 내용 |
| --- | ---: | --- |
| `GW_Stage4_StaticGeometry` | 30 | 아레나·고정 다리·지지대·구속 기둥·하부 장식·외곽 벽 |
| `GW_Stage4_MovingGeometry` | 3 | 이동 승강기 플랫폼·윈치 드럼 2개 |

`Modules/GW_S4_*.prefab` 33개 + 그룹 2개 + 전체 1개 = **36개**. 모듈 외부 루트는 원점·회전 0·배율 1, 내부 원본 자식의 이름·배치·중첩 FBX 참조는 유지한다. 원본 20개 FBX·재질·텍스처·씬은 수정하지 않았다.

## 검증

- 실제 Unity 에디터에서 프리팹 생성·저장·로드, 새 씬 인스턴스 대조 통과.
- 렌더러 33개: 원본과 메시·재질·활성 상태·FBX 참조 일치. 월드 행렬 최대 차이 **0**.
- 누락 메시·재질·스크립트 **0**. 재질 19개는 현재 URP/Lit 사용.
- 원본 프리팹·원본 씬 파일의 SHA256 동일. 기존 열린 씬·활성 씬·미저장 상태 보존.

## 애니메이션·연동 범위

공급된 20개 FBX의 비미리보기 애니메이션 클립은 **0개**다. `MovingGeometry`는 대상 분류이며 자동 움직임을 뜻하지 않는다. 원본 클립·이동 방향/거리/시간·서버 상태 계약이 확정되면 해당 모듈에 명시적으로 연결한다.

보스 패턴·충돌·스폰·웨이브·게이트 조건·서버 맵 전환·실제 Mirror 동기화는 이 시각 프리팹 작업의 완료 범위에 포함하지 않는다. 빌드 씬 목록·네트워크 계약은 변경하지 않았다.