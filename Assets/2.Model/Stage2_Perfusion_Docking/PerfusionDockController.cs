using UnityEngine;

[DisallowMultipleComponent]
public sealed class PerfusionDockController : MonoBehaviour
{
    [SerializeField] Transform[] cornerDecks;
    [SerializeField] Renderer[] dockingSignals;
    [SerializeField] Collider[] cornerColliders;
    [SerializeField] Material dockedMaterial;
    [SerializeField] Material warningMaterial;
    [SerializeField] bool previewOnPlay;

    PerfusionWaveDeck deck;
    float previewTime;

    void Awake() => Initialize();

    void Initialize()
    {
        deck ??= new PerfusionWaveDeck(transform,cornerDecks,dockingSignals,cornerColliders,dockedMaterial,warningMaterial);
    }

    // Called by the host-side Stage 2 wave controller after resolving player positions.
    public void TickWave(float elapsed,float deltaSeconds,Vector3 playerOne,Vector3 playerTwo)
    {
        Initialize();
        deck.Tick(elapsed,deltaSeconds,ToFloor(playerOne),ToFloor(playerTwo));
    }

    public bool IsWalkable(Vector3 worldPoint)
    {
        Initialize();
        return deck.IsWalkable(ToFloor(worldPoint));
    }

    public void SamplePreview(float waveSeconds)
    {
        Initialize();
        deck.Preview(waveSeconds);
    }

    Vector2 ToFloor(Vector3 worldPoint)
    {
        Vector3 point=transform.InverseTransformPoint(worldPoint);
        return new Vector2(point.x,point.z);
    }

    void Update()
    {
        if (!previewOnPlay) return;
        previewTime=Mathf.Repeat(previewTime+Time.deltaTime*6f,180f);
        SamplePreview(previewTime);
    }

    void OnGUI()
    {
        if (!previewOnPlay) return;
        int time=Mathf.FloorToInt(previewTime);
        GUI.Box(new Rect(15,15,490,54),$"GRAFTWAKE  /  02  PERFUSION HALL  /  {time/60:00}:{time%60:00}");
        GUI.Label(new Rect(28,42,462,24),PerfusionWaveDeck.Cue(previewTime));
    }
}
