using UnityEngine;

namespace N3.Client.Testing
{
    /// <summary>
    /// Temporary visual test only (Monster03_AnimTest 씬). state 를 채우면 그 상태를 계속 반복 재생하고 머리 위에 이름을 띄웁니다.
    /// state 를 비우면 화면 왼쪽 패널로 Animator 파라미터(Speed, Attack, Hit, Die)를 직접 바꿔 전환을 확인합니다. 게임 로직 아님.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public sealed class MonsterAnimPreview : MonoBehaviour
    {
        [Tooltip("반복 재생할 Animator 상태 이름. 비우면 조작 패널 모드")]
        [SerializeField] private string state;
        [Tooltip("상태가 있는 레이어 (Hit 는 1)")]
        [SerializeField] private int layer;
        [Tooltip("Speed 파라미터. Walk·Run 은 이 값이 없으면 컨트롤러가 Idle 로 돌려보냄")]
        [SerializeField] private float speed;

        private Animator _animator;
        private float _replayAt = -1f;

        private void Awake() => _animator = GetComponent<Animator>();

        private void Update()
        {
            _animator.SetFloat("Speed", speed);
            if (string.IsNullOrEmpty(state)) return;

            var info = _animator.GetCurrentAnimatorStateInfo(layer);
            if (!info.IsName(state))
            {
                // Spawn·Attack·Hit 처럼 끝나면 다른 상태로 넘어가는 클립은 다시 시작
                _replayAt = -1f;
                _animator.Play(state, layer, 0f);
                return;
            }
            if (info.loop || info.normalizedTime < 1f) return;
            // Death 처럼 마지막 자세를 유지하는 클립은 1초 보여준 뒤 다시 시작
            if (_replayAt < 0f) _replayAt = Time.time + 1f;
            else if (Time.time >= _replayAt)
            {
                _replayAt = -1f;
                _animator.Play(state, layer, 0f);
            }
        }

        private void OnGUI()
        {
            if (string.IsNullOrEmpty(state))
            {
                DrawPanel();
                return;
            }
            var cam = Camera.main;
            if (cam == null) return;
            var body = GetComponentInChildren<Renderer>();
            var p = cam.WorldToScreenPoint(body ? body.bounds.center + Vector3.up * (body.bounds.extents.y + 0.3f) : transform.position);
            if (p.z < 0f) return;
            GUI.Label(new Rect(p.x - 50f, Screen.height - p.y - 10f, 100f, 20f), state, Centered);
        }

        private void DrawPanel()
        {
            GUILayout.BeginArea(new Rect(10f, 10f, 260f, 250f), GUI.skin.box);
            GUILayout.Label("앞줄 조작용 몬스터");
            GUILayout.Label($"Speed {speed:0.00}  (Walk ≥0.05, Run ≥0.45)");
            speed = GUILayout.HorizontalSlider(speed, 0f, 1f);
            if (GUILayout.Button("Attack")) _animator.SetTrigger("Attack");
            if (GUILayout.Button("Hit (입·턱만)")) _animator.SetTrigger("Hit");
            if (GUILayout.Button("Die → Death01")) Die(0);
            if (GUILayout.Button("Die → Death02")) Die(1);
            if (GUILayout.Button("처음부터 (Spawn)"))
            {
                _animator.Rebind();
                speed = 0f;
            }
            GUILayout.Label("뒷줄: 클립별 반복 재생");
            GUILayout.EndArea();
        }

        private void Die(int index)
        {
            _animator.SetInteger("DeathIndex", index);
            _animator.SetTrigger("Die");
        }

        private static GUIStyle _centered;
        private static GUIStyle Centered => _centered ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
    }
}
