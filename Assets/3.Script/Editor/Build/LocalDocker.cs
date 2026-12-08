using System.Diagnostics;
using System.IO;
using N3.Protocol.V1;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace N3.EditorTools
{
    /// <summary>
    /// 로컬 Docker 테스트: 전투 서버를 빌드하고 N3_Server의 docker compose(battle profile)로 이미지를 다시 만들어 띄웁니다.
    /// 메인 서버, MongoDB, 전투 서버가 함께 뜨고, 클라이언트는 local 접속 설정(localhost:3000, 127.0.0.1:7777)으로 접속합니다.
    /// N3_Server는 같은 상위 폴더(../N3_Server)에 있어야 합니다.
    /// 설계: N3_Server/docs/BATTLE_SERVER_DESIGN.md 7장
    /// </summary>
    public static class LocalDocker
    {
        const int TimeoutMs = 10 * 60 * 1000;

        static string ServerProject => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "N3_Server"));

        [MenuItem("N3/빌드/전투 서버 → 로컬 Docker", false, 21)]
        static void BuildAndRun()
        {
            try
            {
                N3Build.Build(AppTarget.Server, "", N3Build.LocalVersion(), null);
                Compose("--profile battle up -d --build", "전투 서버 이미지를 만들고 로컬 Docker에 띄우는 중");
                Debug.Log("[LocalDocker] 로컬 Docker에 메인 서버·MongoDB·전투 서버를 띄웠습니다. 로그: docker logs -f n3-battle");
                EditorUtility.DisplayDialog("로컬 Docker", "전투 서버를 로컬 Docker에 띄웠습니다.\n클라이언트는 local 설정으로 접속합니다.\n\n로그: docker logs -f n3-battle", "확인");
            }
            catch (BuildFailedException e)
            {
                Debug.LogError(e.Message);
                EditorUtility.DisplayDialog("로컬 Docker 실패", e.Message, "확인");
            }
        }

        [MenuItem("N3/빌드/로컬 Docker 중지", false, 22)]
        static void Stop()
        {
            try
            {
                Compose("--profile battle down", "로컬 Docker를 중지하는 중");
                Debug.Log("[LocalDocker] 로컬 Docker를 중지했습니다. MongoDB 데이터(볼륨)는 남아 있습니다.");
            }
            catch (BuildFailedException e)
            {
                Debug.LogError(e.Message);
                EditorUtility.DisplayDialog("로컬 Docker 실패", e.Message, "확인");
            }
        }

        static void Compose(string arguments, string progress)
        {
            if (!File.Exists(Path.Combine(ServerProject, "docker-compose.yml")))
            {
                throw new BuildFailedException($"N3_Server가 없습니다: {ServerProject}\nGRAFTWAKE와 N3_Server는 같은 상위 폴더 아래에 있어야 합니다.");
            }
            var start = new ProcessStartInfo("docker", "compose " + arguments)
            {
                WorkingDirectory = ServerProject,
                UseShellExecute = false,
                // 입력 핸들이 없으면 docker CLI가 compose 플러그인을 실행하지 못합니다 ("fork/exec ... The handle is invalid").
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            EditorUtility.DisplayProgressBar("로컬 Docker", progress, 0.5f);
            try
            {
                using var process = Process.Start(start);
                process.StandardInput.Close(); // 입력은 쓰지 않음
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(TimeoutMs))
                {
                    process.Kill();
                    throw new BuildFailedException("docker compose가 10분 안에 끝나지 않았습니다.");
                }
                var log = (output.Result + "\n" + error.Result).Trim();
                if (process.ExitCode != 0)
                {
                    throw new BuildFailedException($"docker compose {arguments} 실패 (종료 코드 {process.ExitCode}). Docker Desktop이 실행 중인지 확인하세요.\n{log}");
                }
                Debug.Log($"[LocalDocker] docker compose {arguments}\n{log}");
            }
            catch (System.ComponentModel.Win32Exception)
            {
                throw new BuildFailedException("docker 명령을 찾을 수 없습니다. Docker Desktop을 설치하고 실행하세요.");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }
    }
}
