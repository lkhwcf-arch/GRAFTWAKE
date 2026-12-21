using System;
using N3.Client.Lan;
using N3.Client.UI;
using N3.Shared.Content;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 HUD. 그림과 배치는 BattleHud.prefab(기준 1710 x 920)에서 바꾸고, 여기서는 이름으로 찾아 값만 넣습니다.
    /// 숫자는 GRAFTWAKE Numbers 폰트(0~9 : / %), 한글 문장은 Pretendard 입니다.
    /// 광폭화 바는 내 게이지입니다.
    /// </summary>
    public sealed class BattleHud : MonoBehaviour
    {
        const float SpentAlpha = 0.25f, HolsteredAlpha = 0.4f;
        const int WeaponCount = 3, DashCount = 2;
        const float FlashSeconds = 0.45f; // 50킬 줌과 같은 길이
        static readonly Color FlashColor = new Color(1f, 0.3f, 0.2f);

        [Tooltip("킬 숫자 뒤 물결 (GWKillWaveV2). 비어 있으면 생략")]
        [SerializeField] private GWKillWaveV2 wave;
        bool _waveReady; // false: 다음 상태의 누적 처치 수로 물결을 다시 맞춤 (처음·재접속)

        readonly Image[] _health = new Image[LanSession.MaxPlayers], _weapons = new Image[WeaponCount], _dash = new Image[DashCount];
        readonly RectTransform[] _markers = new RectTransform[LanSession.MaxPlayers];
        readonly TMP_Text[] _keys = new TMP_Text[WeaponCount];
        Image _rage, _combo;
        RectTransform _rageMarker, _messageBox, _area;
        TMP_Text _ammo, _kills, _elapsed;
        Text _ultimate, _message, _info;
        float _comboSeconds, _comboUntil;
        Color _killsColor, _comboColor;
        uint _lastKills;

        internal static BattleHud Create(Transform parent)
        {
            var prefab = BattleAssets.Get ? BattleAssets.Get.battleHud : null;
            if (!prefab) throw new InvalidOperationException("BattleAssets에 BattleHud 프리팹이 연결되지 않았습니다.");
            var hud = Instantiate(prefab, parent);
            hud.Prepare(MapDesignJson.Load().music.combo.inactivityTimeoutSeconds);
            return hud;
        }

        internal void Prepare(float comboSeconds)
        {
            _comboSeconds = Mathf.Max(0.1f, comboSeconds);
            _area = (RectTransform)transform;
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
            for (int i = 0; i < DashCount; i++) _dash[i] = Panels.Child<Image>(this, $"Dash_{i + 1}");
            _rage = Panels.Child<Image>(this, "Rage_Fill");
            _rageMarker = Panels.Child<RectTransform>(this, "Rage_Marker");
            _combo = Panels.Child<Image>(this, "Kills_Ring_Fill");
            _ammo = Panels.Child<TMP_Text>(this, "Ammo");
            _kills = Panels.Child<TMP_Text>(this, "Kills");
            _elapsed = Panels.Child<TMP_Text>(this, "Elapsed");
            _ultimate = Panels.Child<Text>(this, "Ultimate");
            _message = Panels.Child<Text>(this, "Message");
            _messageBox = Panels.Child<RectTransform>(this, "MessageBox");
            _info = Panels.Child<Text>(this, "Info");
            SetRage(0f);
            SetMessage("");
            _info.text = _ammo.text = _ultimate.text = "";
            _combo.fillAmount = 0f;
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

        void SetRage(float share)
        {
            _rage.fillAmount = share = Mathf.Clamp01(share);
            _rageMarker.anchoredPosition = new Vector2(_rage.rectTransform.rect.width * share, _rageMarker.anchoredPosition.y);
        }

        internal void SetMessage(string text)
        {
            _message.text = text;
            _messageBox.gameObject.SetActive(text.Length > 0);
        }

        internal void SetInfo(string text) => _info.text = text;

        /// <summary>재접속·미리보기 복귀: 다음 상태의 누적 처치 수로 킬 물결을 반동 없이 다시 맞춤.</summary>
        internal void ResetKills() => _waveReady = false;

        /// <summary>서버(또는 방장)가 보낸 상태 그대로 표시합니다.</summary>
        internal void Show(in LanSnapshot state, int localId, PlayerBalance data, float now)
        {
            foreach (var player in state.Players)
            {
                if (player.Id >= 1 && player.Id <= _health.Length) _health[player.Id - 1].fillAmount = player.Hp / data.health.maxHp;
                if (player.Id == localId) ShowMine(player, data);
            }
            _ultimate.text = state.UltimateSecondsLeft > 0f ? $"Q 궁극기 {state.UltimateSecondsLeft:0.0}초"
                : $"Q 궁극기 {Mathf.FloorToInt(state.UltimatePoints)} / {data.ultimate.cost:0}";
            // 링: 마지막 처치 뒤 콤보가 끊길 때까지 남은 시간
            if (state.TeamKills != _lastKills) _comboUntil = state.TeamKills > _lastKills ? now + _comboSeconds : 0f;
            _lastKills = state.TeamKills;
            _combo.fillAmount = (_comboUntil - now) / _comboSeconds;
            _kills.text = state.TeamKills.ToString();
            if (wave)
            {
                if (!_waveReady) wave.ResetKills((int)state.TeamKills);
                else wave.SetKills((int)state.TeamKills);
            }
            _waveReady = true;
            _elapsed.text = BattleResult.TimeLabel(state.Tick);
        }

        void ShowMine(in LanPlayerState player, PlayerBalance data)
        {
            SetRage(player.Rage / data.rage.maxGauge);
            for (int i = 0; i < _dash.Length; i++) Fade(_dash[i], player.Stamina >= data.dash.cost * (i + 1) ? 1f : SpentAlpha);
            for (int i = 0; i < _weapons.Length; i++)
            {
                var held = player.WeaponSlot == i + 1;
                Fade(_weapons[i], held ? 1f : HolsteredAlpha);
                Fade(_keys[i], held ? 1f : HolsteredAlpha);
                if (!held) continue;
                var at = _ammo.rectTransform.anchoredPosition;
                _ammo.rectTransform.anchoredPosition = new Vector2(at.x, _keys[i].rectTransform.anchoredPosition.y);
            }
            var slot = player.WeaponSlot;
            var weapon = Array.Find(data.weapons, w => w.slot == slot);
            _ammo.text = weapon == null || weapon.IsBlade ? "" : $"{player.Ammo}/{weapon.magazineSize}";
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
