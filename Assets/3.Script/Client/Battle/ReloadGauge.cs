using N3.Client.UI;
using N3.Shared.Content;
using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 HUD 아래 가운데 재장전 게이지 (BattleHud.prefab 의 Reload). 재장전하는 동안만 보입니다.
    /// 금색 띠가 성공 구간(ActiveReload)이고, 표식이 띠 위에 있을 때 클릭하면 바로 끝납니다. 성공하면 연두색으로 번쩍이고, 놓치면 끝날 때까지 어둡게 채워집니다.
    /// </summary>
    sealed class ReloadGauge
    {
        const float FlashSeconds = 0.3f;
        static readonly Color PerfectColor = new Color(1f, 0.85f, 0.45f) /* 청록 그림에 곱해 연두 */, MissColor = new Color(0.55f, 0.45f, 0.45f), MissZone = new Color(1f, 1f, 1f, 0.25f);

        readonly CanvasGroup _group;
        readonly Image _fill, _zone;
        readonly RectTransform _marker;
        readonly float _width;

        internal ReloadGauge(Component hud)
        {
            _group = Panels.Child<CanvasGroup>(hud, "Reload");
            _fill = Panels.Child<Image>(hud, "Reload_Fill");
            _zone = Panels.Child<Image>(hud, "Reload_Zone");
            _marker = Panels.Child<RectTransform>(hud, "Reload_Marker");
            _width = _fill.rectTransform.sizeDelta.x;
            _zone.rectTransform.anchoredPosition = new Vector2(At((ActiveReload.Start + ActiveReload.End) * 0.5f), _zone.rectTransform.anchoredPosition.y);
            _zone.rectTransform.sizeDelta = new Vector2(_width * (ActiveReload.End - ActiveReload.Start), _zone.rectTransform.sizeDelta.y);
            _group.alpha = 0f;
        }

        float At(float share) => (share - 0.5f) * _width; // 게이지 가운데 기준

        internal void Show(ReloadTimer timer, float now)
        {
            var flash = 1f - (now - timer.PerfectAt) / FlashSeconds;
            var ended = !timer.Running && flash > 0f;
            _group.alpha = timer.Running ? 1f : Mathf.Clamp01(flash);
            if (!timer.Running && !ended) return;
            var share = ended ? 1f : timer.Share(now);
            var perfect = ended || timer.Clicked == ActiveReload.Result.Perfect;
            var miss = timer.Clicked == ActiveReload.Result.Miss;
            _fill.fillAmount = share;
            _fill.color = perfect ? PerfectColor : miss ? MissColor : Color.white;
            _zone.color = miss ? MissZone : Color.white;
            _marker.anchoredPosition = new Vector2(At(share), _marker.anchoredPosition.y);
        }
    }
}
