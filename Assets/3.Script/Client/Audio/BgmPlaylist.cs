using UnityEngine;

namespace N3.Client.Audio
{
    /// <summary>
    /// 씬 BGM: clips를 순서대로 틀고, 마지막 곡 다음에는 처음 곡으로 돌아갑니다.
    /// 씬 루트에 두고 DontDestroyOnLoad를 쓰지 않으므로, 다른 씬을 불러오면(Single) 같이 사라지며 멈춥니다.
    /// 같은 씬 안의 패널 전환(SetActive)에는 영향을 받지 않습니다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BgmPlaylist : MonoBehaviour
    {
        /// <summary>Play 직후 isPlaying이 아직 false일 수 있어, 이 시간 동안은 곡이 끝났는지 보지 않습니다.</summary>
        const float StartGraceSeconds = 0.5f;

        [SerializeField] AudioClip[] clips = new AudioClip[0];
        [SerializeField, Range(0f, 1f)] float volume = 0.6f;

        AudioSource _source;
        bool[] _playable;
        int _current = -1;
        float _startedAt;
        bool _paused; // 앱이 일시정지됨: 이때 멈춘 것은 곡이 끝난 것이 아님

        void Awake()
        {
            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = false;
            _source.spatialBlend = 0f; // 2D
            _source.volume = volume;

            _playable = new bool[clips.Length];
            for (var i = 0; i < clips.Length; i++)
            {
                _playable[i] = clips[i] != null;
                if (!_playable[i]) Debug.LogWarning($"[BGM] {name}의 {i}번 곡이 비어 있어 건너뜁니다.", this);
            }
        }

        void Start() => PlayNext();

        void Update()
        {
            if (_paused || _current < 0) return;
            if (Time.unscaledTime - _startedAt < StartGraceSeconds) return;
            if (!_source.isPlaying) PlayNext();
        }

        void OnApplicationPause(bool paused)
        {
            _paused = paused;
            if (!paused) _startedAt = Time.unscaledTime; // 돌아온 직후 잠깐은 끝난 것으로 보지 않음
        }

        void PlayNext()
        {
            _current = BgmOrder.Next(_playable, _current);
            if (_current < 0)
            {
                Debug.LogWarning($"[BGM] {name}에 틀 수 있는 곡이 없습니다.", this);
                enabled = false;
                return;
            }
            _source.clip = clips[_current];
            _source.Play();
            _startedAt = Time.unscaledTime;
        }
    }
}
