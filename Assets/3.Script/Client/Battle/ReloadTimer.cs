using N3.Shared.Content;
using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>
    /// 내 재장전 게이지의 시간. 판정은 서버(1인 테스트는 SoloCombat)가 하고, 여기서는 화면에 보일 진행과 내 클릭 결과만 셉니다.
    /// 성공으로 보인 클릭을 서버가 받아 주지 않으면(왕복 지연 + ConfirmSeconds) 원래 진행으로 돌아갑니다.
    /// </summary>
    sealed class ReloadTimer
    {
        const float ConfirmSeconds = 0.25f; // 스냅샷 간격과 흔들림. 놓친 재장전이 원래대로 끝날 때(가장 짧은 소총도 0.42초 뒤)보다는 짧게

        float _start, _seconds, _clickAt, _confirm;
        int _slot;

        internal bool Running { get; private set; }
        internal ActiveReload.Result Clicked { get; private set; }
        /// <summary>타이밍 재장전에 마지막으로 성공한 때 (HUD 번쩍임).</summary>
        internal float PerfectAt { get; private set; } = float.NegativeInfinity;
        internal int Perfects { get; private set; }

        /// <param name="lead">Follow 의 왕복 지연. 이만큼 앞서 보이고, 클릭 확인도 이만큼 더 기다림</param>
        internal void Begin(float now, float seconds, int slot = 0, float lead = 0f)
        {
            Running = true;
            Clicked = ActiveReload.Result.Ignored;
            _start = now - lead;
            _confirm = lead + ConfirmSeconds;
            _seconds = Mathf.Max(0.01f, seconds);
            _slot = slot;
        }

        /// <summary>끝남·취소. 성공한 클릭 바로 뒤에 끝났으면 성공으로 셈.</summary>
        internal void End(float now)
        {
            if (!Running) return;
            Running = false;
            if (Clicked != ActiveReload.Result.Perfect || now - _clickAt > _confirm) return;
            PerfectAt = now;
            Perfects++;
        }

        /// <summary>받은 최신 상태로 시작·끝을 맞춤.</summary>
        /// <param name="lead">왕복 지연. 서버 상태가 오는 시간 + 내 클릭이 가는 시간만큼 앞서 보여, 누른 때와 서버가 받는 때를 맞춤</param>
        internal void Follow(bool reloading, int slot, float seconds, float now, float lead)
        {
            if (Running && (!reloading || slot != _slot)) End(now);
            if (reloading && !Running) Begin(now, seconds, slot, lead);
        }

        internal ActiveReload.Result Click(float now)
        {
            if (!Running || Clicked != ActiveReload.Result.Ignored) return ActiveReload.Result.Ignored;
            Clicked = ActiveReload.Judge(now - _start, _seconds);
            _clickAt = now;
            return Clicked;
        }

        internal float Share(float now)
        {
            var at = Clicked == ActiveReload.Result.Perfect && now - _clickAt <= _confirm ? _clickAt : now;
            return Mathf.Clamp01((at - _start) / _seconds);
        }

        /// <summary>지금 누르면 성공 (자동 테스트용). 구간 가장자리는 뺌.</summary>
        internal bool InZone(float now) => Running && Clicked == ActiveReload.Result.Ignored && Share(now) > ActiveReload.Start + 0.02f && Share(now) < ActiveReload.End - 0.02f;
    }
}
