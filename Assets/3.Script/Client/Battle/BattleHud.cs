using System;
using N3.Client.Lan;
using N3.Client.UI;
using N3.Shared.Content;
using N3.Shared.Network;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 HUD. 그림과 배치는 Assets/Resources/UI/BattleHud.prefab(기준 1710 x 920)에서 바꾸고, 여기서는 이름으로 찾아 값만 넣습니다.
    /// 숫자는 GRAFTWAKE Numbers 폰트(0~9 : / %), 한글 문장은 Pretendard 입니다.
    /// 광폭화 바는 내 게이지입니다.
    /// </summary>
    public sealed class BattleHud : MonoBehaviour
    {
        const float SpentAlpha = 0.25f, HolsteredAlpha = 0.4f;
        // 대시 채움: 회복 중 / 회복 대기. 스냅샷이 30Hz 라 프레임 사이에 값이 그대로여도 이 시간 동안은 회복 중으로 봄
        const float RechargeAlpha = 0.75f, WaitAlpha = 0.4f, RisingHold = 0.25f;
        const int WeaponCount = 3, DashCount = 2;
        const float FlashSeconds = 0.45f; // 50킬 줌과 같은 길이
        static readonly Color FlashColor = new Color(1f, 0.3f, 0.2f);

        ReloadGauge _reload;
        KillWave _wave; // 킬 숫자 뒤 물결. 프리팹에 없으면 생략
        bool _waveReady; // false: 다음 상태의 누적 처치 수로 물결을 다시 맞춤 (처음·미리보기 복귀)

        readonly Image[] _health = new Image[LanSession.MaxPlayers], _weapons = new Image[WeaponCount], _dash = new Image[DashCount], _dashFill = new Image[DashCount];
        float _stamina = float.PositiveInfinity, _risingUntil = float.NegativeInfinity; // 처음 값은 회복으로 보지 않음
        readonly RectTransform[] _markers = new RectTransform[LanSession.MaxPlayers];
        readonly TMP_Text[] _keys = new TMP_Text[WeaponCount];
        Image _rage, _combo;
        RectTransform _messageBox, _area;
        TMP_Text _ammo, _kills, _elapsed;
        Text _ultimate, _message, _info, _escape;
        const int Unset = int.MinValue;
        int _shownUltimate, _shownAmmo, _shownSlot, _shownSeconds; // 화면에 적힌 값. 바뀔 때만 글자를 새로 만듦
        uint _shownKills;
        float _comboSeconds, _comboUntil = float.NegativeInfinity;
        Color _killsColor, _comboColor;
        uint _lastKills, _comboKills; // _lastKills: 마지막 누적 팀 처치, _comboKills: 표시하는 연속 처치
        bool _rebaseKills; // ResetKills 뒤 첫 상태: 누적값을 기준으로만 삼음
        const int MoveGrace = 2; // 다음 방 웨이브가 시작되면 콤보 시간의 이 배만큼 남기고 다시 셈 (첫 몬스터에게 닿을 시간)
        static uint _rideKills, _rideCombo; // 승강기로 씬이 바뀔 때 새 HUD 가 이어받을 누적 처치와 콤보

        internal static BattleHud Create(Transform parent)
        {
            var prefab = Panels.LoadPrefab<BattleHud>(nameof(BattleHud));
            if (!prefab) throw new InvalidOperationException("Assets/Resources/UI/BattleHud.prefab이 없습니다.");
            var hud = Instantiate(prefab, parent);
            hud.Prepare(MapDesignJson.Load().music.combo.inactivityTimeoutSeconds);
            return hud;
        }

        internal void Prepare(float comboSeconds)
        {
            _comboSeconds = Mathf.Max(0.1f, comboSeconds);
            _area = (RectTransform)transform;
            _wave = GetComponentInChildren<KillWave>(true);
            for (int i = 0; i < _health.Length; i++)
            {
                _health[i] = Panels.Child<Image>(this, $"Health_{i + 1}P_Fill");
                _markers[i] = Panels.Child<RectTransform>(this, $"Marker_{i + 1}P");
                _health[i].fillAmount = 0f;
                _markers[i].gameObject.SetActive(false);
            }
            for (int i = 0; i < WeaponCount; i++)
            {
                _weapons[i] = Panels.Child<Image>(this, $"Weapon_{i + 1}");
                _keys[i] = Panels.Child<TMP_Text>(this, $"Key_{i + 1}");
            }
            for (int i = 0; i < DashCount; i++)
            {
                _dash[i] = Panels.Child<Image>(this, $"Dash_{i + 1}");
                _dashFill[i] = Panels.Child<Image>(this, $"Dash_{i + 1}_Fill"); // 같은 그림을 가로 채우기로 겹친 칸 (프리팹)
            }
            _info = Panels.Child<Text>(this, "Info");
            _rage = Panels.Child<Image>(this, "Rage_Fill");
            _combo = Panels.Child<Image>(this, "Kills_Ring_Fill");
            _ammo = Panels.Child<TMP_Text>(this, "Ammo");
            _kills = Panels.Child<TMP_Text>(this, "Kills");
            if (_wave && Application.isPlaying)
            {
                _wave.BindTimer(_combo, _kills.rectTransform);
                _combo.enabled = false; // 시간과 50킬 플래시 값은 기존처럼 갱신
                var track = transform.Find("Kills_Ring_Track");
                if (track && track.TryGetComponent<Image>(out var frame)) frame.enabled = false;
            }
            _elapsed = Panels.Child<TMP_Text>(this, "Elapsed");
            _ultimate = Panels.Child<Text>(this, "Ultimate");
            _message = Panels.Child<Text>(this, "Message");
            _messageBox = Panels.Child<RectTransform>(this, "MessageBox");
            _reload = new ReloadGauge(this);
            SetRage(0f);
            SetMessage("");
            _info.text = _ammo.text = _ultimate.text = "";
            _combo.fillAmount = 0f;
            _kills.text = "0"; // 첫 상태 전에도 콤보 0 표시
            _shownKills = 0;
            _shownUltimate = _shownAmmo = _shownSlot = _shownSeconds = Unset;
            _killsColor = _kills.color;
            _comboColor = _combo.color;
        }

        /// <summary>50킬 달성 색 전환. since = 달성 뒤 지난 실시간(초). 줌이 생략돼도 부릅니다.</summary>
        internal void Flash(float since)
        {
            var share = since >= 0f && since < FlashSeconds ? 1f - since / FlashSeconds : 0f;
            _kills.color = Color.Lerp(_killsColor, FlashColor, share);
            _combo.color = Color.Lerp(_comboColor, FlashColor, share);
        }

        void SetRage(float share) => _rage.fillAmount = Mathf.Clamp01(share);

        internal void SetMessage(string text)
        {
            _message.text = text;
            _messageBox.gameObject.SetActive(text.Length > 0);
        }

        /// <summary>붙잡힌 동안 화면 아래에 다음 키와 누른 칸을 보임. needed 가 0 이면 숨김.</summary>
        internal void ShowEscape(int presses, int needed, string nextKey)
        {
            if (!_escape)
            {
                if (needed == 0) return;
                var box = Instantiate(_messageBox, _messageBox.parent); // 안내 상자를 화면 아래에 하나 더
                box.name = "EscapeBox";
                box.anchorMin = box.anchorMax = new Vector2(0.5f, 0f);
                box.anchoredPosition = new Vector2(0f, 190f);
                _escape = box.GetComponentInChildren<Text>(true);
            }
            var shown = _escape.transform.parent.gameObject;
            if (shown.activeSelf != needed > 0) shown.SetActive(needed > 0);
            if (needed > 0) _escape.text = $"붙잡혔습니다! 다음 키: {nextKey}\n" + new string('■', Mathf.Min(presses, needed)) + new string('□', Mathf.Max(0, needed - presses));
        }

        internal void SetInfo(string text) => _info.text = text;

        /// <summary>내 재장전 게이지. now 는 timer 와 같은 시계.</summary>
        internal void ShowReload(ReloadTimer timer, float now) => _reload.Show(timer, now);

        /// <summary>새 화면·미리보기 복귀: 다음 상태의 누적 처치 수를 기준으로만 삼아 콤보·물결을 0 에서 반동 없이 다시 시작. 승강기로 내려온 직후면 타기 전 콤보를 이어감.</summary>
        internal void ResetKills()
        {
            _waveReady = false;
            _rebaseKills = true;
        }

        /// <summary>서버(또는 방장)가 보낸 상태 그대로 표시합니다. dashLocked: 스냅샷에 없는 대시 잠금(대시 후딜·미리보기 홀드)을 아는 쪽(1인 판정)만 넘김.</summary>
        internal void Show(in LanSnapshot state, int localId, PlayerBalance data, float now, bool dashLocked = false)
        {
            foreach (var player in state.Players)
            {
                if (player.Id >= 1 && player.Id <= _health.Length) _health[player.Id - 1].fillAmount = player.Hp / data.health.maxHp;
                if (player.Id == localId) ShowMine(player, data, now, dashLocked);
            }
            // 남은 시간은 0.1초 단위, 모으는 중이면 점수를 음수로 (둘이 겹치지 않게 -1 부터)
            var ultimate = state.UltimateSecondsLeft > 0f ? Mathf.RoundToInt(state.UltimateSecondsLeft * 10f) : -1 - Mathf.FloorToInt(state.UltimatePoints);
            if (_shownUltimate != ultimate)
            {
                _shownUltimate = ultimate;
                _ultimate.text = ultimate >= 0 ? $"Q 궁극기 {ultimate / 10}.{ultimate % 10}초" : $"Q 궁극기 {-1 - ultimate} / {data.ultimate.cost:0}";
            }
            // 숫자·물결: 콤보 시간(맵 JSON) 안에 이어진 팀 처치 수. 링: 마지막 처치 뒤 콤보가 끊길 때까지 남은 시간
            var kills = state.TeamKills;
            // 방 사이(문 열림~다음 웨이브 전)에는 잡을 몬스터가 없어 콤보 시간을 멈춤
            var moving = state.Phase != LanPhase.Waves && state.Phase != LanPhase.Objective && state.Phase != LanPhase.Failed;
            if (_rebaseKills) // 복귀: 누적 처치를 새 콤보로 보지 않고, 옛 콤보도 되살리지 않음 (승강기로 이어진 전투만 예외)
            {
                _lastKills = kills;
                _comboKills = kills > 0 && kills == _rideKills ? _rideCombo : 0;
                _rideKills = _rideCombo = 0;
                moving |= _comboKills > 0;
                _rebaseKills = false;
            }
            if (moving) _comboUntil = now + _comboSeconds * MoveGrace;
            var before = _comboKills;
            var broken = false;
            if (kills < _lastKills || now >= _comboUntil) // 끊김(시간 초과·다시 시작). 같은 수가 이어져도 지움
            {
                broken = _comboKills > 0;
                _comboKills = 0;
            }
            if (kills > _lastKills)
            {
                _comboKills += kills - _lastKills; // 끊긴 뒤 처음 받은 상태면 늘어난 만큼부터
                _comboUntil = now + _comboSeconds;
            }
            _lastKills = kills;
            if (state.Phase == LanPhase.Complete)
            {
                _rideKills = kills;
                _rideCombo = _comboKills;
            }
            _combo.fillAmount = _comboKills > 0 ? Mathf.Clamp01((_comboUntil - now) / _comboSeconds) : 0f;
            if (_shownKills != _comboKills) _kills.text = (_shownKills = _comboKills).ToString(); // 끊겨도 "0" 을 보여 줌
            if (_wave)
            {
                _wave.enabled = _comboKills > 0; // 켜기 먼저: 켜질 때 ResetKills 가 처치 반동을 지우지 않게
                if (!_waveReady) _wave.ResetKills((int)_comboKills); // 처음·복귀: 반동 없이 맞춤
                else
                {
                    if (broken) _wave.ResetKills(); // 끊긴 콤보의 단계·색을 남기지 않음
                    if (_comboKills != (broken ? 0u : before)) _wave.SetKills((int)_comboKills);
                }
            }
            _waveReady = true;
            var seconds = (int)(state.Tick / BattleNetwork.SimulationHz);
            if (_shownSeconds == seconds) return;
            _shownSeconds = seconds;
            _elapsed.text = BattleResult.TimeLabel(state.Tick);
        }

        /// <summary>
        /// 대시 칸: 찬 칸(사용 가능) 진하게, 쓴 칸은 흐린 바탕 위에 채워지는 만큼 표시 — 회복 중이면 밝게, 회복 대기(스태미나가 그대로)면 어둡게.
        /// 지금 대시할 수 없으면(쓰러짐·HP 0, 또는 locked) 두 칸 모두 흐린 바탕만 (채움도 지워 잔상 없음).
        /// LAN 은 스냅샷의 스태미나·쓰러짐만 씀: 대시 재사용 대기(cooldownAfterEndSeconds)는 서버 값이 없어 표시하지 않음.
        /// </summary>
        void ShowDash(in LanPlayerState player, PlayerBalance data, float now, bool locked)
        {
            if (player.Stamina > _stamina + 1e-4f) _risingUntil = now + RisingHold;
            _stamina = player.Stamina;
            var recharging = now < _risingUntil;
            var cost = Mathf.Max(1e-4f, data.dash.cost);
            locked |= player.Downed;
            for (int i = 0; i < _dash.Length; i++)
            {
                var share = Mathf.Clamp01((player.Stamina - cost * i) / cost);
                var ready = share >= 1f && !locked;
                Fade(_dash[i], ready ? 1f : SpentAlpha);
                _dashFill[i].fillAmount = ready || locked ? 0f : share;
                Fade(_dashFill[i], recharging ? RechargeAlpha : WaitAlpha);
            }
        }

        void ShowMine(in LanPlayerState player, PlayerBalance data, float now, bool dashLocked)
        {
            SetRage(player.Rage / data.rage.maxGauge);
            ShowDash(player, data, now, dashLocked);
            for (int i = 0; i < _weapons.Length; i++)
            {
                var held = player.WeaponSlot == i + 1;
                Fade(_weapons[i], held ? 1f : HolsteredAlpha);
                Fade(_keys[i], held ? 1f : HolsteredAlpha);
                if (!held) continue;
                var at = _ammo.rectTransform.anchoredPosition;
                _ammo.rectTransform.anchoredPosition = new Vector2(at.x, _keys[i].rectTransform.anchoredPosition.y);
            }
            if (_shownAmmo != player.Ammo || _shownSlot != player.WeaponSlot)
            {
                _shownAmmo = player.Ammo;
                _shownSlot = player.WeaponSlot;
                var weapon = data.InSlot(player.WeaponSlot);
                _ammo.text = weapon == null || weapon.IsBlade ? "" : $"{player.Ammo}/{weapon.magazineSize}";
            }
            Fade(_ammo, player.Reloading ? HolsteredAlpha : 1f);
        }

        /// <summary>플레이어 머리 위 표시. 화면 밖이거나 카메라 뒤면 숨깁니다.</summary>
        internal void PlaceMarker(int id, Vector3 screen, bool visible)
        {
            if (id < 1 || id > _markers.Length) return;
            var marker = _markers[id - 1];
            visible &= screen.z > 0f;
            if (marker.gameObject.activeSelf != visible) marker.gameObject.SetActive(visible);
            if (visible && RectTransformUtility.ScreenPointToLocalPointInRectangle(_area, screen, null, out var at)) marker.localPosition = at;
        }

        static void Fade(Graphic graphic, float alpha)
        {
            var color = graphic.color;
            color.a = alpha;
            graphic.color = color;
        }
    }
}
