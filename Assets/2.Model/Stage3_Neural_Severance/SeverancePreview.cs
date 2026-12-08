using UnityEngine;

public sealed class SeverancePreview : MonoBehaviour
{
    [SerializeField] GameObject[] modules;
    [SerializeField] AnimationClip[] motions;
    float elapsed;

    public void Sample(float time)
    {
        for(int i=0;i<modules.Length;i++)
            motions[i].SampleAnimation(modules[i],Mathf.Min(time,motions[i].length));
    }

    void Start() => Sample(0);

    void Update()
    {
        elapsed=Mathf.Repeat(elapsed+Time.deltaTime,12f);
        Sample(elapsed);
    }
}
