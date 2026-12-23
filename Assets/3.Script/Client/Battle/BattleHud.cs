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
        // 대시 채움: 회복 중 / 회복 대기. 스냅샷이 30Hz 라 프레임 사이에 값이 그대로여도 이 시간 동안은 회복 중으로 봄
        const float RechargeAlpha = 0.75f, WaitAlpha = 0.4f, RisingHold = 0.25f;
        const int WeaponCount = 3, DashCount = 2;
        const float FlashSeconds = 0.45f; // 50킬 줌과 같은 길이
        static readonly Color FlashColor = new Color(1f, 0.3f, 0.2f);
        static readonly Color[] PlayerColors = { new Color(0.93f, 0.85f, 0.69f), new Color(0.31f, 0.85f, 0.80f) }; // 1P 베이지, 2P 청록
        static readonly Color LetterShadow = new Color(0f, 0f, 0f, 0.6f);

        [Tooltip("킬 숫자 뒤 물결 (GWKillWaveV2). 비어 있으면 생략")]
        [SerializeField] private GWKillWaveV2 wave;
        bool _waveReady; // false: 다음 상태의 누적 처치 수로 물결을 다시 맞춤 (처음·재접속)

        readonly Image[] _health = new Image[LanSession.MaxPlayers], _weapons = new Image[WeaponCount], _dash = new Image[DashCount], _dashFill = new Image[DashCount];
        float _stamina = float.PositiveInfinity, _risingUntil = float.NegativeInfinity; // 처음 값은 회복으로 보지 않음
        readonly RectTransform[] _markers = new RectTransform[LanSession.MaxPlayers];
        readonly TMP_Text[] _keys = new TMP_Text[WeaponCount];
        Image _rage, _combo;
        RectTransform _rageMarker, _messageBox, _area;
        TMP_Text _ammo, _kills, _elapsed;
        Text _ultimate, _message, _info;
        float _comboSeconds, _comboUntil = float.NegativeInfinity;
        Color _killsColor, _comboColor;
        uint _lastKills, _comboKills; // _lastKills: 마지막 누적 팀 처치, _comboKills: 표시하는 연속 처치
        bool _rebaseKills; // ResetKills 뒤 첫 상태: 누적값을 기준으로만 삼음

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
            for (int i = 0; i < DashCount; i++)
            {
                _dash[i] = Panels.Child<Image>(this, $"Dash_{i + 1}");
                _dashFill[i] = Recharge(_dash[i]);
            }
            _info = Panels.Child<Text>(this, "Info");
            // 머리 위 표시는 따로 캔버스: 매 프레임 움직여도 HUD 전체를 다시 만들지 않고, 정수 픽셀에 맞춰 P1/P2 가 흐리지 않게
            for (int i = 0; i < _markers.Length; i++)
            {
                var canvas = _markers[i].gameObject.AddComponent<Canvas>();
                canvas.overridePixelPerfect = canvas.pixelPerfect = true;
                // 1P·2P 그림은 24px 추출본이라 글자 자체가 흐림 → 같은 칸에 폰트로 다시 씀 (화살표·배치는 그대로)
                Letter(_markers[i].Find("Label").GetComponent<Image>(), i);
                Letter(Panels.Child<Image>(this, $"Label_{i + 1}P"), i);
                var chevron = _markers[i].Find("Chevron").GetComponent<Image>();
                chevron.sprite = CrispChevron; // 추출본(25x19)은 흐리고 배경 노이즈(알파 7~35)가 네모로 보임 → 같은 칸에 또렷한 삼각형
                chevron.color = ChevronColor;
            }
            _rage = Panels.Child<Image>(this, "Rage_Fill");
            _rageMarker = Panels.Child<RectTransform>(this, "Rage_Marker");
            _combo = Panels.Child<Image>(this, "Kills_Ring_Fill");
            _ammo = Panels.Child<TMP_Text>(this, "Ammo");
            _kills = Panels.Child<TMP_Text>(this, "Kills");
            _elapsed = Panels.Child<TMP_Text>(this, "Elapsed");
            _ultimate = Panels.Child<Text>(this, "Ultimate");
            _message = Panels.Child<Text>(this, "Message");
            _messageBox = Panels.Child<RectTransform>(this, "MessageBox");
            SetRage(0f);
            SetMessage("");
            _info.text = _ammo.text = _ultimate.text = "";
            _combo.fillAmount = 0f;
            _kills.text = "0"; // 첫 상태 전에도 콤보 0 표시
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

        /// <summary>재접속·미리보기 복귀: 다음 상태의 누적 처치 수를 기준으로만 삼아 콤보·물결을 0 에서 반동 없이 다시 시작.</summary>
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
            _ultimate.text = state.UltimateSecondsLeft > 0f ? $"Q 궁극기 {state.UltimateSecondsLeft:0.0}초"
                : $"Q 궁극기 {Mathf.FloorToInt(state.UltimatePoints)} / {data.ultimate.cost:0}";
            // 숫자·물결: 콤보 시간(맵 JSON) 안에 이어진 팀 처치 수. 링: 마지막 처치 뒤 콤보가 끊길 때까지 남은 시간
            var kills = state.TeamKills;
            if (_rebaseKills) // 재접속·복귀: 누적 처치를 새 콤보로 보지 않고, 옛 콤보도 되살리지 않음
            {
                _lastKills = kills;
                _comboKills = 0;
                _comboUntil = float.NegativeInfinity;
                _rebaseKills = false;
            }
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
            _combo.fillAmount = _comboKills > 0 ? (_comboUntil - now) / _comboSeconds : 0f;
            _kills.text = _comboKills.ToString(); // 끊겨도 "0" 을 보여 줌
            if (wave)
            {
                wave.enabled = _comboKills > 0; // 켜기 먼저: 켜질 때 ResetKills 가 처치 반동을 지우지 않게
                if (!_waveReady) wave.ResetKills((int)_comboKills); // 처음·재접속: 반동 없이 맞춤
                else
                {
                    if (broken) wave.ResetKills(); // 끊긴 콤보의 단계·색을 남기지 않음
                    if (_comboKills != (broken ? 0u : before)) wave.SetKills((int)_comboKills);
                }
            }
            _waveReady = true;
            _elapsed.text = BattleResult.TimeLabel(state.Tick);
        }

        // 그림 칸은 자리만 남기고 숨긴 뒤, 같은 크기의 칸에 HUD 폰트로 "1P"/"2P" (캔버스 배율로 그려 해상도 따라 또렷)
        void Letter(Image image, int index)
        {
            image.enabled = false;
            var text = new GameObject(image.name + "_Text", typeof(RectTransform)).AddComponent<Text>();
            var rect = text.rectTransform;
            rect.SetParent(image.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            text.font = _info.font;
            text.text = $"{index + 1}P";
            text.fontStyle = FontStyle.Bold;
            text.fontSize = Mathf.RoundToInt(image.rectTransform.rect.height * 0.7f);
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.color = PlayerColors[index];
            text.raycastTarget = false;
            var shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = LetterShadow;
            shadow.effectDistance = new Vector2(1f, -1f);
        }

        static readonly Color ChevronColor = new Color32(162, 220, 232, 255); // Player_Chevron.png 의 색
        static Sprite _chevron;

        /// <summary>Player_Chevron 칸(25x19)과 같은 비율·자리의 아래 화살표를 4배 해상도로 그린 그림 (가장자리 1px 만 부드럽게). 한 번만 만듭니다.</summary>
        internal static Sprite CrispChevron
        {
            get
            {
                if (_chevron) return _chevron;
                const int Scale = 4, W = 25 * Scale, H = 19 * Scale;
                // 원본 그림의 삼각형 (픽셀, 왼쪽 위 기준): 위 변 6.5~18.5 @ 4.5, 꼭짓점 12.5 @ 14
                Vector2 a = new Vector2(6.5f, 4.5f) * Scale, b = new Vector2(18.5f, 4.5f) * Scale, c = new Vector2(12.5f, 14f) * Scale;
                float Side(Vector2 p, Vector2 from, Vector2 to) // 변 바깥쪽 거리 (안은 음수)
                {
                    var d = (to - from).normalized;
                    return d.x * (p.y - from.y) - d.y * (p.x - from.x);
                }
                var pixels = new Color32[W * H];
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        var edge = Mathf.Max(Side(p, b, a), Mathf.Max(Side(p, a, c), Side(p, c, b)));
                        pixels[(H - 1 - y) * W + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - edge) * 255f));
                    }
                var texture = new Texture2D(W, H, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, hideFlags = HideFlags.DontSave }; // 화면에선 약 1/4 로 줄어 밉맵으로
                texture.SetPixels32(pixels);
                texture.Apply(true, false);
                _chevron = Sprite.Create(texture, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 100f * Scale);
                _chevron.hideFlags = HideFlags.DontSave;
                return _chevron;
            }
        }

        // 대시 칸 위에 같은 그림을 채우기 방식으로 겹침 (프리팹·에셋 그대로, 실행 중에만)
        static Image Recharge(Image dash)
        {
            var fill = new GameObject(dash.name + "_Fill", typeof(RectTransform)).AddComponent<Image>();
            var rect = fill.rectTransform;
            rect.SetParent(dash.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            fill.sprite = dash.sprite;
            fill.material = dash.material;
            fill.preserveAspect = dash.preserveAspect;
            fill.color = dash.color;
            fill.raycastTarget = false;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillAmount = 0f;
            return fill;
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
