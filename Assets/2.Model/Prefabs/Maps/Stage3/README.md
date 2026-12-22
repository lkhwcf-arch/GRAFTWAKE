# Stage3 신경 절단실 — 모듈 프리팹·애니메이션 검수

검수일: 2026-12-09 KST. 원본 기준: `bd48294`.

## 열기

- 플레이 씬은 `Assets/1.Scene/Stage3_Neural_Severance.unity`이며 원본 검수 씬은 `Assets/1.Scene/Review/Stage3_Neural_Severance_Preview.unity`에 보관한다.
- 전체 프리팹: `GW_Stage3_NeuralSeverance_Visual.prefab`
- 원본: `Assets/2.Model/Stage3_Neural_Severance/`

검수 씬을 단독으로 열고 Play. 기존 `SeverancePreview`가 12초 주기로 원본 클립을 샘플링한다. 다른 스테이지를 같은 원점에 동시에 열면 겹친다. 기존 씬의 미저장 변경을 먼저 보존한다.

## 구조

| 그룹 | 모듈 | 수 |
| --- | --- | ---: |
| `GW_Stage3_StaticGeometry` | Approach, Arena, Elevator_Shaft, Gate_Structure, Infrastructure, Outer_Works, Severance_Machine | 7 |
| `GW_Stage3_MovingGeometry` | Motion_Traction_Decks, Motion_Elevator | 2 |
| `GW_Stage3_AnimatedGeometry` | Motion_Boss_Gate, Motion_Guillotine, Motion_Lower_Shutters, Motion_Neural_Core | 4 |

전체 1 + 그룹 3 + `Modules/GW_S3_*.prefab` 13 = **17개**. 이동 그룹 2개도 애니메이션 대상이다.

모듈별 중첩 FBX 13개, 그룹별 중첩 프리팹 3개를 유지한다. 원본 회전 `(0,180,0)`, 메시·재질·텍스처 바인딩 유지. 원본 대비 렌더러 **683개**, 월드 행렬·전체 경계 차이 **0**. 누락 메시·재질·스크립트 0건.

## 애니메이션

6개 원본 Legacy 클립: 각 **8.958333초, 24 FPS**. `Animation.enabled=false`는 원본 의도다. 검수 씬의 `SeverancePreview.modules[6]`가 새 중첩 FBX를, `motions[6]`가 원본 클립을 명시적으로 참조한다. 재사용 전체 프리팹에는 자동 미리보기 드라이버를 넣지 않았다.

| 대상 | 검사 시각 | 대표 부품 월드 이동량 |
| --- | ---: | ---: |
| Traction Decks | 110/24초 | 6.200 U |
| Guillotine | 126/24초 | 5.052 U |
| Neural Core | 153/24초 | 0.976 U |
| Boss Gate | 153/24초 | 2.821 U |
| Elevator | 209/24초 | 4.999 U |
| Lower Shutters | 209/24초 | 2.560 U |

Play에서 실제 Update 진행을 관찰했다. 별도로 원본 드라이버의 `Sample`을 0초·중간·끝 시각에 호출해 두 번 비교했다. 116개 곡선 바인딩, 대상 Transform 36개 검사. 두 번 재생 간 자세 차이 **0**, 0초 복귀 위치·회전·크기 차이 **0**. 시작·변형 끝 렌더 화면도 확인했다.

## 범위

원본 씬·프리팹·FBX·재질·런타임 코드를 유지하고 새 검수 씬·프리팹 연결을 추가했다. 시각 배치와 제공 애니메이션의 로컬 검수 결과다. 전투용 충돌·스폰·웨이브 조건·서버 권위 변형 시점은 별도 계약과 연결 작업이 필요하다. `BattleStart` 수신만으로 이 미리보기를 자동 실행하지 않는다.
