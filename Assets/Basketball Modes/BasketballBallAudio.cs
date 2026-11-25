using System;
using UnityEngine;

/// <summary>Velocity-sensitive hardwood bounce for basketball scene balls.</summary>
public sealed class BasketballBallAudio : MonoBehaviour
{
    private AudioClip floorClip;
    private AudioSource impactSource;
    private AudioSource[] originalFloorSources;
    private bool[] originalMuteStates;
    private Holdable holdable;
    private Collider courtFloor;
    private float lastImpactTime = -10f;
    private bool vrDribbling;
    public bool VRDribbleHitFloor { get; private set; }
    public event Action<Holdable, Collider> ShotSurfaceContact;

    public void BeginVRDribble()
    {
        vrDribbling = true;
        VRDribbleHitFloor = false;
    }

    public void EndVRDribble()
    {
        vrDribbling = false;
        VRDribbleHitFloor = false;
    }

    public void PlayDribble(float strength)
    {
        if (floorClip == null || impactSource == null ||
            Time.time - lastImpactTime < 0.10f) return;
        lastImpactTime = Time.time;
        impactSource.pitch = UnityEngine.Random.Range(0.92f, 1.06f);
        impactSource.PlayOneShot(floorClip, Mathf.Lerp(0.16f, 0.34f,
            Mathf.Clamp01(strength)));
    }

    public void Initialize(AudioClip clip, Collider floor)
    {
        floorClip = clip;
        courtFloor = floor;
        holdable = GetComponent<Holdable>();
        AudioSource[] existing = GetComponents<AudioSource>();
        int count = 0;
        foreach (AudioSource source in existing)
            if (source.clip == floorClip) count++;
        originalFloorSources = new AudioSource[count];
        originalMuteStates = new bool[count];
        int index = 0;
        foreach (AudioSource source in existing)
        {
            if (source.clip != floorClip) continue;
            originalFloorSources[index] = source;
            originalMuteStates[index++] = source.mute;
            source.mute = true;
        }
        impactSource = gameObject.AddComponent<AudioSource>();
        impactSource.playOnAwake = false;
        impactSource.spatialBlend = 0.85f;
        impactSource.minDistance = 1.5f;
        impactSource.maxDistance = 22f;
        impactSource.dopplerLevel = 0f;
    }

    private void OnCollisionEnter(Collision collision)
    {
        Collider other = collision.collider;
        if (other != null && holdable != null && !holdable.moving &&
            (other.name.Contains("Rim") || other.name.Contains("Backboard")))
            ShotSurfaceContact?.Invoke(holdable, other);
        if (other == null ||
            (other != courtFloor &&
             other.name.IndexOf("floor", StringComparison.OrdinalIgnoreCase) < 0))
            return;
        if (vrDribbling) VRDribbleHitFloor = true;
        if (floorClip == null || impactSource == null ||
            (holdable != null && holdable.moving && !vrDribbling) ||
            Time.time - lastImpactTime < 0.075f) return;
        float speed = collision.relativeVelocity.magnitude;
        if (speed < 0.55f) return;
        lastImpactTime = Time.time;
        float strength = Mathf.InverseLerp(0.55f, 8f, speed);
        impactSource.pitch = Mathf.Lerp(0.88f, 1.10f, strength) *
            UnityEngine.Random.Range(0.96f, 1.04f);
        impactSource.PlayOneShot(floorClip, Mathf.Lerp(0.10f, 0.40f, strength));
    }

    private void OnDestroy()
    {
        if (originalFloorSources == null) return;
        for (int index = 0; index < originalFloorSources.Length; index++)
            if (originalFloorSources[index] != null)
                originalFloorSources[index].mute = originalMuteStates[index];
    }
}
