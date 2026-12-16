using System;
using N3.Client.Testing;
using UnityEngine;
using UnityEngine.InputSystem;

namespace N3.Client.View
{
    /// <summary>
    /// 손에 든 무기에 맞는 조준 커서를 마우스 위치에 그립니다. 그림은 2.Model/Prefabs/UI/GRAFTWAKE_CursorParts 의 조각들이고,
    /// Kick() 을 부르면 조각이 잠깐 벌어집니다. 맨손이거나 맞는 커서가 없으면 기본 커서를 씁니다.
    /// </summary>
    public sealed class WeaponCursor : MonoBehaviour
    {
        [Serializable]
        public sealed class Part
        {
            public Texture2D image;
            [Tooltip("벌어질 때 움직이는 방향 (오른쪽, 아래).")]
            public Vector2 push;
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
        }

        static readonly Color Shadow = new Color(0f, 0f, 0f, 0.7f); // 밝은 바닥에서도 보이게
        const float KickPixels = 4f;        // 그림 픽셀 기준
        const float KickSeconds = 0.15f;

        [SerializeField] PlayerWeapons weapons;
        [SerializeField] Style[] styles = Array.Empty<Style>();

        float _kick;

        /// <summary>LAN 전투: 씬의 캐릭터 대신 내 캐릭터의 무기를 봅니다.</summary>
        internal void Follow(PlayerWeapons target) => weapons = target;

        /// <summary>발사·휘두르기 순간에 부릅니다.</summary>
        public void Kick() => _kick = 1f;

        Style Current => weapons == null || Mouse.current == null ? null : Array.Find(styles, s => s.kind == weapons.Armed);

        void Update()
        {
            _kick = Mathf.MoveTowards(_kick, 0f, Time.unscaledDeltaTime / KickSeconds);
            Cursor.visible = Current == null;
        }

        void OnDisable() => Cursor.visible = true;

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            var style = Current;
            if (style == null) return;
            GUI.depth = -100; // 다른 화면 표시보다 위
            var scale = style.scale * Screen.height / 1080f;
            var mouse = Mouse.current.position.ReadValue();
            var origin = new Vector2(mouse.x, Screen.height - mouse.y) - style.center * scale;
            foreach (var part in style.parts)
            {
                if (!part.image) continue;
                var rect = new Rect(origin + part.push * (_kick * KickPixels * scale), new Vector2(part.image.width, part.image.height) * scale);
                var below = rect;
                below.position += Vector2.one * Mathf.Max(1f, Screen.height / 540f);
                GUI.color = Shadow;
                GUI.DrawTexture(below, part.image);
                GUI.color = Color.white;
                GUI.DrawTexture(rect, part.image);
                GUI.DrawTexture(rect, part.image); // 조각이 반투명이라 두 번 겹쳐 또렷하게
            }
        }
    }
}
