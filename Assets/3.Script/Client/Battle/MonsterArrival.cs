using UnityEngine;

namespace N3.Client.Battle
{
    // One value per existing view. Only the model moves, never the authoritative position.
    internal struct MonsterArrival
    {
        Transform _model;
        GWShadowPool _pool;
        GWShadowPool.Slot _slot;
        Vector3 _approach;
        Quaternion _rest;
        float _elapsed, _warning;
        bool _ranged;

        internal static Transform Model(GameObject prefab, Vector3 position, Quaternion facing,
            Transform parent, GWShadowPool pool, bool ranged, out MonsterArrival arrival)
        {
            var root = new GameObject("Monster").transform;
            root.SetParent(parent, false);
            root.SetPositionAndRotation(position, facing);
            var model = Object.Instantiate(prefab, position, facing, root).transform;
            var approach = pool ? pool.Approach(position, ranged ? .95f : 1.35f) : Vector3.zero;
            arrival = new MonsterArrival
            {
                _model = model, _pool = pool, _rest = model.localRotation, _ranged = ranged,
                _approach = root.InverseTransformDirection(approach),
                _slot = pool ? pool.Rent(root, ranged ? 1.05f : 1.42f) : null
            };
            return root;
        }

        internal void Warn(float dt)
        {
            if (!_model) return;
            _warning += dt;
            Paint(Mathf.Min(.24f, _warning * .78f));
        }

        void Paint(float phase)
        {
            if (_pool && _slot != null && _slot.owner == _model.parent)
                _pool.Draw(_slot, phase);
        }

        internal void Advance(float dt)
        {
            if (!_model) return;
            _elapsed += dt;
            if (_elapsed >= 1f) { Stop(); return; }
            float start = Mathf.Min(.24f, _warning * .78f);
            Paint(Mathf.Lerp(start, 1f, _elapsed));
            Pose(_elapsed, _approach, _ranged, out var offset, out var rotation);
            _model.SetLocalPositionAndRotation(offset, rotation * _rest);
        }

        // Two short pulls, then a landing. Keep the authored Spawn clip playing underneath.
        internal static void Pose(float t, Vector3 approach, bool ranged, out Vector3 offset, out Quaternion rotation)
        {
            bool wall = approach.sqrMagnitude > .01f;
            float u = Mathf.SmoothStep(0, 1, Mathf.Clamp01(t / .84f));
            float beat = Mathf.Sin(t * 6 * Mathf.PI);
            float lift = Mathf.Clamp01(u + .045f * beat * Mathf.Sin(u * Mathf.PI));
            float reach = 1f - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.30f, .88f, t));
            float land = Mathf.Sin(Mathf.PI * Mathf.InverseLerp(.74f, 1f, t));
            float height = wall && ranged ? 3.4f : ranged ? -2.1f : -2.6f;
            float pitch = wall ? (ranged ? 68f : -64f) : -24f;
            offset = (wall ? approach : Vector3.back * .48f) * reach
                + Vector3.up * (height * (1 - lift) - .09f * land);
            rotation = Quaternion.Euler((pitch + 6 * beat) * (1 - lift) + 5 * land,
                0, 7 * beat * reach);
        }

        internal void Stop()
        {
            if (!_model) return;
            if (_pool && _slot != null && _slot.owner == _model.parent)
                GWShadowPool.Release(_slot);
            _model.SetLocalPositionAndRotation(Vector3.zero, _rest);
            this = default;
        }
    }
}
