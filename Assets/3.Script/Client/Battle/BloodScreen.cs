using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.Battle
{
    /// <summary>
    /// 내 화면의 피 (보이기만, 판정·네트워크 없음). HUD(순서 10) 뒤에 깔려 체력·탄약을 가리지 않습니다.
    /// - 피격: 화면 가장자리에 마른 핏자국이 번졌다가 사라짐 (Assets/4.Sprite/ScreenSplat, 무늬 2 x 2칸. 색과 결은 아래 피 테두리에서 가져옴).
    ///   체력과 상관없이 피 테두리도 함께 번쩍였다가 옅어짐.
    /// - 체력이 낮음: 피 테두리(Assets/Screen Damage 의 Bloody Frame)가 짙어지고, 위험하면 맥박처럼 뜀.
    /// Screen Damage 의 ScreenDamage 스크립트는 체력·자동 회복을 스스로 갖고 있어 쓰지 않고 그림만 씁니다 (체력은 서버 값).
    /// </summary>
    sealed class BloodScreen : MonoBehaviour
    {
        const int SortingOrder = 5, SplatCount = 8, MinPerHit = 2, MaxPerHit = 4;
        /// <summary>테두리가 보이기 시작하는 체력 비율, 가장 짙고 맥박이 뛰는 비율.</summary>
        internal const float LowShare = 0.4f, CriticalShare = 0.2f;
        const float FirstAlpha = 0.2f, FullAlpha = 0.75f, FrameSpeed = 1.6f, PulsePerSecond = 1.3f, PulseDepth = 0.3f;
        const float HitAlpha = 0.45f, HitMaxAlpha = 0.65f, HitFadeSpeed = 0.7f, MaxAlpha = 0.9f; // 피격 테두리: 약한 피격, 큰 피격, 초당 옅어짐, 낮은 체력과 겹칠 때 상한
        const float PopSeconds = 0.05f, HoldSeconds = 0.5f, FadeSeconds = 0.9f, Slide = 0.015f; // Slide: 화면 높이 대비
        const float SplatAlpha = 0.95f; // 색은 그림에 있음

        struct Splat
        {
            public RawImage Image;
            public float At, Size;
            public Vector2 Anchor;
        }

        readonly Splat[] _splats = new Splat[SplatCount];
        RawImage _frame;
        Canvas _canvas;
        int _next;
        float _alpha, _hit, _steppedAt;
        bool _right;

        /// <summary>지금 보이는 핏자국 수와 테두리 진하기 (테스트용).</summary>
        internal int Shown { get; private set; }
        internal float Frame => _frame.color.a;

        /// <summary>그림이 연결돼 있지 않으면 null.</summary>
        internal static BloodScreen Create(Transform parent)
        {
            var assets = BattleAssets.Get;
            if (!assets.bloodFrame || !assets.bloodSplat) return null;
            var screen = new GameObject("BloodScreen").AddComponent<BloodScreen>();
            screen.transform.SetParent(parent, false);
            screen._canvas = screen.gameObject.AddComponent<Canvas>();
            screen._canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            screen._canvas.sortingOrder = SortingOrder;
            screen._frame = screen.Picture("Frame", assets.bloodFrame);
            screen._frame.rectTransform.anchorMin = Vector2.zero;
            screen._frame.rectTransform.anchorMax = Vector2.one;
            screen._frame.rectTransform.sizeDelta = Vector2.zero;
            screen._frame.color = Color.clear;
            for (int i = 0; i < SplatCount; i++) screen._splats[i].Image = screen.Picture("Splat", assets.bloodSplat);
            screen.Clear();
            return screen;
        }

        RawImage Picture(string title, Texture texture)
        {
            var image = new GameObject(title).AddComponent<RawImage>();
            image.transform.SetParent(transform, false);
            image.texture = texture;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>피격 한 번. share: 최대 체력 대비 받은 피해 (클수록 여러 방울).</summary>
        internal void Splash(float share, float now)
        {
            _hit = Mathf.Max(_hit, Mathf.Min(HitAlpha + share, HitMaxAlpha)); // 연속 피격은 더하지 않고 다시 짙어짐
            var count = Mathf.Clamp(MinPerHit + (int)(share * 10f), MinPerHit, MaxPerHit);
            for (int i = 0; i < count; i++)
            {
                ref var splat = ref _splats[_next];
                _next = (_next + 1) % SplatCount; // 모자라면 가장 오래된 것부터 다시 씀
                _right = !_right;
                // 캐릭터가 있는 화면 가운데는 비움
                var x = Random.Range(0.01f, 0.13f);
                splat.Anchor = new Vector2(_right ? 1f - x : x, Random.Range(0.06f, 0.94f));
                splat.At = now;
                splat.Size = Random.Range(0.48f, 0.78f);
                splat.Image.uvRect = new Rect(Random.Range(0, 2) * 0.5f, Random.Range(0, 2) * 0.5f, 0.5f, 0.5f);
                splat.Image.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0, 360));
            }
        }

        /// <summary>한 프레임. hp: 최대 체력 대비 지금 체력.</summary>
        internal void Step(float hp, bool visible, float now)
        {
            _canvas.enabled = visible;
            var seconds = Mathf.Clamp(now - _steppedAt, 0f, 0.1f);
            _steppedAt = now;
            _alpha = Mathf.MoveTowards(_alpha, FrameAlpha(hp), FrameSpeed * seconds);
            var pulse = hp > 0f && hp <= CriticalShare ? 1f - PulseDepth * (0.5f - 0.5f * Mathf.Cos(now * PulsePerSecond * 2f * Mathf.PI)) : 1f;
            _hit = Mathf.MoveTowards(_hit, 0f, HitFadeSpeed * seconds);
            _frame.color = new Color(1f, 1f, 1f, Mathf.Min(_alpha * pulse + _hit, MaxAlpha));
            _frame.enabled = _alpha + _hit > 0f;

            var height = ((RectTransform)transform).rect.height;
            Shown = 0;
            for (int i = 0; i < SplatCount; i++)
            {
                var splat = _splats[i];
                var t = now - splat.At;
                var on = t >= 0f && t < HoldSeconds + FadeSeconds;
                if (splat.Image.enabled != on) splat.Image.enabled = on;
                if (!on) continue;
                Shown++;
                var gone = Mathf.Clamp01((t - HoldSeconds) / FadeSeconds);
                var rect = splat.Image.rectTransform;
                rect.anchorMin = rect.anchorMax = new Vector2(splat.Anchor.x, splat.Anchor.y - Slide * gone * gone);
                rect.sizeDelta = Vector2.one * (height * splat.Size * Mathf.Lerp(0.9f, 1f, t / PopSeconds));
                splat.Image.color = new Color(1f, 1f, 1f, SplatAlpha * (1f - Mathf.SmoothStep(0f, 1f, gone)));
            }
        }

        /// <summary>체력 비율에 맞는 테두리 진하기.</summary>
        internal static float FrameAlpha(float hp) =>
            hp > LowShare ? 0f : Mathf.Lerp(FullAlpha, FirstAlpha, (hp - CriticalShare) / (LowShare - CriticalShare));

        internal void Clear()
        {
            _alpha = _hit = 0f;
            for (int i = 0; i < SplatCount; i++)
            {
                _splats[i].At = float.NegativeInfinity;
                _splats[i].Image.enabled = false;
            }
        }
    }
}
