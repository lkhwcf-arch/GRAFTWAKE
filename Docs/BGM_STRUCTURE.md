# 타이틀·로비 BGM 구조와 작업 내역

기준: 2026-12-16. 현재 구현을 설명하며, 실제 유니티 재생 검증은 아직 하지 않았습니다.

## 1. 전체 구조

```mermaid
flowchart TD
    Login[Login 씬] --> TitleBgm[씬 루트: TitleBgm]
    Login --> TitlePanels[타이틀 / 로그인 / 회원가입 패널]
    Lobby[Lobby 씬] --> LobbyBgm[씬 루트: LobbyBgm]
    Lobby --> LobbyPanels[로비 / 방 패널]
    TitleBgm --> TP[BgmPlaylist 인스턴스]
    LobbyBgm --> LP[BgmPlaylist 인스턴스]
    TP --> Order[BgmOrder.Next: 다음 곡 번호 계산]
    LP --> Order
    TP --> TS[실행 중 생성한 AudioSource]
    LP --> LS[실행 중 생성한 AudioSource]
    TS --> TitleClips[God Breaker → God in the Wire → 반복]
    LS --> LobbyClips[Click → Feed the Engine → 반복]
```

두 BGM 오브젝트는 각 씬에 독립적으로 존재합니다. 패널의 자식이 아니므로 패널을 켜고 꺼도 BGM 오브젝트는 유지됩니다. 위 도식은 두 씬의 구성을 비교한 것이며, 두 씬의 음악을 동시에 재생한다는 뜻이 아닙니다.

## 2. 씬별 동작

| 씬 | 추가한 루트 오브젝트 | 클립 순서 | 유지되는 구간 | 종료 시점 |
| --- | --- | --- | --- | --- |
| [Login](../Assets/1.Scene/Login.unity) | TitleBgm | Title_God Breaker → Title_God in the Wire → 반복 | 타이틀·로그인·회원가입 패널 사이 이동 | 다른 씬으로 전환하여 Login 씬이 해제될 때 |
| [Lobby](../Assets/1.Scene/Lobby.unity) | LobbyBgm | Lobby_Click → Lobby_Feed the Engine → 반복 | 로비 목록·방 만들기·방 입장·방 나가기·게임 시작 후 서버 응답 대기 | 전투 등 다른 씬으로 전환하여 Lobby 씬이 해제될 때 |

```mermaid
flowchart LR
    A[Login 진입: God Breaker부터] --> B[패널 전환: 재생 유지]
    B --> C[로그인 성공: Lobby 전환]
    C --> D[타이틀 BGM 종료 / Click부터 시작]
    D --> E[로비와 방 이동 / 서버 응답 대기: 재생 유지]
    E --> F[전투 씬 로드: 로비 BGM 종료]
    F --> G[Lobby 재진입: 새 오브젝트로 Click부터 시작]
```

기존 [SceneFlow](../Assets/3.Script/Client/Flow/SceneFlow.cs)의 단일 씬 로드 흐름을 이용합니다. 전투 씬과 서버 씬에는 이번 작업으로 BGM을 추가하지 않았습니다. 기존 화면 전환 코드도 수정하지 않았습니다.

## 3. 기능별 책임

### 재생 순서 계산

[BgmOrder](../Assets/3.Script/Client/Audio/BgmOrder.cs)는 유니티 오브젝트를 다루지 않고, 현재 곡 번호와 재생 가능 여부 목록으로 다음 번호만 계산합니다.

- 처음에는 현재 번호가 -1이므로 첫 번째 재생 가능한 곡을 선택합니다.
- 마지막 곡 다음에는 처음으로 돌아갑니다.
- 비어 있는 클립은 건너뜁니다.
- 목록이 없거나 재생 가능한 곡이 없으면 -1을 반환합니다.

### 재생 진행과 엔진 연결

[BgmPlaylist](../Assets/3.Script/Client/Audio/BgmPlaylist.cs)는 씬마다 생성되는 컴포넌트입니다.

| 시점 | 처리 |
| --- | --- |
| Awake | AudioSource 생성, 2D·볼륨 0.6 설정, 클립 누락 여부 기록 |
| Start | 첫 번째 재생 가능한 곡 재생 |
| Update | 앱 일시정지 여부와 시작 유예 시간을 확인한 뒤, 재생이 멈췄으면 다음 곡 재생 |
| 앱 일시정지 통지 | 종료 판정을 보류하며, 복귀 후에도 0.5초 유예 |
| 재생 가능한 곡 없음 | 경고를 남기고 컴포넌트 비활성화 |
| 씬 해제 | 씬 소유 오브젝트와 AudioSource가 함께 제거됨 |

AudioSource의 단일 클립 반복 기능은 꺼져 있습니다. 한 곡만 반복하는 대신, 코드가 클립을 바꾸어 재생 목록을 순환합니다. 앱 일시정지 처리는 곡 종료 오판 방지이며, 별도의 Pause/UnPause 재생 제어를 구현한 것은 아닙니다.

### 클립 연결과 임포트

클립은 폴더를 자동 검색하지 않습니다. 각 씬에 두 곡을 직접 직렬화하여 연결했습니다. 따라서 폴더에 곡을 추가하는 것만으로 재생 목록이 늘어나지는 않습니다.

- [타이틀 BGM 폴더](../Assets/8.Audio/BGM/Title)의 지정 두 곡 → Login의 TitleBgm.
- [로비 BGM 폴더](../Assets/8.Audio/BGM/Lobby)의 지정 두 곡 → Lobby의 LobbyBgm.
- 네 오디오 메타의 loadType을 2로 바꾸어 스트리밍으로 설정했습니다.
- 네 오디오 메타의 3D를 0으로 바꾸었습니다. AudioSource도 spatialBlend 0으로 설정합니다.
- 오디오 파일과 GUID는 변경하지 않았습니다.

## 4. 설계 경계

재생 목록 데이터는 씬의 clips·volume, 실행 상태는 BgmPlaylist 인스턴스, 순서 규칙은 BgmOrder, 실제 소리 출력은 AudioSource가 맡습니다. 씬 수명에 맞춘 컴포넌트 합성 구조이며 전역 오디오 관리자는 없습니다.

이번 범위에는 사용자 정의 이벤트 버스나 State·Strategy 등의 추가 패턴이 필요하지 않아 도입하지 않았습니다. 씬 수명과 유니티 콜백을 사용하고, 로컬 순서 계산은 직접 호출합니다. 기존 프로젝트의 다른 시스템을 재설계한 작업이 아닙니다.

BGM은 클라이언트 표시 기능으로, 서버 권한·P2P·전용 서버의 게임 규칙을 변경하지 않습니다. 현재는 Time.unscaledTime과 로컬 AudioSource 상태로 진행하므로 네트워크 동기 재생이나 결정적 리플레이를 보장하지 않습니다. 해당 기능을 구현하려면 별도로 시각 기준·명령 순서·동기화 정책을 설계해야 하며 이번에는 추가하지 않았습니다.

## 5. 변경 파일 요약

| 구분 | 파일과 변경 내용 |
| --- | --- |
| 신규 런타임 코드 | [BgmOrder.cs](../Assets/3.Script/Client/Audio/BgmOrder.cs), [BgmPlaylist.cs](../Assets/3.Script/Client/Audio/BgmPlaylist.cs) 및 각각의 메타, [Audio.meta](../Assets/3.Script/Client/Audio.meta) |
| 신규 테스트 | [BgmOrderTests.cs](../Assets/Tests/Editor/BgmOrderTests.cs) 및 메타 |
| 씬 | [Login.unity](../Assets/1.Scene/Login.unity), [Lobby.unity](../Assets/1.Scene/Lobby.unity)에 각각 BGM 오브젝트 블록과 루트 참조 추가 |
| 타이틀 임포트 | [God Breaker 메타](<../Assets/8.Audio/BGM/Title/Title_God Breaker.wav.meta>), [God in the Wire 메타](<../Assets/8.Audio/BGM/Title/Title_God in the Wire.wav.meta>)의 두 설정 변경 |
| 로비 임포트 | [Click 메타](../Assets/8.Audio/BGM/Lobby/Lobby_Click.wav.meta), [Feed the Engine 메타](<../Assets/8.Audio/BGM/Lobby/Lobby_Feed the Engine.wav.meta>)의 두 설정 변경 |

기존 스크립트·프리팹·asmdef·패키지는 수정하지 않았습니다. DontDestroyOnLoad, 싱글턴, AudioMixer, 페이드, 볼륨 UI, 효과음 시스템도 추가하지 않았습니다.

## 6. 검증 상태

구현 직후 명령으로 확인한 결과입니다.

- 원래 지시서의 허용 파일 13개만 변경된 것을 확인했습니다. 이 설명 문서는 이후 사용자의 추가 요청으로 작성한 별도 파일입니다.
- 두 씬은 각각 49줄 추가·삭제 0줄이며 CRLF를 유지했습니다.
- 오디오 메타는 각각 loadType·3D 두 줄만 변경했습니다.
- 신규 코드가 지시서와 일치하고, 지정 fileID 정의가 각 씬에 3개인 것을 확인했습니다.
- 편집기 진단에서 신규 C# 파일 오류는 보고되지 않았습니다. 이는 유니티 컴파일·실행 검증을 대신하지 않습니다.
- 원문 YAML의 m_Name 뒤 공백 때문에 diff 공백 검사 경고 2건이 있으며, 원문 보존을 위해 그대로 두었습니다.

유니티 에디터 실행, 테스트 실행, 실제 음악 재생은 아직 검증하지 않았습니다.

### 에디터에서 확인할 항목

1. 콘솔 오류가 없고 두 씬의 BGM 오브젝트에 클립이 두 개씩 연결되는지 확인합니다.
2. EditMode에서 BgmOrderTests 5개를 실행합니다. 첫 곡 선택·순환·단일 곡 반복·누락 건너뛰기·재생 불가 반환을 검증합니다.
3. 각 씬에서 두 곡이 지정 순서로 반복되는지 확인합니다.
4. 타이틀·로그인·회원가입 패널 전환 시 재생이 유지되는지 확인합니다.
5. 로비·방 이동 및 게임 시작 후 대기 중 재생이 유지되는지 확인합니다.
6. 씬 전환 시 기존 BGM이 멈추고, 로비 복귀 시 Click부터 시작하는지 확인합니다.
7. 두 곡이 겹쳐 들리지 않는지 확인합니다. 현재 구조는 동시에 한 AudioSource의 한 클립을 재생하며, 씬 전환 시 이전 소스를 제거하는 방식입니다. 실제 출력의 겹침 여부는 청취 검증이 필요합니다.
