using UnityEngine;
using UnityEngine.UI;

namespace N3.Client.UI
{
    /// <summary>
    /// 전투 HUD 킬 숫자 둘레의 콤보 시간 고리: 붉은 세 가닥과 잔광 (BC02). 남은 시간만큼 12시에서 시계 방향으로 줄고, 처치가 늘면 빛살이 튀며 숫자가 흔들립니다.
    /// 매 프레임 점과 색만 다시 채웁니다 (이미지 없음). 크기는 RectTransform 320 x 216 기준으로 비례해 늘어납니다. 숫자보다 먼저 그려지게 계층에서 위에 둡니다.
    /// BattleHud가 Share(남은 시간)·SetKills·ResetKills·Flash 를 넣습니다. 프리팹 편집 화면에서는 가득 찬 고리로 보입니다.
    /// 계산은 정수로만 합니다: 시간 ms, 비율 천분율, 각 한 바퀴 = Turn, 세기·sin 1 = One, 길이 1/Dot 픽셀. 실수는 유니티에 넘기는 마지막 좌표뿐입니다.
    /// 연출은 프레임마다 쌓지 않고 처치 시각부터 지난 시간으로 그립니다. 프레임이 끊기면 그 구간은 건너뛰고, 시간이 지났으면 바로 끝난 모습입니다.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class KillWave : MaskableGraphic
    {
        const int Turn = 1 << 16, Radian = 10430, One = 1 << 14, Dot = 256, Full = 1000; // Radian: 1 라디안, Full: 천분율 1
        const int BaseWidth = 320, BaseHeight = 216, Radius = 201 * Dot / 2; // 반지름 100.5
        const int KickMs = 400, RayMs = 360; // 숫자 흔들림 / 가장 긴 빛살이 사라지는 시간
        const int Segments = 160, Strands = 3, Strips = 5; // Strips: 단면 띠 수 (바깥 번짐·빛·선·빛·바깥 번짐)
        const int Across = Strips + 1, Lines = Strands + 1; // Across: 단면 꼭짓점 수, Lines: 잔광 1 + 가닥
        const int Rays = 28, RayStart = Lines * Segments * Across;

        static readonly int[] Sine = BuildSine();
        static readonly int[] HitFade = BuildFade(9), KickFade = BuildFade(12); // 처치 뒤 ms 별 빛 / 흔들림 세기

        readonly Vector3[] _vertices = new Vector3[RayStart + Rays * 3];
        readonly Color32[] _colors = new Color32[RayStart + Rays * 3];
        Mesh _mesh; // 면 구성은 늘 같아 한 번만 만듦
        RectTransform _number;
        Vector2 _home;
        Vector3 _size;
        int _kills, _flash;
        int _killAt, _age = KickMs; // 마지막 처치 시각, 그 뒤 지난 시간 (KickMs = 끝남)

        /// <summary>콤보가 끊길 때까지 남은 시간의 천분율 (1000 → 0).</summary>
        internal int Share { get; set; } = Full;
        internal int Kills => _kills;
        internal bool Kicking => _age < KickMs;
        /// <summary>실시간 ms. 게임 시간은 긴 프레임을 잘라 세어, 끊긴 뒤 연출이 늦게 이어지므로 쓰지 않음.</summary>
        internal static int Now => (int)(Time.unscaledTimeAsDouble * 1000);

        /// <summary>처치할 때 같이 흔들 숫자.</summary>
        internal void Bind(RectTransform number)
        {
            RestoreNumber();
            _number = number;
            _home = number.anchoredPosition;
            _size = number.localScale;
        }

        /// <summary>50킬 달성 색 전환의 천분율 (1000 → 0).</summary>
        internal void Flash(int share) => _flash = share;

        /// <summary>연속 처치 수를 바꿉니다. 늘면 한 번 튀고, 줄면 반동을 멈춥니다.</summary>
        internal void SetKills(int total)
        {
            total = Mathf.Max(0, total);
            if (total == _kills) return;
            RestoreNumber();
            _age = total > _kills ? 0 : KickMs;
            _killAt = Now;
            _kills = total;
        }

        /// <summary>반동 없이 바로 맞춥니다 (처음, 미리보기 복귀, 콤보가 끊겼을 때).</summary>
        internal void ResetKills(int total = 0)
        {
            SetKills(total);
            RestoreNumber();
            _age = KickMs;
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            raycastTarget = false; // 장식이라 클릭을 막지 않음
            ResetKills(_kills);
        }

        protected override void OnDisable()
        {
            ResetKills(_kills);
            base.OnDisable();
        }

        protected override void OnDestroy()
        {
            if (Application.isPlaying) Destroy(_mesh);
            else DestroyImmediate(_mesh);
            base.OnDestroy();
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            Step(Now);
            SetVerticesDirty();
        }

        /// <summary>처치 뒤 지난 시간을 맞추고 숫자를 흔듭니다. 이미 지난 시간이면 중간을 건너뛰고 끝냅니다.</summary>
        internal void Step(int now)
        {
            if (!Kicking) return;
            var age = now - _killAt;
            _age = age < 0 || age > KickMs ? KickMs : age; // 시계가 되돌아가도 끝난 것으로
            if (Kicking) ShakeNumber();
            else RestoreNumber();
        }

        // 좌우 7, 상하 4.5 픽셀로 떨며 1.17배에서 돌아옴. 각속도 87·106 라디안/초
        void ShakeNumber()
        {
            if (!_number) return;
            var kick = KickFade[_age];
            var side = (_kills & 1) == 0 ? 7 : -7;
            int x = side * (kick * Sin(907 * _age + Radian) / One), y = 9 * (kick * Sin(1106 * _age - 6780) / One) / 2;
            _number.anchoredPosition = _home + new Vector2(x, y) / One;
            _number.localScale = _size * (One + kick * 170 / Full) / One;
        }

        void RestoreNumber()
        {
            if (!_number) return;
            _number.anchoredPosition = _home;
            _number.localScale = _size;
        }

        // VertexHelper 는 쓰지 않는 채널까지 꼭짓점마다 복사해 느려서 메시에 직접 씀.
        // shortcut: 메시를 고치는 컴포넌트(Shadow·Outline 등 IMeshModifier)는 적용되지 않음. 붙이게 되면 OnPopulateMesh 로 되돌림
        protected override void UpdateGeometry()
        {
            var hit = HitFade[_age];
            var power = Ease(Share, 62) * ((Color32)color).a / 255 * (One + hit * 400 / Full) / One;
            var mix = Mathf.Min(One, hit + _flash * 350 / Full * One / Full);
            var red = new Color32(255, (byte)(9 + 65 * mix / One), (byte)(29 + 25 * mix / One), 0); // 처치·50킬 순간 주황빛으로
            PlaceLines(power, red);
            PlaceRays(power, red);
            Fit();
            if (!_mesh) _mesh = BuildMesh();
            _mesh.SetVertices(_vertices);
            _mesh.SetColors(_colors);
            canvasRenderer.SetMesh(_mesh);
        }

        // 정수 좌표(1 / (Dot * One) 픽셀)를 실제 칸 크기로
        void Fit()
        {
            var box = rectTransform.rect;
            var scale = Mathf.Min(box.width / BaseWidth, box.height / BaseHeight) / (Dot * One);
            Vector3 center = box.center;
            var count = _age < RayMs ? _vertices.Length : RayStart; // 숨긴 빛살은 그대로 둠
            for (int i = 0; i < count; i++) _vertices[i] = center + _vertices[i] * scale;
        }

        // 잔광 한 겹과 서로 꼬이는 세 가닥. at: 12시부터 시계 방향 각
        void PlaceLines(int power, Color32 red)
        {
            var t = (int)(Now * (long)Radian / 1000 % (5 * Turn)); // 1초에 1 라디안. 시간 배수(1·2·3.6·4·5·6)가 모두 한 바퀴 도는 주기
            var length = Turn * Mathf.Clamp(Share, 0, Full) / Full;
            var line = red;
            line.g += 23; // 가닥의 가운데 선만 조금 밝게
            for (int i = 0; i < Segments; i++)
            {
                int along = length * i / (Segments - 1), at = Turn - length + along;
                var taper = Ease(along, 4276) * Ease(length - along, 3546) / One; // 양 끝(0.41·0.34 라디안)은 흔들림과 빛을 함께 줄임
                var u = Sin(5 * at - 36 * t / 10) + (430 * Sin(9 * at + 2 * t) + 150 * Cos(18 * at - 5 * t)) / Full;
                var bend = u * 7301 / One; // 0.7 라디안
                var light = power * taper / One * ((830 * One + 170 * Sin(5 * at + 4 * t + bend) + 90 * Cos(9 * at - 4 * t)) / Full) / One;
                int sin = Sin(at), cos = Cos(at);
                var middle = Radius + Bend((1300 * u + 700 * Sin(4 * at + t)) / Full, taper);
                Section(i, sin, cos, middle, 4352, 1536, 410, red, light * 190 / Full, red, light * 350 / Full);
                for (int k = 0; k < Strands; k++)
                {
                    var shift = ((2300 + 325 * k) * Sin(6 * at + 5 * t + bend + 21841 * k) + 875 * Sin(11 * at - 6 * t + Radian * k)) / Full;
                    Section((k + 1) * Segments + i, sin, cos, middle + Bend(shift, taper), 1178, 384, 133, red, light * 140 / Full, line, light * (830 - 130 * k) / Full);
                }
            }
        }

        // One 단위 픽셀에 끝 줄임을 곱해 Dot 단위로
        static int Bend(int pixels, int taper) => pixels * taper / One * Dot / One;

        // 단면 하나: 바깥 번짐 - 빛 - 선 - 선 - 빛 - 바깥 번짐. middle 은 가운데에서의 거리, outer·inner·core 는 거기서 벌어지는 폭
        void Section(int index, int sin, int cos, int middle, int outer, int inner, int core, Color32 soft, int softLight, Color32 line, int lineLight)
        {
            var v = index * Across;
            _vertices[v] = At(sin, cos, middle - outer);
            _vertices[v + 1] = At(sin, cos, middle - inner);
            _vertices[v + 2] = At(sin, cos, middle - core);
            _vertices[v + 3] = At(sin, cos, middle + core);
            _vertices[v + 4] = At(sin, cos, middle + inner);
            _vertices[v + 5] = At(sin, cos, middle + outer);
            soft.a = 0;
            _colors[v] = _colors[v + 5] = soft;
            soft.a = Alpha(softLight);
            _colors[v + 1] = _colors[v + 4] = soft;
            line.a = Alpha(lineLight);
            _colors[v + 2] = _colors[v + 3] = line;
        }

        // 처치 순간 바깥으로 튀는 빛살. 다 사라진 뒤에는 투명하게만 둠
        void PlaceRays(int power, Color32 tint)
        {
            if (_age >= RayMs)
            {
                System.Array.Clear(_colors, RayStart, Rays * 3);
                return;
            }
            for (int i = 0; i < Rays; i++)
            {
                var at = RayStart + i * 3;
                var life = 180 + 30 * (i % 7);
                var left = One * Mathf.Max(0, life - _age) / life;
                int gone = One - left, square = left * left / One;
                var angle = i * 25032 + _kills % 31 * (Radian / 2); // 황금각이라 고르게 흩어짐
                int sin = Sin(angle), cos = Cos(angle);
                var reach = (10 + i * 17 % 26) * Dot;
                var root = Radius + reach * (gone * gone / One) / One;
                var half = 461 * left / One; // 굵기 1.8 픽셀
                _vertices[at] = new Vector3(sin * root + cos * half, cos * root - sin * half);
                _vertices[at + 1] = new Vector3(sin * root - cos * half, cos * root + sin * half);
                _vertices[at + 2] = At(sin, cos, Radius + reach * (One - square * square / One * left / One) / One);
                tint.a = Alpha(power * square / One);
                _colors[at] = _colors[at + 1] = tint;
                tint.a = 0;
                _colors[at + 2] = tint;
            }
        }

        // 이웃한 단면끼리 잇는 띠와 빛살. 열린 호라 처음과 끝은 잇지 않음. 점 위치는 UpdateGeometry 가 채움
        Mesh BuildMesh()
        {
            var triangles = new int[Lines * (Segments - 1) * Strips * 6 + Rays * 3];
            var n = 0;
            for (int line = 0; line < Lines; line++)
                for (int i = 0; i < Segments - 1; i++)
                    for (int s = 0; s < Strips; s++)
                    {
                        int here = (line * Segments + i) * Across + s, next = here + Across;
                        triangles[n++] = here;
                        triangles[n++] = here + 1;
                        triangles[n++] = next;
                        triangles[n++] = next;
                        triangles[n++] = here + 1;
                        triangles[n++] = next + 1;
                    }
            for (int i = 0; i < Rays * 3; i++) triangles[n++] = RayStart + i;
            var mesh = new Mesh { name = "KillWave", hideFlags = HideFlags.HideAndDontSave, vertices = _vertices, uv = new Vector2[_vertices.Length], triangles = triangles };
            mesh.MarkDynamic();
            return mesh;
        }

        static Vector3 At(int sin, int cos, int distance) => new Vector3(sin * distance, cos * distance);
        static int Sin(int angle) => Sine[(angle & (Turn - 1)) / 4];
        static int Cos(int angle) => Sin(angle + Turn / 4);
        static byte Alpha(int light) => (byte)((Mathf.Clamp(light, 0, One) * 255 + One / 2) / One);

        // 0 ~ full 을 부드러운 0 ~ One 으로 (SmoothStep)
        static int Ease(int value, int full)
        {
            if (value <= 0) return 0;
            if (value >= full) return One;
            var v = value * One / full;
            return v * v / One * (3 * One - 2 * v) / One;
        }

        static int[] BuildSine()
        {
            var table = new int[Turn / 4];
            for (int i = 0; i < table.Length; i++) table[i] = Mathf.RoundToInt(Mathf.Sin(i * 2 * Mathf.PI / table.Length) * One);
            return table;
        }

        // 1초에 e^-rate 배로 줄어듦. 끝난 뒤(마지막 칸)는 0
        static int[] BuildFade(int rate)
        {
            var table = new int[KickMs + 1];
            for (int i = 0; i < KickMs; i++) table[i] = Mathf.RoundToInt(Mathf.Exp(-rate * i / 1000f) * One);
            return table;
        }
    }
}
