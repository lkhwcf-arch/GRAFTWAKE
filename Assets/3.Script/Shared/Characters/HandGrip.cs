using UnityEngine;

namespace N3.Shared.Characters
{
    /// <summary>
    /// Closes a Mixamo-rig hand (mixamorig:RightHand / LeftHand and its finger bones) into a fist around a weapon
    /// handle, whatever finger pose the animation clip has, and tells where that handle goes.
    /// Used at runtime (PlayerWeapons, after the Animator each frame) and in the editor (PlayerSetup) to compute
    /// the weapon grip with the same fist, so both agree.
    /// </summary>
    public sealed class HandGrip
    {
        private static readonly string[] Fingers = { "Index", "Middle", "Ring", "Pinky" };

        private readonly Transform _wrist;
        private readonly bool _right;
        private readonly Transform[][] _fingers = new Transform[Fingers.Length][];
        private readonly Transform[] _thumb;

        public bool Valid { get; }

        /// <summary>Weapon hand: closed fist around a grip.</summary>
        public void CurlFist(float weight) => Curl(weight, 75f, 90f, 60f);

        /// <summary>Support hand under a handguard / pump: looser wrap.</summary>
        public void CurlSupport(float weight) => Curl(weight, 55f, 65f, 40f);

        public HandGrip(Transform wrist, bool right)
        {
            _wrist = wrist;
            _right = right;
            Valid = wrist != null;
            for (int f = 0; f < Fingers.Length && Valid; f++)
            {
                _fingers[f] = Chain(wrist, wrist.name + Fingers[f]);
                Valid = _fingers[f] != null;
            }
            _thumb = Valid ? Chain(wrist, wrist.name + "Thumb") : null;
            Valid = Valid && _thumb != null;
        }

        // <hand><Finger>1 .. 4 (4 = tip end bone), each the child of the previous.
        private static Transform[] Chain(Transform wrist, string prefix)
        {
            var chain = new Transform[4];
            Transform parent = wrist;
            for (int i = 0; i < 4; i++)
            {
                chain[i] = parent.Find(prefix + (i + 1));
                if (chain[i] == null) return null;
                parent = chain[i];
            }
            return chain;
        }

        /// <summary>
        /// Bends each finger joint toward the palm by the given absolute angles (degrees, summed along the finger)
        /// and points the thumb over the curled middle finger. weight 0..1 blends from the clip pose.
        /// </summary>
        public void Curl(float weight, float knuckle, float middle, float tip)
        {
            if (!Valid || weight <= 0f) return;
            Frame(out Vector3 across, out Vector3 straight, out Vector3 palm);
            Vector3 axis = Vector3.Cross(straight, palm); // rotating straight about this turns it toward the palm
            foreach (Transform[] chain in _fingers)
            {
                float angle = 0f;
                for (int k = 0; k < 3; k++)
                {
                    angle += k == 0 ? knuckle : k == 1 ? middle : tip;
                    Aim(chain[k], chain[k + 1], Quaternion.AngleAxis(angle, axis) * straight, weight);
                }
            }
            Vector3 wrap = _fingers[1][1].position; // thumb closes over the middle finger's second joint
            for (int k = 1; k < 3; k++)
                Aim(_thumb[k], _thumb[k + 1], wrap - _thumb[k].position, weight);
        }

        private static void Aim(Transform bone, Transform child, Vector3 direction, float weight)
        {
            Vector3 current = child.position - bone.position;
            if (current.sqrMagnitude < 1e-12f || direction.sqrMagnitude < 1e-12f) return;
            Quaternion full = Quaternion.FromToRotation(current, direction) * bone.rotation;
            bone.rotation = Quaternion.Slerp(bone.rotation, full, weight);
        }

        /// <summary>
        /// Handle axis through the fist (toward the index finger), finger direction, and the fist hole center
        /// (mean of the curled finger joints). Call after Curl.
        /// </summary>
        public bool Fist(out Vector3 center, out Vector3 across, out Vector3 fingers)
        {
            center = across = fingers = default;
            if (!Valid) return false;
            Frame(out across, out fingers, out _);
            int count = 0;
            foreach (Transform[] chain in _fingers)
                foreach (Transform joint in chain)
                {
                    center += joint.position;
                    count++;
                }
            center /= count;
            return true;
        }

        /// <summary>
        /// Moves the hand (two-bone IK on arm and forearm, then wrist rotation) so the fist hole center lands on
        /// center with its index-side axis along across and the fingers pointing along straight. Call after Curl.
        /// </summary>
        public void Reach(Vector3 center, Vector3 across, Vector3 straight, float weight)
        {
            if (!Valid || weight <= 0f || _wrist.parent == null || _wrist.parent.parent == null) return;
            Fist(out Vector3 currentCenter, out _, out _);
            Frame(out _, out Vector3 currentStraight, out Vector3 currentPalm);
            across.Normalize();
            straight = Vector3.ProjectOnPlane(straight, across).normalized;
            Vector3 palm = _right ? Vector3.Cross(straight, across) : Vector3.Cross(across, straight);
            Quaternion turn = Quaternion.LookRotation(straight, palm) * Quaternion.Inverse(Quaternion.LookRotation(currentStraight, currentPalm));
            Quaternion rotation = Quaternion.Slerp(_wrist.rotation, turn * _wrist.rotation, weight);
            Vector3 position = Vector3.Lerp(_wrist.position, center - turn * (currentCenter - _wrist.position), weight);
            TwoBone(_wrist.parent.parent, _wrist.parent, _wrist, position);
            _wrist.rotation = rotation;
        }

        /// <summary>Direction from elbow to wrist. Call only when Valid.</summary>
        public Vector3 Forearm => (_wrist.position - _wrist.parent.position).normalized;

        // Upper arm and forearm reach target with the wrist, elbow kept on the side it already bends to.
        private static void TwoBone(Transform upper, Transform lower, Transform end, Vector3 target)
        {
            Vector3 a = upper.position, b = lower.position, c = end.position;
            float upperLength = (b - a).magnitude, lowerLength = (c - b).magnitude;
            Vector3 toTarget = target - a;
            if (toTarget.sqrMagnitude < 1e-12f) return;
            float distance = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(upperLength - lowerLength) + 1e-4f, upperLength + lowerLength - 1e-4f);
            Vector3 direction = toTarget.normalized;
            Vector3 bend = Vector3.ProjectOnPlane(b - a, direction);
            if (bend.sqrMagnitude < 1e-12f) bend = Vector3.ProjectOnPlane(Vector3.down, direction);
            bend.Normalize();
            float cos = Mathf.Clamp((upperLength * upperLength + distance * distance - lowerLength * lowerLength) / (2f * upperLength * distance), -1f, 1f);
            Vector3 elbow = a + direction * (upperLength * cos) + bend * (upperLength * Mathf.Sqrt(1f - cos * cos));
            upper.rotation = Quaternion.FromToRotation(b - a, elbow - a) * upper.rotation;
            lower.rotation = Quaternion.FromToRotation(end.position - lower.position, a + direction * distance - lower.position) * lower.rotation;
        }

        // across: pinky knuckle to index knuckle. straight: wrist to middle knuckle, square to across. palm: out of the palm.
        private void Frame(out Vector3 across, out Vector3 straight, out Vector3 palm)
        {
            across = _fingers[0][0].position - _fingers[3][0].position;
            straight = Vector3.ProjectOnPlane(_fingers[1][0].position - _wrist.position, across).normalized;
            // Right hand palm down with fingers forward has the index on the left: palm = straight x across.
            palm = (_right ? Vector3.Cross(straight, across) : Vector3.Cross(across, straight)).normalized;
        }
    }
}
