using System;
using System.Collections.Generic;
using UnityEngine.SceneManagement;

namespace N3.Server
{
    /// <summary>
    /// 방마다 전투 씬 사본을 한 번에 하나씩 불러옵니다. 불러오는 씬이 하나뿐이므로 다 불러왔다는 알림(Loaded, SceneManager.sceneLoaded)의 씬이 곧 그 방의 씬입니다.
    /// 그래서 씬 목록에 언제 나타나는지(플랫폼마다 다를 수 있음)에 기대지 않고, 같은 씬 파일을 여러 방이 불러와도 Scene·PhysicsScene 을 나눠 쓰지 않습니다.
    /// 다 불러오면 room.Scene, 시작하지 못하거나 TimeoutSeconds 안에 끝나지 않으면 room.StageFailed.
    /// 닫힌 방(Close)·시간을 넘긴 방은 차례 전이면 건너뛰고, 불러오는 중이면 다 불러온 뒤 내립니다.
    /// 불러오는 중인 씬은 끝날 때까지 다음 방을 시작하지 않습니다 (먼저 시작한 씬이 뒤 방에 가지 않게).
    /// shortcut: 엔진이 불러오기를 끝내지 않으면 뒤 방은 계속 기다림 (경고 로그만), 실제로 생기면 서버 재시작 조건으로 넘김
    /// </summary>
    internal sealed class StageLoader
    {
        internal const float TimeoutSeconds = 60f;

        readonly Func<string, bool> _start;   // 불러오기 시작. 씬이 빌드에 없으면 false
        readonly Action<Scene> _unload;
        readonly List<(BattleRoom Room, string Path)> _waiting = new();
        readonly List<Scene> _unloadLater = new(); // sceneLoaded 알림 안에서 바로 내리지 않음
        BattleRoom _room;   // 불러오는 중인 씬의 방. 씬이 도착할 때까지 비우지 않음
        string _path;
        float _since;
        bool _closed;       // 방이 닫혔거나 시간을 넘김: 씬이 도착하면 내림

        public StageLoader(Func<string, bool> start, Action<Scene> unload)
        {
            _start = start;
            _unload = unload;
        }

        public void Request(BattleRoom room, string path) => _waiting.Add((room, path));

        /// <summary>방을 닫음: 씬이 있으면 내리고, 차례 전이면 빼고, 불러오는 중이면 다 불러온 뒤 내립니다.</summary>
        public void Close(BattleRoom room)
        {
            _waiting.RemoveAll(each => each.Room == room);
            if (room == _room) _closed = true;
            if (room.Scene.IsValid()) _unloadLater.Add(room.Scene);
            room.Scene = default;
        }

        /// <summary>방이 다음 씬으로 옮겨 가 더 쓰지 않는 씬을 내립니다.</summary>
        public void Discard(Scene scene)
        {
            if (scene.IsValid()) _unloadLater.Add(scene);
        }

        /// <summary>매 프레임: 내릴 씬을 내리고, 앞 씬이 끝났으면 다음 방의 씬을 불러오기 시작합니다.</summary>
        public void Update(float now)
        {
            foreach (var scene in _unloadLater) _unload(scene);
            _unloadLater.Clear();
            if (_room != null && !_closed && now - _since >= TimeoutSeconds)
            {
                _room.StageFailed = true;
                _closed = true;
                UnityEngine.Debug.LogWarning($"[BattleServer] 전투 씬이 {TimeoutSeconds}초 안에 불러와지지 않아 방 {_room.RoomId}을 실패 처리합니다: {_path}. 다 불러오면 내리고 다음 방({_waiting.Count}개 대기)을 시작합니다.");
            }
            while (_room == null && _waiting.Count > 0)
            {
                var (room, path) = _waiting[0];
                _waiting.RemoveAt(0);
                if (!_start(path))
                {
                    room.StageFailed = true;
                    continue;
                }
                (_room, _path, _since, _closed) = (room, path, now, false);
            }
        }

        /// <summary>SceneManager.sceneLoaded 에 연결. 불러오는 중인 씬이면 그 방에 줍니다.</summary>
        public void Loaded(Scene scene)
        {
            if (_room == null || !SamePath(scene.path, _path)) return;
            if (_closed) _unloadLater.Add(scene);
            else _room.Scene = scene;
            _room = null;
        }

        static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
