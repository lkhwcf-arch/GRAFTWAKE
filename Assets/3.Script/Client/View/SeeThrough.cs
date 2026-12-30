using System.Collections.Generic;
using UnityEngine;

namespace N3.Client.View
{
    /// <summary>
    /// 카메라에 붙입니다. 카메라와 대상(플레이어) 사이를 가리는 높은 물체를 반투명하게 보이고, 벗어나면 원래 재질로 되돌립니다.
    /// 맵 메시에는 콜라이더가 없어 렌더러의 bounds로 판단합니다. 바닥·다리처럼 낮은 물체는 대상이 아닙니다.
    /// shortcut: 켜질 때 있던 렌더러만 봅니다. 전투 중에 큰 물체를 새로 만들게 되면 그때 목록에 더합니다.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class SeeThrough : MonoBehaviour
    {
        const float TallerThan = 1.75f;  // 대상 중심에서 물체 윗면까지 (미터). 다리 난간은 빼고 문·기둥은 넣는 값
        const float Margin = 0.75f;      // 대상 둘레로 이만큼 더 트이게 함 (미터)
        const float FadeSeconds = 0.2f;
        const int BoundsEvery = 8;       // 물체 자리는 이 프레임 수마다 한 번 다시 읽음 (움직이는 것은 문뿐이라 늦어도 티가 안 남)
        const float ClearAlpha = 0.25f;  // 가리는 물체의 반투명 정도 (0 투명 ~ 1 불투명)

        static readonly int Surface = Shader.PropertyToID("_Surface");
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        [SerializeField] Transform target;
        [Tooltip("반투명해진 물체의 안쪽 면이 겹쳐 보이지 않게 깊이만 먼저 그리는 재질")]
        [SerializeField] Material depthOnly;

        sealed class Occluder
        {
            public Renderer Renderer;
            public Material[] Solid, Clear; // Clear는 처음 가릴 때 만듦
            public Bounds Bounds;
            public float Shown = 1f;
        }

        readonly List<Occluder> _occluders = new List<Occluder>();
        int _turn;

        void OnEnable()
        {
            foreach (var renderer in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (target != null && renderer.transform.IsChildOf(target)) continue;
                var materials = renderer.sharedMaterials;
                // URP Lit 계열의 불투명 재질만
                if (System.Array.TrueForAll(materials, m => m != null && m.HasProperty(Surface) && m.HasProperty(BaseColor) && m.GetFloat(Surface) == 0f))
                    _occluders.Add(new Occluder { Renderer = renderer, Solid = materials, Bounds = renderer.bounds });
            }
        }

        void OnDisable()
        {
            foreach (var occluder in _occluders)
            {
                if (occluder.Clear == null) continue;
                if (occluder.Renderer != null) occluder.Renderer.sharedMaterials = occluder.Solid;
                foreach (var material in occluder.Clear)
                    if (material != depthOnly) Destroy(material);
            }
            _occluders.Clear();
        }

        void LateUpdate()
        {
            if (target == null) return;
            // 카메라→대상 선은 이 프레임 모든 물체에 같음: 한 번만 계산
            var camera = transform.position;
            var aim = target.position;
            var line = aim - camera;
            var length = line.magnitude;
            var flat = new Vector2(line.x, line.z).magnitude / length;
            var ray = new Ray(camera, line);
            _turn = (_turn + 1) % BoundsEvery;
            for (int i = 0; i < _occluders.Count; i++)
            {
                var occluder = _occluders[i];
                if (i % BoundsEvery == _turn && occluder.Renderer != null) occluder.Bounds = occluder.Renderer.bounds;
                var goal = Hides(occluder.Bounds, aim.y, ray, length, flat) ? ClearAlpha : 1f;
                if (goal != occluder.Shown && occluder.Renderer != null) Show(occluder, Mathf.MoveTowards(occluder.Shown, goal, Time.deltaTime / FadeSeconds));
            }
        }

        /// <summary>bounds가 camera에서 target을 보는 선을 (Margin만큼 넓게) 가리면 true. target 뒤에 있는 물체는 붙어 있어도 false.</summary>
        internal static bool Hides(Bounds bounds, Vector3 camera, Vector3 target)
        {
            var line = target - camera;
            var length = line.magnitude;
            return Hides(bounds, target.y, new Ray(camera, line), length, new Vector2(line.x, line.z).magnitude / length);
        }

        // ray·length·flat: 카메라→대상 선, 그 길이, 그중 수평 비율 (LateUpdate 가 프레임마다 한 번 계산)
        static bool Hides(Bounds bounds, float targetY, Ray ray, float length, float flat)
        {
            if (bounds.max.y < targetY + TallerThan || !(flat > 0.01f)) return false; // 바로 위에서 보거나 겹치면(NaN) 가리지 않음
            bounds.Expand(Margin * 2f);
            // 넓힌 만큼은 target 앞에서 빼야 뒤에 있는 물체가 걸리지 않음
            return bounds.IntersectRay(ray, out var distance) && distance < length - Margin / flat;
        }

        void Show(Occluder occluder, float shown)
        {
            if (occluder.Clear == null) occluder.Clear = MakeClear(occluder);
            if (occluder.Shown == 1f) occluder.Renderer.sharedMaterials = occluder.Clear;
            occluder.Shown = shown;
            if (shown == 1f)
            {
                occluder.Renderer.sharedMaterials = occluder.Solid;
                return;
            }
            for (int i = 0; i < occluder.Solid.Length; i++)
            {
                var color = occluder.Solid[i].GetColor(BaseColor);
                color.a *= shown;
                occluder.Clear[i].SetColor(BaseColor, color);
            }
        }

        Material[] MakeClear(Occluder occluder)
        {
            var clear = new List<Material>();
            foreach (var solid in occluder.Solid)
            {
                var material = new Material(solid) { renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent };
                // 키워드는 바꾸지 않음: 빌드에서 쓰지 않는 셰이더 변형은 빠지기 때문. 값만으로 알파가 적용됨
                material.SetFloat(Surface, 1f);
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                clear.Add(material);
            }
            // 재질 칸이 메시 조각보다 많으면 남는 재질은 마지막 조각에 덧그려짐. 조각이 하나일 때만 전체를 덮음
            if (clear.Count == 1 && depthOnly != null) clear.Add(depthOnly);
            return clear.ToArray();
        }
    }
}
