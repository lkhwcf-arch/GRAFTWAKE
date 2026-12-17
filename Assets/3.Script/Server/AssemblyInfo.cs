// 전투 서버 전용 코드: 전투 계산, 내부 API(/internal/battles/*) 호출, 서버 설정.
// Dedicated Server 빌드와 에디터(호스트 테스트)에서만 컴파일되어 클라이언트 빌드에 들어가지 않습니다.
// Client 어셈블리를 참조하지 않습니다.
// 구성 규칙: N3_Server/docs/BATTLE_SERVER_DESIGN.md 3장
[assembly: System.Reflection.AssemblyDescription("N3.Server")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("N3.Client.EditModeTests")]
