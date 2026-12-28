using System.Collections.Generic;
using N3.Shared.Content;
using UnityEngine;

namespace N3.Client.Battle
{
    /// <summary>
    /// 광폭화 단계 표시: 몸 윤곽 발광(RageGlow.shader)과 몸 둘레 불티. 단계 경계는 수치 JSON(rage.stageLowerBounds) 그대로이고, 지금 단계 하나만 보입니다.
    /// 발광 재질은 처음 단계가 오를 때 몸 렌더러 끝에 한 번 붙여 두고 세기만 바꿉니다 (HitFlash 와 재질 배열을 두고 다투지 않게).
    /// </summary>
    sealed class RageAura : MonoBehaviour
    {
        const float FadeSeconds = 0.3f;
        static readonly int AmountId = Shader.PropertyToID("_RageAmount"), ColorId = Shader.PropertyToID("_RageColor");
        // 단계별 (0 은 없음): 색, 발광 세기(%), 초당 불티 수
        static readonly Color32[] Colors = { new Color32(0, 0, 0, 0), new Color32(255, 150, 40, 255), new Color32(255, 80, 20, 255), new Color32(255, 20, 12, 255) };
        static readonly int[] Glow = { 0, 35, 65, 100 }, Embers = { 0, 8, 18, 34 };
        static Material _glow, _ember;

        PlayerBalance.Rage _data;
        Renderer[] _body;
        MaterialPropertyBlock _block;
        ParticleSystem _embers;
        float _amount;

        /// <summary>지금 보이는 단계 (0 = 없음).</summary>
        internal int Stage { get; private set; }
        internal float Amount => _amount;

        internal static RageAura Create(Transform body, PlayerBalance.Rage data)
        {
            var aura = body.gameObject.AddComponent<RageAura>();
            aura._data = data;
            return aura;
        }

        internal static int StageOf(PlayerBalance.Rage data, float gauge)
        {
            var stage = -1;
            for (int i = 0; i < data.stageLowerBounds.Length; i++)
                if (gauge >= data.stageLowerBounds[i]) stage = i;
            return Mathf.Clamp(stage, 0, Glow.Length - 1);
        }

        internal void Show(float gauge)
        {
            var stage = StageOf(_data, gauge);
            if (stage == Stage) return;
            var fell = stage < Stage;
            Stage = stage;
            if (_body == null) Attach();
            if (!_embers) return;
            if (fell) _embers.Clear(); // 이전 단계 불티가 겹쳐 남지 않게
            var main = _embers.main;
            main.startColor = (Color)Colors[stage];
            var emission = _embers.emission;
            emission.rateOverTime = Embers[stage];
        }

        void Attach()
        {
            _block = new MaterialPropertyBlock();
            if (!_glow)
            {
                var shader = Shader.Find("GRAFTWAKE/Rage Glow");
                if (shader) _glow = new Material(shader);
            }
            if (TryGetComponent(out HitFlash flash)) flash.End(); // 점멸이 끝나며 재질 배열을 되돌리기 전에
            var found = new List<Renderer>();
            var skins = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; _glow && i < skins.Length; i++)
            {
                var materials = new List<Material>(skins[i].sharedMaterials) { _glow };
                skins[i].sharedMaterials = materials.ToArray();
                found.Add(skins[i]);
            }
            _body = found.ToArray();
            MakeEmbers();
        }

        void MakeEmbers()
        {
            if (!_ember) _ember = new Material(Shader.Find("Sprites/Default"));
            var go = new GameObject("RageEmbers");
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.identity;
            _embers = go.AddComponent<ParticleSystem>();
            var main = _embers.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Shape; // 1인 테스트 큐브는 눌린 배율이라 입자 크기는 따르지 않음
            main.startLifetime = 0.7f;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.12f);
            main.gravityModifier = -0.35f;
            main.maxParticles = 40;
            var shape = _embers.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = Vector3.one * 1.1f;
            var size = _embers.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));
            _embers.GetComponent<ParticleSystemRenderer>().sharedMaterial = _ember;
            if (Application.isPlaying) _embers.Play();
        }

        void Update() => Step(Time.deltaTime);

        internal void Step(float dt)
        {
            var goal = Glow[Stage] * 0.01f;
            if (_body == null || Stage > 0 && _amount == goal || Stage == 0 && _amount == 0f) return;
            _amount = Mathf.MoveTowards(_amount, goal, dt / FadeSeconds);
            for (int i = 0; i < _body.Length; i++)
            {
                if (!_body[i]) continue;
                _body[i].GetPropertyBlock(_block); // 점멸(HitFlash) 값 유지
                _block.SetFloat(AmountId, _amount);
                if (Stage > 0) _block.SetColor(ColorId, Colors[Stage]); // 꺼질 때는 이전 색으로 흐려짐
                _body[i].SetPropertyBlock(_block);
            }
        }
    }
}
