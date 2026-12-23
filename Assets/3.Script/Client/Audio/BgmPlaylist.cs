using N3.Client.Settings;
using UnityEngine;

namespace N3.Client.Audio
{
    /// <summary>
    /// 씬 BGM (씬 루트의 TitleBgm·LobbyBgm): clips를 순서대로 틀고, 마지막 곡 다음에는 처음 곡으로 돌아갑니다.
    /// 재생기(AudioSource)는 이 오브젝트가 가집니다. 전역 재생기를 두지 않으므로, 다른 씬을 불러오면(Single) 같이 사라지며 멈춥니다.
    /// 같은 씬 안의 패널 전환(SetActive)에는 영향을 받지 않습니다. 목록이 없는 씬(전투)에서는 BGM이 나오지 않습니다.
    /// 창이 포커스를 잃으면(알트탭) 소리만 끄고 재생 위치는 그대로 둡니다 (게임은 뒤에서도 계속 돎: runInBackground).
    /// 실제 음량 = volume(곡 기본 음량) × 설정 창의 전체·배경 음악 음량(SoundSettings.MusicScale). 설정을 바꾸면 바로 따라갑니다.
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
        bool _paused; // 앱이 일시정지됨(모바일): 이때 멈춘 것은 곡이 끝난 것이 아님

        void Awake()
        {
            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = false;
            _source.spatialBlend = 0f; // 2D
            ApplyVolume();

            _playable = new bool[clips.Length];
            for (var i = 0; i < clips.Length; i++)
            {
                _playable[i] = clips[i] != null;
                if (!_playable[i]) Debug.LogWarning($"[BGM] {name}의 {i}번 곡이 비어 있어 건너뜁니다.", this);
            }
        }

        void Start() => PlayNext();

        // 설정 음량 구독: 켜져 있는 동안만 (꺼지거나 지워지면 끊음)
        void OnEnable()
        {
            SoundSettings.Changed += ApplyVolume;
            ApplyVolume();
        }

        void OnDisable() => SoundSettings.Changed -= ApplyVolume;

        void ApplyVolume()
        {
            if (_source != null) _source.volume = volume * SoundSettings.MusicScale;
        }

        void Update()
        {
            if (_paused || _current < 0) return;
            if (Time.unscaledTime - _startedAt < StartGraceSeconds) return;
            if (!_source.isPlaying) PlayNext();
        }

        // 음소거(mute)는 재생 위치·isPlaying을 바꾸지 않아, 돌아오면 이어서 들리고 곡이 끝난 것으로 잘못 보지 않습니다
        void OnApplicationFocus(bool focused)
        {
            if (_source != null) _source.mute = !focused;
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
