using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace N3.Client.Battle
{
    /// <summary>
    /// 씬 진입 뒤 플레이어 이동을 허용하기 전 확인. 전투 화면(LanWorld: LAN·전용 서버)과 테스트 큐브(TestCubeWasdMover: 1인·미리보기)가 같이 씁니다.
    /// 시간·프레임 수로는 열지 않고 아래가 모두 참인 확인에서만 한 번 열립니다. 못 채우면 닫힌 채(fail closed) 이유만 로그로 남깁니다.
    /// 1) 이 씬이 불러와진 활성 씬 (이전 씬 객체·늦게 끝난 이전 로드로 열리지 않음) 2) 필수 참조
    /// 3) 초기 스폰된 플레이어 발밑에 이 씬의 바닥 콜라이더 4) 이 씬의 카메라가 켜져 플레이어를 화면 안에 두고, 직전 확인과 같은 자세 (스트리밍이 이 자세로 mip 을 계산)
    /// 5) 씬 루트 아래 전체(비활성·화면 밖 포함)를 한 번 스캔: 누락 스크립트 없음, 활성 메시 렌더러의 메시·재질, 재질 셰이더, 텍스처(라이트맵·스카이박스 포함) 유효.
    ///    이후 확인은 남은 항목만 다시 봄(런타임 생성 중인 것은 고쳐지거나 사라지면 통과). 스트리밍이면 각 텍스처가 요청 mip 까지 로드됨
    /// 씬이 바뀌면 Open 은 다시 false.
    /// </summary>
    sealed class StageGate
    {
        const string ErrorShader = "Hidden/InternalErrorShader";
        static readonly List<GameObject> Roots = new List<GameObject>();
        static readonly List<Transform> Nodes = new List<Transform>();
        static readonly List<Component> Components = new List<Component>();
        static readonly List<Material> Materials = new List<Material>();
        static readonly List<int> TextureIds = new List<int>();

        readonly Scene _scene;
        readonly string _owner;
        bool _open;
        List<GameObject> _missing; // null = 아직 스캔 전
        List<Renderer> _broken;
        List<Texture> _textures;
        int _objectCount, _textureCount;
        Vector3 _viewAt = Vector3.positiveInfinity;
        Quaternion _viewTurn = Quaternion.identity;
        string _waiting;

        internal StageGate(Scene scene, string owner)
        {
            _scene = scene;
            _owner = owner;
        }

        internal bool Open => _open && _scene.isLoaded && SceneManager.GetActiveScene() == _scene;

        /// <param name="feet">초기 스폰된 내 플레이어 발 위치. null 이면 아직 스폰 전</param>
        /// <param name="references">부른 쪽의 필수 참조가 모두 있음</param>
        internal bool Check(Vector3? feet, Camera view, bool references)
        {
            if (Open) return true;
            if (_open) { _open = false; Release(); } // 씬이 바뀜: 이전 확인 무효
            var reason = Reason(feet, view, references);
            if (reason == null)
            {
                _open = true;
                Debug.Log($"[{_owner}] 스테이지 준비 확인 완료, 이동 허용: {_scene.path} (오브젝트 {_objectCount}, 텍스처 {_textureCount})");
                Release();
            }
            else if (reason != _waiting) Debug.Log($"[{_owner}] 이동 대기: {reason}");
            _waiting = reason;
            return Open;
        }

        string Reason(Vector3? feet, Camera view, bool references)
        {
            if (!_scene.IsValid() || !_scene.isLoaded || SceneManager.GetActiveScene() != _scene) return "현재 스테이지 씬이 아직 활성 씬이 아님";
            if (!references) return "필수 참조 없음";
            if (!view || !view.isActiveAndEnabled || view.gameObject.scene != _scene) return "이 씬의 카메라가 켜져 있지 않음";
            if (!feet.HasValue) return "초기 스폰 전 (내 플레이어 상태 미수신)";
            if (!Physics.Raycast(feet.Value + Vector3.up, Vector3.down, out var floor, 3f, BattleMath.CoverMask, QueryTriggerInteraction.Ignore)
                || floor.collider.gameObject.scene != _scene) return "플레이어 발밑에 이 씬의 바닥 콜라이더 없음";
            var seen = view.WorldToViewportPoint(feet.Value);
            if (seen.z <= view.nearClipPlane || seen.x < 0f || seen.x > 1f || seen.y < 0f || seen.y > 1f) return "카메라가 플레이어를 비추지 않음";
            var rig = view.transform;
            var still = (rig.position - _viewAt).sqrMagnitude < 1e-6f && Quaternion.Angle(rig.rotation, _viewTurn) < 0.01f;
            _viewAt = rig.position;
            _viewTurn = rig.rotation;
            return still ? Content() : "카메라가 자리 잡는 중";
        }

        string Content()
        {
            if (_missing == null) Scan(); // 스폰 뒤 한 번 (내 캐릭터 포함), 이후엔 남은 항목만
            _missing.RemoveAll(go => !go);
            if (_missing.Count > 0) return "누락 스크립트: " + _missing[0].name;
            for (var i = _broken.Count - 1; i >= 0; i--)
            {
                var r = _broken[i];
                var why = r ? Broken(r) : null;
                if (why != null) return why;
                _broken.RemoveAt(i);
                if (r) _textures.AddRange(Collect(r, new HashSet<Texture>())); // 런타임에 고쳐진 렌더러의 텍스처도 확인
            }
            var sky = RenderSettings.skybox;
            if (sky && (!sky.shader || sky.shader.name == ErrorShader)) return "스카이박스 셰이더 오류: " + sky.name;

            var streaming = QualitySettings.streamingMipmapsActive;
            if (streaming && (Texture.streamingTexturePendingLoadCount > 0 || Texture.streamingTextureLoadingCount > 0)) return "텍스처 스트리밍 대기·로딩 중";
            var budgetLimited = streaming && Texture.desiredTextureMemory > Texture.targetTextureMemory;
            for (var i = _textures.Count - 1; i >= 0; i--)
            {
                var t = _textures[i];
                if (t && (t.width <= 0 || t.height <= 0)) return "크기 0 텍스처: " + t.name;
                if (t && streaming && t is Texture2D t2 && t2.streamingMipmaps)
                {
                    var cut = QualitySettings.streamingMipmapsMaxLevelReduction;
                    var asked = t2.requestedMipmapLevel; // 코드가 명시한 요청(-1 = 없음): 예산과 상관없이 그대로 충족해야 함
                    var want = t2.desiredMipmapLevel;
                    if (asked >= 0) want = asked;
                    else if (want < 0) want = cut; // 요청 계산 없음(비활성 렌더러만 씀): 시작 시 보장 수준
                    else if (budgetLimited) want += cut; // 예산 초과: Unity 가 보장하는 최대 감축 한도까지는 로드돼야 함
                    var loaded = t2.loadedMipmapLevel;
                    if (loaded < 0 || loaded > Mathf.Min(want, t2.mipmapCount - 1)) return "텍스처 요청 mip 미로드: " + t.name; // mipmapCount 0 이하도 닫힘
                }
                _textures.RemoveAt(i);
            }
            return null;
        }

        void Scan()
        {
            _missing = new List<GameObject>();
            _broken = new List<Renderer>();
            var textures = new HashSet<Texture>();
            _objectCount = 0;
            _scene.GetRootGameObjects(Roots);
            foreach (var root in Roots)
            {
                root.GetComponentsInChildren(true, Nodes);
                _objectCount += Nodes.Count;
                foreach (var node in Nodes)
                {
                    node.GetComponents(Components);
                    foreach (var c in Components)
                        if (!c) _missing.Add(node.gameObject);
                        else if (c is Renderer r)
                        {
                            if (Broken(r) != null) _broken.Add(r);
                            else Collect(r, textures);
                        }
                }
            }
            foreach (var map in LightmapSettings.lightmaps)
            {
                Add(textures, map.lightmapColor);
                Add(textures, map.lightmapDir);
                Add(textures, map.shadowMask);
            }
            if (RenderSettings.skybox) Collect(RenderSettings.skybox, textures);
            _textures = new List<Texture>(textures);
            _textureCount = textures.Count;
            ClearShared();
        }

        // 활성 메시 렌더러만 필수(메시·재질 1개 이상). 꺼진·비활성·파티클·트레일 등은 빈 슬롯 허용, 할당된 재질의 셰이더만 봄
        static string Broken(Renderer r)
        {
            r.GetSharedMaterials(Materials);
            foreach (var m in Materials)
                if (m && (!m.shader || m.shader.name == ErrorShader)) return $"셰이더 오류 재질: {m.name} ({r.name})";
            if (!r.enabled || !r.gameObject.activeInHierarchy || !(r is MeshRenderer || r is SkinnedMeshRenderer)) return null;
            var mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r.TryGetComponent<MeshFilter>(out var f) ? f.sharedMesh : null;
            if (!mesh) return "메시 없는 렌더러: " + r.name;
            foreach (var m in Materials) if (m) return null;
            return "재질 없는 렌더러: " + r.name;
        }

        static HashSet<Texture> Collect(Renderer r, HashSet<Texture> textures)
        {
            r.GetSharedMaterials(Materials);
            foreach (var m in Materials) if (m) Collect(m, textures);
            if (r is SpriteRenderer sprite && sprite.sprite) Add(textures, sprite.sprite.texture);
            return textures;
        }

        static void Collect(Material m, HashSet<Texture> textures)
        {
            m.GetTexturePropertyNameIDs(TextureIds);
            foreach (var id in TextureIds) Add(textures, m.GetTexture(id));
        }

        // 빈 슬롯은 선택 사항, RenderTexture 는 런타임 생성물이라 제외
        static void Add(HashSet<Texture> textures, Texture t)
        {
            if (t && !(t is RenderTexture)) textures.Add(t);
        }

        void Release()
        {
            _missing = null;
            _broken = null;
            _textures = null;
            ClearShared();
        }

        static void ClearShared()
        {
            Roots.Clear();
            Nodes.Clear();
            Components.Clear();
            Materials.Clear();
            TextureIds.Clear();
        }
    }
}
