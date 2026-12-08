# Stage1 Casting Cathedral — 배치·분할·프리팹 1차

작업일: 2026-12-08 KST. 원본 기준: GRAFTWAKE `7db75d1`.

## 열기

- 씬: `Assets/1.Scene/Stage1_Casting_Cathedral.unity`
- 전체 맵: `GW_Stage1_CastingCathedral_Visual.prefab`
- 원본: `Assets/2.Model/Stage1_Casting_Cathedral_Modular/`
- 기존 `SampleScene`·원본 FBX·TSV·텍스처·게임 코드 보존. 로컬 테스트 코드는 `Client/Testing`에 추가.

## 구성

| 구분 | 프리팹 | 배치 수 |
| --- | --- | --- |
| 고정 | `GW_Stage1_StaticGeometry.prefab` | 55 |
| 이동 대상 | `GW_Stage1_MovingGeometry.prefab` | 4 |
| 원본 애니메이션 대상 | `GW_Stage1_AnimatedGeometry.prefab` | 3 |

- `Modules/`: 원본 FBX 32종을 각각 재사용 프리팹으로 래핑. FBX 참조 유지.
- 전체 1 + 그룹 3 + 모듈 32 = 프리팹 36개. 62개 배치, MeshRenderer 309개.
- `S1A_001`~`S1A_062`: 원본 배치 식별자 유지. 몬스터 스폰 앵커로 지정한 것이 아님.
- 그룹 프리팹은 Unity 좌표계로 독립 배치 가능. 모듈 프리팹은 기본 FBX 축을 유지하며, 배치별 보정 회전은 바깥 S1A 앵커와 인스턴스에 보관.
- 고정/이동/애니메이션 구분은 원본 `Stage1_Layout.tsv`의 Type 기준. Static 플래그·베이크 적용을 의미하지 않음.

## 애니메이션 연결

`Animations/`에 컨트롤러 3개. 기본 상태 `Rest`는 모션 없음. `Transform`에 원본 클립 연결. 자동 전환·서버 호출 코드 없음.

| 배치 ID | 대상 | 원본 클립 길이 |
| --- | --- | --- |
| `S1A_013` | 왼쪽 게이트 | 약 1.333초 |
| `S1A_014` | 오른쪽 게이트 | 약 1.333초 |
| `S1A_020` | 상승 석판 | 약 3.542초 |

이동 대상 `S1A_005`, `S1A_006`, `S1A_011`, `S1A_012`에는 원본 애니메이션 클립 없음. 이동 규칙·전환 시점은 후속 작업.

## 검증·현재 한계

- 각 변환 단계에서 원본 앵커 좌표·회전 및 전체 렌더 bounds 유지 검사. 오차 0.0001 이내.
- 저장 후 씬 재로딩: 62개 모듈 프리팹 연결, 그룹 참조 3개, 애니메이터 3개 유지.
- 누락 Mesh·Material·Script 및 깨진 Prefab 0. 애니메이션 커브 대상 경로 누락 0.
- 자료에 지정된 텍스처 69개·모듈 32개 파일 존재 확인. 재질은 원본 참조 유지.
- 확인용 쿼터뷰 카메라 설정. 게임플레이 카메라 사양 확정은 아님.
- 배치된 메시의 삼각형 합계 **30,278,815**. 최적화 전 시각 검토 단계. LOD·메시 단순화·실제 성능 검증 필요.
- 맵 시각 프리팹 Collider 0. NavMesh·서버 충돌용 자산 분리·웨이브·문 조건·스폰/함정/버튼 위치·네트워크 연결 미구현.
- 애니메이션은 클립 참조·바인딩 경로만 검증. 서버 상태 전환·Play 모드 전투·분리 빌드 검증 없음.

## 후속 작업

- 전투/맵 상태 계약, 문·석판 전환 조건, 이동 대상 동작, 충돌·웨이브·스폰 연결 코드 구현.
- 확정된 조건·앵커 위치에 따라 기존 컴포넌트/참조 연결, 프리팹·씬 배치 및 실행 검증.
- 이 프리팹은 시각 배치 자산. 별도 서버 프로젝트나 서버 권한 전투 구현을 대체하지 않음.
- `Tools/Casting Cathedral/Assemble Stage 1`은 원본 배치를 새로 생성하는 도구. 기존 작업 결과 편집은 위 씬·프리팹에서 진행.

## 플레이어 크기·쿼터뷰 테스트

- 씬 전용 그룹 `GW_Test_PlayerSizeCubes`: 중앙 아레나 바닥 위 임시 Cube 4종. 맵 프리팹에는 포함하지 않음.
- 초록 S: 0.6 × 1.5 × 0.6 U / 파랑 M: 0.7 × 1.8 × 0.7 U / 노랑 L: 0.8 × 2.1 × 0.8 U / 빨강 XL: 1.0 × 2.4 × 1.0 U. 순서: 가로 × 높이 × 깊이.
- 바닥 접점 확인 후 배치. 녹색 S에 `N3.Client.Testing.TestCubeWasdMover` 연결. 기존 `Assets/10.Input/InputSystem_Actions.inputactions`의 `Player/Move` 사용.
- `GW_Test_QuarterViewCameras`: 01 표준 직교(35.264°, Size 11), 02 근접 직교(45°, Size 7.5), 03 높은 광역 직교(55°, Size 16), 04 원근(35.264°, FOV 45°).
- 현재 4번 카메라: 사용자가 조정한 pitch 약 52.992°, yaw 225°, FOV 45° 유지. Position Constraint로 녹색 큐브 위치 추적. 몸체 중심 viewport (0.5, 0.5) 정렬 확인.
- 현재 녹색 큐브만 활성화, 나머지 크기 비교용 큐브 3개 비활성화. 카메라는 하나만 켜서 비교. 기존 Main Camera 오브젝트의 AudioListener 유지.
- 예시 카메라에 AudioListener 추가 없음. 자동 카메라 전환 코드 없음.
- 씬 저장·재로딩 및 누락 참조 검사 통과.

## New Input 로컬 이동 테스트

- 소스: `Assets/3.Script/Client/Testing/TestCubeWasdMover.cs`. 기존 N3.Client 어셈블리 범위. 서버 코드 변경 없음.
- Play → Game 창 클릭 → WASD. 카메라 기준 XZ 이동, 기본 6 U/s, 대각 입력 정규화, Y 유지.
- 입력 Asset은 실행 중 별도 복제·해제. 원본 입력 Asset 수정 없음.
- 임시 로컬 시각 테스트. 서버 이동·충돌·중력·맵 경계 처리는 포함하지 않음.
- 컴파일·참조 연결·화면 중앙 정렬 검사 통과. 자동 키 입력 검증은 창 포커스와 Play 전환 영향으로 확정하지 않음.
