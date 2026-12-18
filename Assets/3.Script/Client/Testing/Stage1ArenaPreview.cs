using System;
using System.Collections.Generic;
using System.Linq;
using N3.Shared.Gimmicks;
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
        readonly Transform connector, secondArea, exitGate;
        float secondAreaTime;
        bool themeExitOpened;
        // Original poses of borrowed objects this preview changes; restored by Release().
        readonly Vector3[] original;
        readonly List<Animator> played = new List<Animator>();
        readonly List<int> playedState = new List<int>();
        readonly List<float> playedTime = new List<float>();
        readonly List<Transform> parts = new List<Transform>();
        readonly List<Vector3> partPosition = new List<Vector3>();
        readonly List<Quaternion> partRotation = new List<Quaternion>();
        readonly List<Vector3> partScale = new List<Vector3>();
        bool released;
        readonly Rect full;
        readonly Rect wide;
        readonly Rect longLane;
        float elapsed;
        int phase;

        Stage1ArenaPreview(Transform[] walls, Animator[] gates, Transform connector, Transform secondArea, Transform exitGate)
        {
            this.exitGate = exitGate;
            this.walls = walls;
            this.gates = gates;
            this.connector = connector;
            this.secondArea = secondArea;
            lowered = new Vector3[walls.Length];
            raised = new Vector3[walls.Length];
            original = walls.Select(wall => wall.position).ToArray();
            if (walls.Length == 0)
            {
                // 1-1 arena walls removed: skip the lane phases; only the start gate opens.
                PlayStartGates();
                SetPhase(4);
                elapsed = TransitionSeconds;
                return;
            }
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

            PlayStartGates();
        }

        internal static Stage1ArenaPreview Create(GameObject player)
        {
            if (player.scene.name != SceneName) return null;
            var roots = player.scene.GetRootGameObjects();
            var anchors = roots.SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
            var ids = new[] { "S1A_005", "S1A_006", "S1A_011", "S1A_012" };
            // Inactive walls count as removed, so no invisible lane limits remain.
            var walls = ids.Select(id => Array.Find(anchors, t => t.name == id && t.gameObject.activeInHierarchy)).ToArray();
            if (Array.Exists(walls, wall => wall == null))
            {
                Debug.LogWarning("Stage 1 preview: arena walls missing or inactive; running without lanes.");
                walls = new Transform[0];
            }
            var gates = roots.SelectMany(root => root.GetComponentsInChildren<Animator>(true)).ToArray();
            return new Stage1ArenaPreview(walls, gates,
                Array.Find(anchors, t => t.name == "GW_Stage1_1_1_ConnectorGate"),
                Array.Find(anchors, t => t.name == "GW_Stage1_1_2"),
                Array.Find(anchors, t => t.name == "GW_S1_1_2_ExitGate"));
        }

        // Puts the player on top of the start room deck mesh.
        internal static void PlaceAtStartDeck(Transform player)
        {
            if (player.gameObject.scene.name != SceneName) return;
            var deck = player.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Renderer>())
                .FirstOrDefault(r => r.name == "ModulePart_Start_room_Walkable_deck");
            // Collider, not Renderer: the cube renderer is off now that a character model stands in for it.
            var body = player.GetComponent<Collider>();
            if (!deck || !body)
            {
                Debug.LogWarning("Stage 1 preview: start room deck or player collider missing; player stays at scene position.");
                return;
            }
            var b = deck.bounds;
            player.position = new Vector3(b.center.x, b.max.y + player.position.y - body.bounds.min.y, b.center.z);
            Physics.SyncTransforms(); // otherwise the next CharacterController.Move starts from the old place
        }

        internal void Advance(float deltaTime)
        {
            elapsed += deltaTime;
            // The local walkthrough runs even when the viewer leaves the player at spawn.
            if (phase == 0 && elapsed >= 6f) SetPhase(1);
            else if (phase == 1 && elapsed >= 8f) SetPhase(2);
            else if (phase == 2 && elapsed >= 2f) SetPhase(3);
            else if (phase == 3 && elapsed >= 8f) SetPhase(4);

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
            Debug.Log($"Stage 1 preview: {(next == 1 ? "wide lane" : next == 3 ? "long lane" : next == 4 ? "lanes released" : "walls retracting")}");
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
                // Gates with a Gimmick open only when it is Solved (plan v08: 1-2 = elevator_interaction).
                if (gate.isActiveAndEnabled && gate.transform.IsChildOf(secondArea) && !gate.GetComponentInParent<Gimmick>() &&
                    gate.runtimeAnimatorController && gate.runtimeAnimatorController.name.StartsWith("GW_S1_19_", StringComparison.Ordinal))
                    PlayAndRecord(gate);
        }

        // Opens the 1-1 start gate only. The 1-1 -> 1-2 connector gate opens when its Gimmick
        // (S1_1_1_ExitGate) becomes Solved: plan v08 = 3 normal waves cleared, then the door interaction gimmick.
        void PlayStartGates()
        {
            foreach (var gate in gates)
            {
                var controller = gate.runtimeAnimatorController;
                if (!controller || !gate.isActiveAndEnabled) continue;
                string name = controller.name;
                bool splitGate = name.StartsWith("GW_S1_13_", StringComparison.Ordinal) ||
                    name.StartsWith("GW_S1_14_", StringComparison.Ordinal);
                bool isConnector = connector && gate.transform.IsChildOf(connector);
                if (splitGate && !isConnector)
                    PlayAndRecord(gate);
            }
        }

        // 서버가 통행을 허용한 연결문만 엽니다. 반복 스냅샷이 애니메이션을 처음으로 되감지 않습니다.
        internal void OpenConnector()
        {
            if (!connector) return;
            foreach (var gate in connector.GetComponentsInChildren<Animator>(true))
                if (gate.isActiveAndEnabled && gate.runtimeAnimatorController && !played.Contains(gate)) PlayAndRecord(gate);
        }

        // 서버가 1-2 를 깼다고 알리면 1-2 → 다리 출구(상승 석판)를 엶
        internal void OpenExit()
        {
            if (!exitGate) return;
            foreach (var gate in exitGate.GetComponentsInChildren<Animator>(true))
                if (gate.isActiveAndEnabled && gate.runtimeAnimatorController && !played.Contains(gate)) PlayAndRecord(gate);
        }

        void PlayAndRecord(Animator gate)
        {
            if (!played.Contains(gate))
            {
                var state = gate.isInitialized ? gate.GetCurrentAnimatorStateInfo(0) : default(AnimatorStateInfo);
                played.Add(gate);
                playedState.Add(state.fullPathHash);
                playedTime.Add(state.normalizedTime);
                foreach (var part in gate.GetComponentsInChildren<Transform>(true))
                {
                    parts.Add(part);
                    partPosition.Add(part.localPosition);
                    partRotation.Add(part.localRotation);
                    partScale.Add(part.localScale);
                }
            }
            gate.Play("Base Layer.Transform", 0, 0);
        }

        // Idempotent: puts borrowed walls and played gates back to their pre-preview pose/state.
        internal void Release()
        {
            if (released) return;
            released = true;
            // Restore first so a Rebind captures the original pose as its defaults.
            RestorePoses();
            // Flush each gate's graph to its recorded state now, so a later Animator update
            // cannot reapply the preview animation over the restored pose.
            for (int i = 0; i < played.Count; i++)
            {
                var gate = played[i];
                if (!gate) continue;
                if (playedState[i] != 0 && gate.HasState(0, playedState[i]))
                    gate.Play(playedState[i], 0, playedTime[i]);
                else
                    gate.Rebind(); // No prior running state existed; controller default is safe.
                if (gate.isActiveAndEnabled) gate.Update(0f);
            }
            RestorePoses();
        }

        void RestorePoses()
        {
            for (int i = 0; i < walls.Length; i++)
                if (walls[i]) walls[i].position = original[i];
            for (int i = 0; i < parts.Count; i++)
            {
                if (!parts[i]) continue;
                parts[i].localPosition = partPosition[i];
                parts[i].localRotation = partRotation[i];
                parts[i].localScale = partScale[i];
            }
        }

        static bool Contains(Rect area, Vector3 position) => area.Contains(new Vector2(position.x, position.z));
    }
}
