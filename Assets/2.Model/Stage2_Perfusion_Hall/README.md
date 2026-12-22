# GRAFTWAKE 2스테이지 · 관류실

Unity에서 **Tools → GRAFTWAKE → Open Full Stage 2 Preview**를 누르거나 `Assets/1.Scene/Review/Stage2_Perfusion_Hall_Preview.unity`를 연다. Play를 누르면 입구 문, 십자형·대각형 바닥 변형, 출구 문을 약 35초 분량으로 볼 수 있다.

`Stage2_Perfusion_Hall.prefab`은 관류실 건물, 탱크, 격벽, 입출구 다리와 별도 `Stage2_Perfusion_Docking` 바닥 프리팹을 조립한 환경이다. 네 코너에 놓인 소품은 발판에 연결되어 함께 이동한다. `Modules`에는 구조물과 입출구 문이 개별 FBX로 들어 있다.

검수 씬은 2스테이지의 모습을 확인하기 위한 씬이다. 팀 온라인 전투에 적용할 때는 실제 웨이브 경과 시간과 두 플레이어 위치를 바닥의 `PerfusionDockController.TickWave`로 전달한다.
