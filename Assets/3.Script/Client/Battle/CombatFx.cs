using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace N3.Client.Battle
{
    /// <summary>
    /// 전투 화면 연출 (클라이언트만, 판정·네트워크 없음): 바닥 피 자국, 화면 피, 다음 방 가리기, 심연 열기.
    /// 피 텍스처(Resources/CombatFX/BloodSplash·BloodDrops)는 흑백이라 빨강 채널을 투명도로 씁니다 (BloodMask.shader).
    /// </summary>
    static class CombatFx
    {
        internal const int MaxDecals = 64;
        internal const float PoolScale = 1.35f;
        static readonly System.Random Rng = new System.Random(); // 연출 전용: UnityEngine.Random(1인 스폰·지연 판정)을 건드리지 않음
        const string HazeName = "GW_Stage1_HeatHaze", MistName = "GW_Stage1_AbyssMist";
        const float HazeLift = 0.9f; // 심연 안개 평면 위. 바닥(덱)보다 낮아 바닥이 있는 곳에서는 가려짐
        static readonly string[] NextArea = { "GW_Stage1_1_2", "GW_Stage1_1_2_to_2_1_Lift" };
        static readonly Queue<GameObject> Decals = new Queue<GameObject>();
        static Material _splash, _drops, _screen;
        static Mesh _quad;

        static Material Mask(string texture, CompareFunction zTest)
        {
            var shader = Shader.Find("GRAFTWAKE/Blood Mask");
            var image = Resources.Load<Texture2D>("CombatFX/" + texture);
            if (!shader || !image) return null;
            var material = new Material(shader) { mainTexture = image };
            material.SetFloat("_ZTest", (float)zTest);
            return material;
        }

        /// <summary>바닥에만 피 자국 (벽·몸에는 없음): 크게 키운 본 자국 + 주변 진한 웅덩이(BloodSplash) 흩뿌림 (splash 3, 아니면 2 — 맞기만 해도 고인 피). 각자 바닥을 따로 찾고, 오래된 것부터 지워 MaxDecals 개까지.</summary>
        internal static void Blood(Vector3 at, float size, bool splash, float seconds)
        {
            Place(at, size * PoolScale, splash, seconds);
            for (int i = splash ? 3 : 2; i > 0; i--)
            {
                var angle = (float)(Rng.NextDouble() * Mathf.PI * 2f);
                var reach = size * (0.45f + 0.35f * (float)Rng.NextDouble());
                Place(at + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * reach, size * 0.6f, true, seconds);
            }
        }

        // 바닥을 못 찾으면(심연 위) 생략
        static void Place(Vector3 at, float size, bool splash, float seconds)
        {
            if (!Physics.Raycast(at + Vector3.up, Vector3.down, out var hit, 3f, BattleMath.CoverMask, QueryTriggerInteraction.Ignore) || hit.normal.y < 0.7f) return;
            if (splash && !_splash) _splash = Mask("BloodSplash", CompareFunction.LessEqual);
            if (!splash && !_drops) _drops = Mask("BloodDrops", CompareFunction.LessEqual);
            var material = splash ? _splash : _drops;
            if (!material) return;
            if (!_quad)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _quad = quad.GetComponent<MeshFilter>().sharedMesh;
                Object.DestroyImmediate(quad); // 방금 만든 임시 물체: 편집 모드 테스트에서도 지움
            }
            var go = new GameObject("Blood", typeof(MeshFilter), typeof(MeshRenderer));
            var n = hit.normal;
            go.transform.SetPositionAndRotation(hit.point + n * 0.02f,
                Quaternion.LookRotation(-n, Mathf.Abs(n.z) < 0.9f ? Vector3.forward : Vector3.right) * Quaternion.Euler(0f, 0f, (float)Rng.NextDouble() * 360f));
            go.transform.localScale = Vector3.one * size;
            go.GetComponent<MeshFilter>().sharedMesh = _quad;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.AddComponent<BloodDecal>().Seconds = seconds;
            Decals.Enqueue(go);
            while (Decals.Count > MaxDecals)
            {
                var old = Decals.Dequeue();
                if (old) Object.Destroy(old);
            }
        }

        /// <summary>화면 가장자리 피 (OnGUI Repaint 에서). share 1 → 0.</summary>
        internal static void ScreenBlood(Rect screen, float share, bool flip)
        {
            if (!_screen)
            {
                _screen = Mask("BloodSplash", CompareFunction.Always);
                if (!_screen) return;
                _screen.color = new Color(0.95f, 0.04f, 0.03f, 0.85f);
                _screen.SetFloat("_Edge", 1f);
            }
            Graphics.DrawTexture(screen, _screen.mainTexture, new Rect(flip ? 1f : 0f, 0f, flip ? -1f : 1f, 1f), 0, 0, 0, 0, new Color(1f, 1f, 1f, share), _screen);
        }

        /// <summary>1-1 동안 다음 방(1-2)의 모습만 숨깁니다. 콜라이더·로직·enabled 는 그대로 (forceRenderingOff). 원래 숨겨 둔 것은 건드리지 않음.</summary>
        internal static List<Renderer> HideNextArea(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true))
                .Where(t => System.Array.IndexOf(NextArea, t.name) >= 0)
                .SelectMany(t => t.GetComponentsInChildren<Renderer>(true))
                .Where(r => !r.forceRenderingOff).Distinct()
                .Select(r => { r.forceRenderingOff = true; return r; }).ToList();

        /// <summary>HideNextArea 로 숨긴 것을 되돌립니다. 여러 번 불러도 됨.</summary>
        internal static void ShowNextArea(List<Renderer> hidden)
        {
            if (hidden == null) return;
            foreach (var r in hidden)
                if (r) r.forceRenderingOff = false;
            hidden.Clear();
        }

        /// <summary>심연 안개 평면 위에 열기 평면 하나 (씬에 하나만). 안개가 없는 씬이면 생략.</summary>
        internal static void Haze(Scene scene)
        {
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>()).ToArray();
            var mist = System.Array.Find(all, t => t.name == MistName);
            var shader = Shader.Find("GRAFTWAKE/Heat Haze");
            if (System.Array.Exists(all, t => t.name == HazeName) || !mist || !shader || !mist.TryGetComponent(out MeshFilter filter)) return;
            var go = new GameObject(HazeName, typeof(MeshFilter), typeof(MeshRenderer)) { layer = mist.gameObject.layer };
            go.transform.SetPositionAndRotation(mist.position + Vector3.up * HazeLift, mist.rotation);
            go.transform.localScale = mist.lossyScale;
            go.GetComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = new Material(shader);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }

    /// <summary>바닥 피 자국: 절반 동안 그대로, 나머지 절반 동안 흐려지다 사라짐.</summary>
    sealed class BloodDecal : MonoBehaviour
    {
        static readonly int ColorId = Shader.PropertyToID("_Color");
        internal float Seconds = 6f;
        float _age;
        MaterialPropertyBlock _block;
        Renderer _renderer;

        void Update()
        {
            _age += Time.deltaTime;
            var fade = 1f - Mathf.Clamp01((_age - Seconds * 0.5f) / (Seconds * 0.5f));
            if (fade <= 0f)
            {
                Destroy(gameObject);
                return;
            }
            if (fade >= 1f) return;
            if (_block == null)
            {
                _block = new MaterialPropertyBlock();
                _renderer = GetComponent<Renderer>();
            }
            var color = _renderer.sharedMaterial.color;
            color.a *= fade;
            _block.SetColor(ColorId, color);
            _renderer.SetPropertyBlock(_block);
        }
    }

    /// <summary>
    /// 실제 HP 감소 때 몸 전체를 잠깐 붉게. 몸 셰이더와 상관없게 이 몸의 렌더러 재질 배열 끝에 붉은 더하기 재질(HitFlash.shader)을 잠깐 붙였다 떼고,
    /// 세기는 렌더러별 MaterialPropertyBlock 의 _FlashAmount 로만 바꿉니다. 공유 재질은 그대로, 원래 블록(레이저 몬스터 붉은 칠)은 유지.
    /// </summary>
    sealed class HitFlash : MonoBehaviour
    {
        internal const float Seconds = 0.2f, Peak = 1.6f;
        static readonly int AmountId = Shader.PropertyToID("_FlashAmount");
        static Material _flash;
        Renderer[] _renderers;
        Material[][] _original;
        bool[] _had;
        MaterialPropertyBlock _block;
        float _left;
        bool _on;

        internal static void Play(GameObject body)
        {
            if (!body.TryGetComponent(out HitFlash flash)) flash = body.AddComponent<HitFlash>();
            flash.Begin();
        }

        void Begin()
        {
            if (!_flash)
            {
                var shader = Shader.Find("GRAFTWAKE/Hit Flash");
                if (!shader) return;
                _flash = new Material(shader);
            }
            if (!_on)
            {
                // 붙을 때마다 다시 찾음 (무기 교체로 바뀐 렌더러 포함). 몸의 다른 재질·공유 재질은 그대로
                _block ??= new MaterialPropertyBlock();
                _renderers = GetComponentsInChildren<Renderer>().Where(r => r is MeshRenderer || r is SkinnedMeshRenderer).ToArray();
                _original = new Material[_renderers.Length][];
                _had = new bool[_renderers.Length];
                for (int i = 0; i < _renderers.Length; i++)
                {
                    var r = _renderers[i];
                    r.GetPropertyBlock(_block);
                    _had[i] = !_block.isEmpty;
                    _original[i] = r.sharedMaterials;
                    r.sharedMaterials = _original[i].Append(_flash).ToArray();
                }
                _on = true;
            }
            _left = Seconds;
            enabled = true;
            Paint();
        }

        void Update()
        {
            _left -= Time.unscaledDeltaTime;
            if (_left > 0f) Paint();
            else End();
        }

        void OnDisable() => End();

        // 맞는 순간 Peak 로 번쩍인 뒤 빠르게 꺼짐
        void Paint()
        {
            var t = 1f - _left / Seconds;
            var amount = Peak * (1f - t) * (1f - t);
            for (int i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (!r) continue;
                r.GetPropertyBlock(_block);
                _block.SetFloat(AmountId, amount);
                r.SetPropertyBlock(_block);
            }
        }

        void End()
        {
            if (!_on) return;
            _on = false;
            enabled = false;
            for (int i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (!r) continue;
                r.sharedMaterials = _original[i];
                if (_had[i])
                {
                    r.GetPropertyBlock(_block);
                    _block.SetFloat(AmountId, 0f);
                    r.SetPropertyBlock(_block);
                }
                else r.SetPropertyBlock(null);
            }
        }
    }
}
