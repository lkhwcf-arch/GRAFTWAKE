# GwLocalQa (에디터 전용 LAN QA 플레이테스트, 제품 코드 아님)

- `Stage1_Casting_Cathedral` 씬을 에디터에서 Play하면 자동으로 P1(`qa-p1`)로 접속합니다. 다른 씬에서는 동작하지 않습니다.
- 접속 대상: `Content/n3.v1.NetworkProfile/local.json`의 전투 서버(127.0.0.1:7777). LAN QA 서버(`Start-Host`)가 먼저 실행 중이어야 합니다.
- 어셈블리는 `UNITY_EDITOR` 조건이라 플레이어 빌드에 포함되지 않습니다. `EditorPlay/`는 Resources 밖이라 빌드에 들어가지 않습니다.
- 씬 파일은 수정하지 않습니다. Play 중에만 기존 카메라·테스트 큐브를 끄고 QA 카메라·큐브를 만듭니다.
- 원본 소스: `ChatGPT/3D Project GRAFTWAKE 3/LocalQA/Playtest/Source` (Shared, Client). 수정 시 두 곳을 같이 맞춥니다.
