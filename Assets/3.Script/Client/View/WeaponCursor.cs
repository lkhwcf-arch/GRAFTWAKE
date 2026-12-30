using System;
using N3.Client.Testing;
using UnityEngine;
using UnityEngine.InputSystem;

namespace N3.Client.View
{
    /// <summary>
    /// 손에 든 무기에 맞는 조준 커서를 마우스 위치에 그립니다. 그림은 2.Model/Prefabs/UI/GRAFTWAKE_CursorParts 의 조각들이고,
    /// Kick() 을 부르면 조각이 잠깐 벌어집니다. 맨손이거나 맞는 커서가 없으면 기본 커서를 씁니다.
    /// 조각 그림(수 px)을 그대로 키우면 계단이 지므로, 그림을 한 번 읽어 막대·점·호 모양과 색만 뽑고 화면 해상도로 다시 그립니다 (해상도가 바뀔 때만).
    /// 모양을 못 뽑은 조각은 원래 그림을 그대로 그립니다.
    /// </summary>
    public sealed class WeaponCursor : MonoBehaviour
    {
        [Serializable]
        public sealed class Part
        {
            public Texture2D image;
            [Tooltip("벌어질 때 움직이는 방향 (오른쪽, 아래).")]
            public Vector2 push;

            [NonSerialized] internal bool analyzed;
            [NonSerialized] internal Shape shape;
            [NonSerialized] internal Texture2D mask; // 화면 픽셀 1:1, 흰색 + 덮임 알파
            [NonSerialized] internal RectInt area;   // 조준점 기준 mask 자리 (GUI 좌표)
        }

        [Serializable]
        public sealed class Style
        {
            public PlayerWeapons.Kind kind;
            [Tooltip("그림에서 조준점의 위치 (왼쪽 위부터, 픽셀).")]
            public Vector2 center;
            [Tooltip("1080p 에서 그림 1픽셀을 몇 픽셀로 그릴지.")]
            public float scale = 2f;
            public Part[] parts;

            [NonSerialized] internal int builtFor;
        }

        internal enum Form { None, Bar, Dot, Arc }

        /// <summary>조각 그림에서 뽑은 모양. 길이는 그림 픽셀, 위치는 조준점 기준 (y 아래로).</summary>
        internal struct Shape
        {
            public Form form;
            public Vector2 at, half;          // 막대: 중심·반 크기, 점: 중심·(반지름, -)
            public float radius, width;       // 호: 반지름·두께
            public float angle, span;         // 호: 가운데 각·반 폭 (라디안)
            public Vector2 min, max;          // 그림에서 칠해진 영역
            public Color tint;
        }

        static readonly Color Shadow = new Color(0f, 0f, 0f, 0.7f); // 밝은 바닥에서도 보이게
        const float KickPixels = 4f;        // 그림 픽셀 기준
        const float KickSeconds = 0.15f;
        const float MaxLine = 6f;           // 1080p 에서 선 두께 상한 (소총 막대 2px × 3.5 = 7 → 6)

        [SerializeField] PlayerWeapons weapons;
        [SerializeField] Style[] styles = Array.Empty<Style>();

        float _kick;

        /// <summary>LAN 전투: 씬의 캐릭터 대신 내 캐릭터의 무기를 봅니다.</summary>
        internal void Follow(PlayerWeapons target) => weapons = target;

        /// <summary>발사·휘두르기 순간에 부릅니다.</summary>
        public void Kick() => _kick = 1f;

        Style Current
        {
            get
            {
                if (weapons == null || Mouse.current == null) return null;
                foreach (var style in styles) // 매 프레임 람다 할당 없이
                    if (style.kind == weapons.Armed) return style;
                return null;
            }
        }

        void Update()
        {
            _kick = Mathf.MoveTowards(_kick, 0f, Time.unscaledDeltaTime / KickSeconds);
            var style = Current;
            Cursor.visible = style == null;
            if (style != null && style.builtFor != Screen.height) Build(style, Screen.height);
        }

        void Awake() => useGUILayout = false; // GUILayout 을 쓰지 않음: 매 프레임 배치 단계 생략

        void OnDisable() => Cursor.visible = true;

        void OnDestroy()
        {
            foreach (var style in styles)
                foreach (var part in style.parts)
                    if (part.mask) Destroy(part.mask);
        }

        /// <summary>그림 1픽셀의 화면 픽셀 수 (원래 그림 그대로 그릴 때). 1080p 기준 style.scale 에 비례하되, 확대일 때는 정수배로 맞춰 픽셀이 고르게.</summary>
        internal static float Scale(float styleScale, int screenHeight)
        {
            var raw = styleScale * screenHeight / 1080f;
            return raw >= 1f ? Mathf.Round(raw) : raw;
        }

        /// <summary>조각 하나의 화면 사각형 (GUI 좌표). 위치·크기를 정수 픽셀에 맞춰 텍스처가 반 픽셀에 걸려 흐려지지 않게. 조준점은 마우스에서 0.5픽셀 안.</summary>
        internal static Rect Place(Vector2 mouse, Vector2 center, Vector2 size, Vector2 push, float scale)
        {
            var origin = mouse + (push - center) * scale;
            return new Rect(Mathf.Round(origin.x), Mathf.Round(origin.y), Mathf.Round(size.x * scale), Mathf.Round(size.y * scale));
        }

        void Build(Style style, int height)
        {
            style.builtFor = height;
            var scale = style.scale * height / 1080f; // 다시 그리므로 정수배로 맞출 필요 없음
            foreach (var part in style.parts)
            {
                if (part.mask) Destroy(part.mask);
                part.mask = null;
                if (!part.image) continue;
                if (!part.analyzed)
                {
                    part.analyzed = true;
                    part.shape = Analyze(Pixels(part.image), part.image.width, part.image.height, style.center);
                }
                if (part.shape.form == Form.None) continue;
                var pixels = Mask(part.shape, scale, MaxLine * height / 1080f, out part.area);
                part.mask = new Texture2D(part.area.width, part.area.height, TextureFormat.RGBA32, false)
                    { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
                part.mask.SetPixels32(pixels);
                part.mask.Apply(false, true);
            }
        }

        // 읽기 꺼진 그림도 한 번만 GPU 에서 복사해 읽음 (에셋 설정은 그대로)
        static Color32[] Pixels(Texture2D image)
        {
            if (image.isReadable) return image.GetPixels32();
            var rt = RenderTexture.GetTemporary(image.width, image.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var was = RenderTexture.active;
            Graphics.Blit(image, rt);
            RenderTexture.active = rt;
            var copy = new Texture2D(image.width, image.height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, image.width, image.height), 0, 0);
            RenderTexture.active = was;
            RenderTexture.ReleaseTemporary(rt);
            var pixels = copy.GetPixels32();
            Destroy(copy);
            return pixels;
        }

        /// <summary>
        /// 칠해진 픽셀로 모양을 고릅니다: 조준점에 걸치면 점, 가늘거나 영역을 거의 채우면 막대, 아니면 조준점 둘레의 호.
        /// pixels 는 GetPixels32 순서 (아래 줄부터), center 는 왼쪽 위 기준.
        /// </summary>
        internal static Shape Analyze(Color32[] pixels, int width, int height, Vector2 center)
        {
            const byte Solid = 40; // 알파 0.16 미만은 번짐으로 봄 (소총 조각 가장자리 줄이 알파 ~35)
            float sum = 0f, maxA = 0f, dist = 0f, cos = 0f, sin = 0f;
            var rgb = Vector3.zero;
            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            for (int row = 0; row < height; row++)
                for (int x = 0; x < width; x++)
                {
                    var c = pixels[row * width + x];
                    if (c.a < Solid) continue;
                    var a = c.a / 255f;
                    var p = new Vector2(x + 0.5f, height - 1 - row + 0.5f) - center;
                    sum += a;
                    maxA = Mathf.Max(maxA, a);
                    rgb += new Vector3(c.r, c.g, c.b) * (a / 255f);
                    min = Vector2.Min(min, p - Vector2.one * 0.5f);
                    max = Vector2.Max(max, p + Vector2.one * 0.5f);
                    dist += p.magnitude * a;
                    cos += Mathf.Cos(Mathf.Atan2(p.y, p.x)) * a;
                    sin += Mathf.Sin(Mathf.Atan2(p.y, p.x)) * a;
                }
            var shape = new Shape { min = min, max = max };
            if (sum <= 0f) return shape;
            rgb /= sum;
            shape.tint = new Color(rgb.x, rgb.y, rgb.z, maxA);
            shape.at = (min + max) * 0.5f;
            var size = max - min;
            if (min.x <= 1f && min.y <= 1f && max.x >= -1f && max.y >= -1f) // 조준점에서 1px 안
            {
                shape.form = Form.Dot;
                shape.half = Vector2.one * Mathf.Max(size.x, size.y) * 0.5f;
            }
            else if (Mathf.Min(size.x, size.y) <= 3f || sum / maxA >= 0.75f * size.x * size.y) // 3px 이하로 가늘면 반투명 가장자리가 있어도 막대
            {
                shape.form = Form.Bar;
                shape.half = size * 0.5f;
            }
            else
            {
                shape.form = Form.Arc;
                shape.radius = dist / sum;
                shape.angle = Mathf.Atan2(sin, cos);
                for (int row = 0; row < height; row++)
                    for (int x = 0; x < width; x++)
                    {
                        if (pixels[row * width + x].a < Solid) continue;
                        var p = new Vector2(x + 0.5f, height - 1 - row + 0.5f) - center;
                        shape.span = Mathf.Max(shape.span, Mathf.Abs(Mathf.DeltaAngle(shape.angle * Mathf.Rad2Deg, Mathf.Atan2(p.y, p.x) * Mathf.Rad2Deg)) * Mathf.Deg2Rad);
                    }
                shape.span += 0.5f / shape.radius; // 끝 픽셀의 절반
                shape.width = sum / maxA / (2f * shape.span * shape.radius); // 넓이 / 길이
            }
            return shape;
        }

        /// <summary>모양을 화면 배율 scale 로 그린 덮임 마스크 (아래 줄부터). area 는 조준점 기준 자리. 막대는 정수 픽셀 경계로, 점·호는 가장자리만 부드럽게.</summary>
        internal static Color32[] Mask(in Shape shape, float scale, float maxLine, out RectInt area)
        {
            var x0 = Mathf.FloorToInt(shape.min.x * scale) - 2;
            var y0 = Mathf.FloorToInt(shape.min.y * scale) - 2;
            area = new RectInt(x0, y0, Mathf.CeilToInt(shape.max.x * scale) + 2 - x0, Mathf.CeilToInt(shape.max.y * scale) + 2 - y0);
            var bar = new Rect();
            if (shape.form == Form.Bar)
            {
                var half = shape.half * scale;
                if (half.x < half.y) half.x = Mathf.Min(half.x, maxLine * 0.5f);
                else half.y = Mathf.Min(half.y, maxLine * 0.5f);
                var c = shape.at * scale;
                var bx = Mathf.Round(c.x - half.x);
                var by = Mathf.Round(c.y - half.y);
                bar = Rect.MinMaxRect(bx, by, Mathf.Max(bx + 1f, Mathf.Round(c.x + half.x)), Mathf.Max(by + 1f, Mathf.Round(c.y + half.y)));
            }
            var pixels = new Color32[area.width * area.height];
            for (int row = 0; row < area.height; row++)
                for (int x = 0; x < area.width; x++)
                {
                    var p = new Vector2(x0 + x + 0.5f, y0 + area.height - 1 - row + 0.5f);
                    float edge; // 모양 밖으로의 거리 (안은 음수)
                    switch (shape.form)
                    {
                        case Form.Bar:
                            edge = Mathf.Max(Mathf.Max(bar.xMin - p.x, p.x - bar.xMax), Mathf.Max(bar.yMin - p.y, p.y - bar.yMax));
                            break;
                        case Form.Dot:
                            edge = (p - shape.at * scale).magnitude - shape.half.x * scale;
                            break;
                        default:
                            var r = p.magnitude;
                            var ring = Mathf.Abs(r - shape.radius * scale) - Mathf.Min(shape.width * scale, maxLine) * 0.5f;
                            var off = Mathf.Abs(Mathf.DeltaAngle(shape.angle * Mathf.Rad2Deg, Mathf.Atan2(p.y, p.x) * Mathf.Rad2Deg)) * Mathf.Deg2Rad - shape.span;
                            edge = Mathf.Max(ring, r * Mathf.Sin(Mathf.Clamp(off, -Mathf.PI * 0.5f, Mathf.PI * 0.5f)));
                            break;
                    }
                    pixels[row * area.width + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - edge) * 255f));
                }
            return pixels;
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            var style = Current;
            if (style == null) return;
            GUI.depth = -100; // 다른 화면 표시보다 위
            var mouse = Mouse.current.position.ReadValue();
            var at = new Vector2(mouse.x, Screen.height - mouse.y);
            var aim = new Vector2(Mathf.Round(at.x), Mathf.Round(at.y));
            var raw = style.scale * Screen.height / 1080f;
            var scale = Scale(style.scale, Screen.height);
            var shadow = Vector2.one * Mathf.Max(1f, Mathf.Round(Screen.height / 540f));
            foreach (var part in style.parts)
            {
                if (!part.image) continue;
                Rect rect;
                Texture texture;
                Color tint;
                if (part.mask && style.builtFor == Screen.height)
                {
                    var kick = part.push * (_kick * KickPixels * raw);
                    rect = new Rect(aim.x + part.area.x + Mathf.Round(kick.x), aim.y + part.area.y + Mathf.Round(kick.y), part.area.width, part.area.height);
                    texture = part.mask;
                    tint = part.shape.tint;
                }
                else
                {
                    rect = Place(at, style.center, new Vector2(part.image.width, part.image.height), part.push * (_kick * KickPixels), scale);
                    texture = part.image;
                    tint = Color.white;
                }
                var below = rect;
                below.position += shadow;
                GUI.color = new Color(0f, 0f, 0f, Shadow.a * tint.a);
                GUI.DrawTexture(below, texture);
                GUI.color = tint;
                GUI.DrawTexture(rect, texture);
                GUI.DrawTexture(rect, texture); // 조각이 반투명이라 두 번 겹쳐 또렷하게
            }
            GUI.color = Color.white;
        }
    }
}
