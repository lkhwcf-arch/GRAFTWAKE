using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.UI
{
    /// <summary>
    /// 전투 HUD 킬 숫자 뒤에서 도는 물결 고리 4겹. 매 프레임 점과 색만 다시 채웁니다 (이미지 없음).
    /// 50킬마다 단계가 올라 색이 바뀌고 커지며, 처치가 늘 때마다 한 번 튑니다. 200킬에서 물결이 가장 거셉니다.
    /// 크기는 RectTransform 320 x 216 기준으로 비례해 늘어납니다. 숫자보다 먼저 그려지게 계층에서 위에 둡니다.
    /// BattleHud가 SetKills·ResetKills로 연속 처치 수를 넣습니다.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class KillWave : MaskableGraphic
    {
        // 단계별 색: 0·50·100·150·200킬
        static readonly Color[] TierColors =
        {
            new Color32(226, 39, 61, 255), new Color32(255, 98, 32, 255), new Color32(255, 182, 48, 255),
            new Color32(219, 69, 255, 255), new Color32(255, 36, 109, 255),
        };
        const int KillsPerTier = 50, FullKills = 200; // FullKills: 물결 세기가 가득 차는 처치 수
        const float GrowthPerTier = 0.048f, KickGrowth = 0.074f; // 단계당 / 처치 반동 순간 커지는 비율
        const float BlendSeconds = 0.333f, KickFade = 7f; // 단계·색이 따라가는 시간, 반동이 줄어드는 빠르기
        const float BaseWidth = 320f, BaseHeight = 216f;
        const int Segments = 160, Rings = 4, Strips = 5; // Strips: 고리 단면 띠 수 (바깥 번짐·빛·선·빛·바깥 번짐)
        const int Across = Strips + 1; // 단면 꼭짓점 수

        // 둘레 각 a 의 배수각 sin·cos. 꼭짓점마다 하던 삼각함수를 덧셈정리로 바꿔 고리마다 12번만 계산
        struct Angle { public float C1, S1, C2, S2, C3, S3, C5, S5, C6, S6, C9, S9; }
        static readonly Angle[] Angles = BuildAngles();

        readonly Vector2[] _points = new Vector2[Segments];
        readonly Vector3[] _vertices = new Vector3[Rings * Segments * Across];
        readonly Color32[] _colors = new Color32[Rings * Segments * Across];
        Mesh _mesh; // 면 구성은 늘 같아 한 번만 만듦
        int _kills;
        float _stage, _phase, _kick, _strength; // _stage: 단계를 부드럽게 따라가는 값, _kick: 처치 반동 1 → 0, _strength: 물결 세기 0 ~ 1
        Color _tint;

        internal int Kills => _kills;
        int Tier => Mathf.Clamp(_kills / KillsPerTier, 0, TierColors.Length - 1);

        /// <summary>연속 처치 수를 바꿉니다. 늘면 한 번 튀고, 줄면 반동을 멈춥니다. 단계·색은 천천히 따라갑니다.</summary>
        internal void SetKills(int total)
        {
            total = Mathf.Max(0, total);
            if (total != _kills) _kick = total > _kills ? 1f : 0f;
            _kills = total;
            _strength = Mathf.Clamp01((float)_kills / FullKills);
        }

        /// <summary>반동·전환 없이 바로 맞춥니다 (처음, 미리보기 복귀, 콤보가 끊겼을 때).</summary>
        internal void ResetKills(int total = 0)
        {
            SetKills(total);
            _kick = 0f;
            _stage = Tier;
            _tint = TierColors[Tier];
            SetVerticesDirty();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            raycastTarget = false; // 장식이라 클릭을 막지 않음
            ResetKills(_kills);
        }

        void Update()
        {
            var dt = Time.deltaTime;
            if (!Application.isPlaying || dt <= 0f) return;
            var follow = 1f - Mathf.Exp(-dt / BlendSeconds);
            _stage = Mathf.Lerp(_stage, Tier, follow);
            _tint = Color.Lerp(_tint, TierColors[Tier], follow);
            _phase = Mathf.Repeat(_phase + dt * (2.25f + 3.25f * _strength), 20f * Mathf.PI); // 20π: 위상 배수(1.3·1.6·1.7)가 모두 한 바퀴 도는 주기
            _kick *= Mathf.Exp(-KickFade * dt);
            SetVerticesDirty();
        }

        protected override void OnDestroy()
        {
            if (Application.isPlaying) Destroy(_mesh);
            else DestroyImmediate(_mesh);
            base.OnDestroy();
        }

        // VertexHelper 는 쓰지 않는 채널까지 꼭짓점마다 복사해 느려서 메시에 직접 씀.
        // shortcut: 메시를 고치는 컴포넌트(Shadow·Outline 등 IMeshModifier)는 적용되지 않음. 붙이게 되면 OnPopulateMesh 로 되돌림
        protected override void UpdateGeometry()
        {
            var box = rectTransform.rect;
            var unit = Mathf.Min(box.width / BaseWidth, box.height / BaseHeight);
            var scale = unit * (1f + GrowthPerTier * _stage + KickGrowth * _kick);
            for (int ring = 0; ring < Rings; ring++)
            {
                PlaceRing(ring, box.center, scale);
                FillRing(ring, unit);
            }
            if (!_mesh) _mesh = BuildMesh();
            _mesh.SetVertices(_vertices);
            _mesh.SetColors(_colors);
            canvasRenderer.SetMesh(_mesh);
        }

        // 고리 하나의 둘레 점. 모양 수치는 디자인 원본 그대로 (가로 86, 세로 35, 기울기 -0.195)
        void PlaceRing(int ring, Vector2 center, float scale)
        {
            var swell = 1f + 1.35f * _strength + 0.65f * _kick;
            var ripple = 0.012f + 0.015f * _strength;
            var radius = 1f + 0.034f * (ring - 1.5f);
            var p = _phase - 0.33f * ring;
            // 각 항의 위상 쪽: sin(3a - 1.3p), sin(5a + 1.7p), cos(9a - (2p - 0.5ring)), sin(3a + (p + 0.5ring)), cos(6a - 1.6p)
            float c13 = Mathf.Cos(1.3f * p), s13 = Mathf.Sin(1.3f * p), c17 = Mathf.Cos(1.7f * p), s17 = Mathf.Sin(1.7f * p);
            float c20 = Mathf.Cos(2f * p - ring * 0.5f), s20 = Mathf.Sin(2f * p - ring * 0.5f);
            float c10 = Mathf.Cos(p + ring * 0.5f), s10 = Mathf.Sin(p + ring * 0.5f);
            float c16 = Mathf.Cos(1.6f * p), s16 = Mathf.Sin(1.6f * p);
            for (int i = 0; i < Segments; i++)
            {
                var a = Angles[i];
                var r = radius + swell * (0.058f * (a.S3 * c13 - a.C3 * s13) + 0.033f * (a.S5 * c17 + a.C5 * s17) + ripple * (a.C9 * c20 + a.S9 * s20));
                var x = 86f * r * a.C1;
                var y = 35f * r * a.S1 - 0.195f * x + swell * (5f * (a.S3 * c10 + a.C3 * s10) + 2.2f * (a.C6 * c16 + a.S6 * s16));
                _points[i] = center + scale * new Vector2(x, -y);
            }
        }

        // 둘레를 따라 도는 밝은 띠가 있는 선. 단면은 꼭짓점 6개: 바깥 번짐 - 빛 - 선 - 선 - 빛 - 바깥 번짐
        void FillRing(int ring, float unit)
        {
            var main = ring == 1; // 둘째 고리가 주 선
            var half = main ? 0.65f : 0.4f;
            var lineAlpha = _tint.a * color.a * (main ? 1f : 0.73f);
            var glowColor = _tint * color;
            var n = _phase - ring * 0.5f; // 밝은 띠 cos(2a - n)
            float cn = Mathf.Cos(n), sn = Mathf.Sin(n);
            var clear = glowColor;
            clear.a = 0f;
            Color32 fade = clear;
            var at = ring * Segments * Across;
            for (int i = 0; i < Segments; i++)
            {
                var along = (_points[(i + 1) % Segments] - _points[(i + Segments - 1) % Segments]).normalized;
                var normal = new Vector2(-along.y, along.x) * unit;
                var band = 0.5f + 0.5f * (Angles[i].C2 * cn + Angles[i].S2 * sn);
                band *= band;
                var line = Color.Lerp(_tint, Color.white, 0.08f + 0.54f * band + 0.21f * _kick) * color;
                line.a = lineAlpha * (0.51f + 0.39f * band);
                var glow = glowColor;
                glow.a *= 0.23f + 0.12f * band;

                var v = _points[i];
                _vertices[at] = v - normal * 10f;
                _vertices[at + 1] = v - normal * (half + 0.75f);
                _vertices[at + 2] = v - normal * half;
                _vertices[at + 3] = v + normal * half;
                _vertices[at + 4] = v + normal * (half + 0.75f);
                _vertices[at + 5] = v + normal * 10f;
                _colors[at] = _colors[at + 5] = fade;
                _colors[at + 1] = _colors[at + 4] = glow;
                _colors[at + 2] = _colors[at + 3] = line;
                at += Across;
            }
        }

        // 이웃한 단면끼리 잇는 띠. 점 위치는 UpdateGeometry 가 채움
        Mesh BuildMesh()
        {
            var triangles = new int[Rings * Segments * Strips * 6];
            var n = 0;
            for (int ring = 0; ring < Rings; ring++)
                for (int i = 0; i < Segments; i++)
                    for (int s = 0; s < Strips; s++)
                    {
                        int first = ring * Segments * Across, here = first + i * Across + s, next = first + (i + 1) % Segments * Across + s;
                        triangles[n++] = here;
                        triangles[n++] = here + 1;
                        triangles[n++] = next;
                        triangles[n++] = next;
                        triangles[n++] = here + 1;
                        triangles[n++] = next + 1;
                    }
            var mesh = new Mesh { name = "KillWave", hideFlags = HideFlags.HideAndDontSave, vertices = _vertices, uv = new Vector2[_vertices.Length], triangles = triangles };
            mesh.MarkDynamic();
            return mesh;
        }

        static Angle[] BuildAngles()
        {
            var table = new Angle[Segments];
            for (int i = 0; i < Segments; i++)
            {
                var a = i * (2f * Mathf.PI / Segments);
                table[i] = new Angle
                {
                    C1 = Mathf.Cos(a), S1 = Mathf.Sin(a), C2 = Mathf.Cos(2f * a), S2 = Mathf.Sin(2f * a),
                    C3 = Mathf.Cos(3f * a), S3 = Mathf.Sin(3f * a), C5 = Mathf.Cos(5f * a), S5 = Mathf.Sin(5f * a),
                    C6 = Mathf.Cos(6f * a), S6 = Mathf.Sin(6f * a), C9 = Mathf.Cos(9f * a), S9 = Mathf.Sin(9f * a),
                };
            }
            return table;
        }
    }
}
