using UnityEngine;

namespace N3.Client.Stage
{
    /// <summary>승강기 하늘 전환 공용: 셰이더 속성 ID와 "지금 하늘 → 도착 하늘" 섞기 재질 만들기.</summary>
    internal static class SkyTravel
    {
        public static readonly int Travel = Shader.PropertyToID("_Travel");
        static readonly int NextA = Shader.PropertyToID("_NextA");
        static readonly int NextB = Shader.PropertyToID("_NextB");
        static readonly int NextMix = Shader.PropertyToID("_NextMix");
        static readonly int NextTint = Shader.PropertyToID("_NextTint");
        static readonly int NextExposure = Shader.PropertyToID("_NextExposure");
        static readonly int SkyA = Shader.PropertyToID("_SkyA");
        static readonly int SkyB = Shader.PropertyToID("_SkyB");
        static readonly int Mix = Shader.PropertyToID("_Mix");
        static readonly int Tint = Shader.PropertyToID("_Tint");
        static readonly int Exposure = Shader.PropertyToID("_Exposure");

        public static Material Blend(Material source, Material arrival)
        {
            var blend = new Material(source);
            blend.SetTexture(NextA, arrival.GetTexture(SkyA));
            blend.SetTexture(NextB, arrival.GetTexture(SkyB));
            blend.SetFloat(NextMix, arrival.GetFloat(Mix));
            blend.SetColor(NextTint, arrival.GetColor(Tint));
            blend.SetFloat(NextExposure, arrival.GetFloat(Exposure));
            return blend;
        }
    }
}
