using System;
using System.Linq;
using UnityEngine;

namespace N3.Client.Testing
{
    // Drives the local Stage 1 walkthrough from the existing mesh anchors and gate clips.
    internal sealed class Stage1ArenaPreview
    {
        internal const string SceneName = "Stage1_Casting_Cathedral";
        const float TransitionSeconds = 1.25f;
        readonly Transform[] walls;
        readonly Vector3[] lowered;
        readonly Vector3[] raised;
        readonly Animator[] gates;
        readonly Transform connector, secondArea;
        float secondAreaTime;
        bool themeExitOpened;
        readonly Rect full;
        readonly Rect wide;
        readonly Rect longLane;
        float elapsed;
        int phase;

        Stage1ArenaPreview(Transform[] walls, Animator[] gates, Transform connector, Transform secondArea)
        {
            this.walls = walls;
            this.gates = gates;
            this.connector = connector;
            this.secondArea = secondArea;
            lowered = new Vector3[walls.Length];
            raised = new Vector3[walls.Length];
            var deck = walls[0].parent;
            var center = deck.position;
            var scale = Mathf.Abs(deck.lossyScale.x);
            full = Rect.MinMaxRect(center.x - 11.5f * scale, center.z - 10f * scale,
                center.x + 11.5f * scale, center.z + 10f * scale);
            var x = Mathf.Abs(walls[0].position.x - center.x) - .5f;
            var z = Mathf.Abs(walls[2].position.z - center.z) - .5f;
            wide = Rect.MinMaxRect(full.xMin, center.z - z, full.xMax, center.z + z);
            longLane = Rect.MinMaxRect(center.x - x, full.yMin, center.x + x, full.yMax);

            for (int i = 0; i < walls.Length; i++)
            {
                var renderers = walls[i].GetComponentsInChildren<Renderer>();
                float top = renderers.Length == 0 ? walls[i].position.y : renderers.Max(r => r.bounds.max.y);
                lowered[i] = walls[i].position + Vector3.up * (center.y - .3f - top);
                raised[i] = lowered[i] + Vector3.up * (1.65f * scale + .3f);
                walls[i].position = lowered[i];
            }

            PlayGates(false);
        }

        internal static Stage1ArenaPreview Create(GameObject player)
        {
            if (player.scene.name != SceneName) return null;
            var roots = player.scene.GetRootGameObjects();
            var anchors = roots.SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
            var ids = new[] { "S1A_005", "S1A_006", "S1A_011", "S1A_012" };
            var walls = ids.Select(id => Array.Find(anchors, t => t.name == id)).ToArray();
            if (Array.Exists(walls, wall => wall == null))
            {
                Debug.LogWarning("Stage 1 preview could not locate all four arena wall anchors.");
                return null;
            }
            var gates = roots.SelectMany(root => root.GetComponentsInChildren<Animator>(true)).ToArray();
            return new Stage1ArenaPreview(walls, gates,
                Array.Find(anchors, t => t.name == "GW_Stage1_1_1_ConnectorGate"),
                Array.Find(anchors, t => t.name == "GW_Stage1_1_2"));
        }

        internal void Advance(float deltaTime)
        {
            elapsed += deltaTime;
            // The local walkthrough runs even when the viewer leaves the player at spawn.
            if (phase == 0 && elapsed >= 6f) SetPhase(1);
            else if (phase == 1 && elapsed >= 8f) SetPhase(2);
            else if (phase == 2 && elapsed >= 2f) SetPhase(3);
            else if (phase == 3 && elapsed >= 8f)
            {
                SetPhase(4);
                PlayGates(true);
            }

            var alpha = Mathf.SmoothStep(0, 1, elapsed / TransitionSeconds);
            for (int i = 0; i < walls.Length; i++)
            {
                int direction = i < 2 ? 3 : 1;
                bool rising = phase == direction;
                bool falling = phase == direction + 1;
                walls[i].position = Vector3.Lerp(lowered[i], raised[i], rising ? alpha : falling ? 1 - alpha : 0);
            }
        }

        internal Vector3 Restrict(Vector3 current, Vector3 next)
        {
            if (phase == 0 && !Contains(full, current)) return next;
            if (phase == 4 && elapsed >= TransitionSeconds) return next;
            var area = phase == 1 ? wide : phase == 3 ? longLane : full;
            // Outside the active lane, allow the player to walk back in without snapping.
            if (!Contains(area, current)) return next;
            next.x = Mathf.Clamp(next.x, area.xMin, area.xMax);
            next.z = Mathf.Clamp(next.z, area.yMin, area.yMax);
            return next;
        }

        void SetPhase(int next)
        {
            phase = next;
            elapsed = 0f;
            Debug.Log($"Stage 1 preview: {(next == 1 ? "wide lane" : next == 3 ? "long lane" : next == 4 ? "exit open" : "walls retracting")}");
        }

        internal void UpdateThemeExit(float deltaTime, Vector3 player)
        {
            if (phase != 4 || themeExitOpened || !secondArea) return;
            var local = secondArea.InverseTransformPoint(player);
            if (Mathf.Abs(local.x) > 10 || Mathf.Abs(local.z) > 8)
            {
                secondAreaTime = 0f;
                return;
            }
            secondAreaTime += deltaTime;
            if (secondAreaTime < 6f) return;
            themeExitOpened = true;
            foreach (var gate in gates)
                if (gate.isActiveAndEnabled && gate.transform.IsChildOf(secondArea) &&
                    gate.runtimeAnimatorController && gate.runtimeAnimatorController.name.StartsWith("GW_S1_19_", StringComparison.Ordinal))
                    gate.Play("Base Layer.Transform", 0, 0);
        }

        void PlayGates(bool exit)
        {
            foreach (var gate in gates)
            {
                var controller = gate.runtimeAnimatorController;
                if (!controller || !gate.isActiveAndEnabled) continue;
                string name = controller.name;
                bool splitGate = name.StartsWith("GW_S1_13_", StringComparison.Ordinal) ||
                    name.StartsWith("GW_S1_14_", StringComparison.Ordinal);
                bool isConnector = connector && gate.transform.IsChildOf(connector);
                if (splitGate && isConnector == exit)
                    gate.Play("Base Layer.Transform", 0, 0);
            }
        }

        static bool Contains(Rect area, Vector3 position) => area.Contains(new Vector2(position.x, position.z));
    }
}
