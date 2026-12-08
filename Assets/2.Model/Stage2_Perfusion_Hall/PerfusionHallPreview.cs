using UnityEngine;

// This component belongs to the review scene. The stage prefab uses the game's own wave driver.
public sealed class PerfusionHallPreview : MonoBehaviour
{
    [SerializeField] PerfusionDockController floor;
    [SerializeField] GameObject entryDoors;
    [SerializeField] GameObject exitDoors;
    [SerializeField] AnimationClip entryMotion;
    [SerializeField] AnimationClip exitMotion;

    float elapsed;

    void Start() => Sample(0);

    void Update()
    {
        elapsed=Mathf.Repeat(elapsed+Time.deltaTime,35f);
        Sample(elapsed);
    }

    void Sample(float seconds)
    {
        floor.SamplePreview(Mathf.Min(seconds*6f,180));
        entryMotion.SampleAnimation(entryDoors,Mathf.Min(seconds,entryMotion.length));
        exitMotion.SampleAnimation(exitDoors,Mathf.Clamp(seconds-30f,0,exitMotion.length));
    }

    void OnGUI()
    {
        int time=Mathf.Min(Mathf.FloorToInt(elapsed*6f),180);
        GUI.Box(new Rect(15,15,520,61),$"GRAFTWAKE / 02 PERFUSION HALL / {time/60:00}:{time%60:00}");
        GUI.Label(new Rect(28,44,490,23),time>=180?"Wave complete. Departure doors open.":PerfusionWaveDeck.Cue(time));
    }
}
