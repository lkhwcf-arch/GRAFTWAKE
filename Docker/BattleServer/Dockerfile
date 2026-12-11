# 전투 서버(Unity Linux Dedicated Server) 실행 이미지.
# Unity 빌드는 이미지 밖(개발자 PC, CI)에서 하고 결과만 복사합니다. 컨테이너 안에서는 Unity 라이선스가 필요 없습니다.
# 빌드 컨텍스트: GRAFTWAKE/Builds/Server (Unity 메뉴 N3 > 빌드 > 전투 서버 결과)
# 로컬 실행: N3_Server 폴더에서 docker compose --profile battle up -d --build
# 설계: N3_Server/docs/BATTLE_SERVER_DESIGN.md 7장
FROM ubuntu:24.04

RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --system --create-home --uid 10001 n3

WORKDIR /app
COPY --chown=n3:n3 . .
RUN chmod +x GRAFTWAKEServer.x86_64 && mkdir -p /app/logs && chown n3:n3 /app/logs
# 로그 파일 폴더 (날짜별 battle-YYYY-MM-DD.log, 한국 날짜, 3일 보관. Server/KstLogHandler.cs)
ENV LOG_DIR=/app/logs

USER n3
EXPOSE 7777/udp
# 메인 서버가 전투 정보를 밀어 넣는 내부 HTTP (BATTLE_SETUP_PORT). 외부에 publish 하지 않음
EXPOSE 7780/tcp

# 로그를 표준 출력으로 보내 docker logs 로 확인합니다.
ENTRYPOINT ["./GRAFTWAKEServer.x86_64", "-batchmode", "-nographics", "-logFile", "-"]
