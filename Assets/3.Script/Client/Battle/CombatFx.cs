using System.Collections.Generic;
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
        internal const float PoolScale = 1.5f;
        static readonly System.Random Rng = new System.Random(); // 연출 전용: UnityEngine.Random(1인 스폰·지연 판정)을 건드리지 않음
        // 피 자국 풀: 오래 쓴 것이 앞. 만료된 것은 꺼 두었다가 재사용하고, 다 쓰고 있으면 가장 오래된 것을 옮겨 씀 (모두 MaxDecals 개 이하)
        static readonly List<BloodDecal> Decals = new List<BloodDecal>();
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

        /// <summary>바닥에만 피 자국 (벽·몸에는 없음): 크게 키운 본 자국 + 주변 진한 웅덩이(BloodSplash) 흩뿌림 (splash 3, 아니면 2 — 맞기만 해도 고인 피). 각자 바닥을 따로 찾고, MaxDecals 개를 넘으면 오래된 것부터 재사용. tint 알파 0(기본)이면 재질 색 그대로.</summary>
        internal static void Blood(Vector3 at, float size, bool splash, float seconds, Color32 tint = default)
        {
            Place(at, size * PoolScale, splash, seconds, tint);
            for (int i = splash ? 3 : 2; i > 0; i--)
            {
                var angle = (float)(Rng.NextDouble() * Mathf.PI * 2f);
                var reach = size * (0.45f + 0.35f * (float)Rng.NextDouble());
                Place(at + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * reach, size * 0.6f, true, seconds, tint);
            }
        }

        // 바닥을 못 찾으면(심연 위) 생략
        static void Place(Vector3 at, float size, bool splash, float seconds, Color32 tint)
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
            var decal = TakeDecal();
            var n = hit.normal;
            // 0.04: 바닥 콜라이더가 보이는 바닥 메시보다 살짝 낮아도 깊이 테스트에 묻히지 않게 (테스트 허용 0.1 안)
            decal.transform.SetPositionAndRotation(hit.point + n * 0.04f,
                Quaternion.LookRotation(-n, Mathf.Abs(n.z) < 0.9f ? Vector3.forward : Vector3.right) * Quaternion.Euler(0f, 0f, (float)Rng.NextDouble() * 360f));
            decal.transform.localScale = Vector3.one * size;
            decal.Restart(material, seconds, tint.a == 0 ? (Color32)material.color : tint);
        }

        /// <summary>쓸 피 자국 하나 (풀 맨 뒤로 옮김). 씬 정리·직접 지운 것은 먼저 빼고, 꺼진 것 → 새로 → 가장 오래된 것 순.</summary>
        static BloodDecal TakeDecal()
        {
            Decals.RemoveAll(d => !d);
            var decal = Decals.Find(d => !d.gameObject.activeSelf);
            if (!decal && Decals.Count >= MaxDecals) decal = Decals[0];
            if (decal) Decals.Remove(decal);
            else
            {
                var go = new GameObject("Blood", typeof(MeshFilter), typeof(MeshRenderer));
                go.GetComponent<MeshFilter>().sharedMesh = _quad;
                var renderer = go.GetComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                decal = go.AddComponent<BloodDecal>();
            }
            Decals.Add(decal);
            return decal;
        }

        internal static int DecalCount => Decals.Count;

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

        /// <summary>1-1 동안 다음 방(1-2)의 모습만 숨깁니다. 콜라이더·로직·enabled 는 그대로 (forceRenderingOff). 원래 숨겨 둔 것은 건드리지 않음. (StageDressing)</summary>
        internal static List<Renderer> HideNextArea(Scene scene) => StageDressing.Hide(StageDressing.NextAreaRoots(StageDressing.Walk(scene)));

        /// <summary>HideNextArea 로 숨긴 것을 되돌립니다. 여러 번 불러도 됨.</summary>
        internal static void ShowNextArea(List<Renderer> hidden) => StageDressing.Show(hidden);

        /// <summary>심연 안개 평면 위에 열기 평면 하나 (씬에 하나만). 안개가 없는 씬이면 생략.</summary>
        internal static void Haze(Scene scene) => StageDressing.Haze(StageDressing.Walk(scene));
    }

    /// <summary>바닥 피 자국: 절반 동안 그대로, 나머지 절반 동안 흐려지다 꺼짐 (CombatFx 풀이 재사용).</summary>
    sealed class BloodDecal : MonoBehaviour
    {
        static readonly int ColorId = Shader.PropertyToID("_Color");
        internal float Seconds = 6f;
        float _age;
        MaterialPropertyBlock _block;
        Renderer _renderer;
        Color32 _tint;

        /// <summary>처음부터 다시: 재질·수명을 바꾸고 흐림을 지운 뒤 켬.</summary>
        internal void Restart(Material material, float seconds, Color32 tint)
        {
            if (!_renderer) _renderer = GetComponent<Renderer>();
            _renderer.sharedMaterial = material;
            _tint = tint;
            _block ??= new MaterialPropertyBlock();
            _block.SetColor(ColorId, tint);
            _renderer.SetPropertyBlock(_block);
            Seconds = seconds;
            _age = 0f;
            gameObject.SetActive(true);
        }

        void Update()
        {
            _age += Time.deltaTime;
            var fade = 1f - Mathf.Clamp01((_age - Seconds * 0.5f) / (Seconds * 0.5f));
            if (fade <= 0f)
            {
                gameObject.SetActive(false);
                return;
            }
            if (fade >= 1f) return;
            var color = _tint;
            color.a = (byte)(color.a * fade);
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
        static readonly List<Renderer> Found = new List<Renderer>();
        static readonly List<Material> Current = new List<Material>();

        // 렌더러별 원래 재질과 끝에 붉은 재질을 붙인 배열. 다음 피격에 렌더러·재질이 그대로면 배열을 재사용
        sealed class Entry
        {
            public Renderer Renderer;
            public Material[] Original, Flashed;
            public bool Had;
        }

        readonly List<Entry> _entries = new List<Entry>();
        int _count;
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
                GetComponentsInChildren(Found);
                _count = 0;
                foreach (var r in Found)
                {
                    if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                    if (r.GetComponentInParent<Light>(true)) continue; // 조명에 딸린 것(플레이어 스포트라이트 빛기둥)은 몸이 아님
                    if (_count == _entries.Count) _entries.Add(new Entry());
                    var entry = _entries[_count++];
                    r.GetPropertyBlock(_block);
                    entry.Had = !_block.isEmpty;
                    r.GetSharedMaterials(Current);
                    if (entry.Renderer != r || !Same(entry.Original, Current) || entry.Flashed[Current.Count] != _flash)
                    {
                        entry.Renderer = r;
                        entry.Original = Current.ToArray();
                        entry.Flashed = new Material[Current.Count + 1];
                        Current.CopyTo(entry.Flashed);
                        entry.Flashed[Current.Count] = _flash;
                    }
                    r.sharedMaterials = entry.Flashed;
                }
                Found.Clear();
                Current.Clear();
                _on = true;
            }
            _left = Seconds;
            enabled = true;
            Paint();
        }

        static bool Same(Material[] cached, List<Material> current)
        {
            if (cached == null || cached.Length != current.Count) return false;
            for (int i = 0; i < cached.Length; i++)
                if (cached[i] != current[i]) return false;
            return true;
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
            for (int i = 0; i < _count; i++)
            {
                var r = _entries[i].Renderer;
                if (!r) continue;
                r.GetPropertyBlock(_block);
                _block.SetFloat(AmountId, amount);
                r.SetPropertyBlock(_block);
            }
        }

        internal void End()
        {
            if (!_on) return;
            _on = false;
            enabled = false;
            for (int i = 0; i < _count; i++)
            {
                var entry = _entries[i];
                var r = entry.Renderer;
                if (!r) continue;
                r.sharedMaterials = entry.Original;
                if (entry.Had)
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
