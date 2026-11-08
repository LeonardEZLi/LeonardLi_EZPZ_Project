using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Scene-aware action music for the basketball menu and both control modes.</summary>
public sealed class BasketballMusic : MonoBehaviour
{
    // The licensed tracks are fully mastered; these levels keep game cues audible.
    private const float MenuVolume = 0.18f;
    private const float CourtVolume = 0.09f;
    private static BasketballMusic instance;
    private readonly AudioSource[] sources = new AudioSource[2];
    private AudioClip[] courtPlaylist;
    private AudioClip menuClip;
    private Coroutine transition;
    private int activeSource;
    private int courtIndex;
    private bool onCourt;
    private bool inBasketballScene;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (instance != null) return;
        GameObject music = new GameObject("Basketball Music");
        DontDestroyOnLoad(music);
        instance = music.AddComponent<BasketballMusic>();
        instance.Configure(SceneManager.GetActiveScene());
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        menuClip = Resources.Load<AudioClip>("BasketballMusic/Menu - Action Track");
        courtPlaylist = Resources.LoadAll<AudioClip>("BasketballMusic");
        System.Array.Sort(courtPlaylist, (a, b) => string.CompareOrdinal(a.name, b.name));
        int count = 0;
        foreach (AudioClip clip in courtPlaylist)
            if (clip != null && clip.name.StartsWith("Court - ")) count++;
        AudioClip[] filtered = new AudioClip[count];
        int next = 0;
        foreach (AudioClip clip in courtPlaylist)
            if (clip != null && clip.name.StartsWith("Court - ")) filtered[next++] = clip;
        courtPlaylist = filtered;
        for (int i = 0; i < sources.Length; i++)
        {
            sources[i] = gameObject.AddComponent<AudioSource>();
            sources[i].playOnAwake = false;
            sources[i].spatialBlend = 0f;
            sources[i].loop = false;
            sources[i].volume = 0f;
        }
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (instance == this) instance = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Configure(scene);

    private void Configure(Scene scene)
    {
        bool menu = scene.name == "Basketball Home";
        bool court = scene.name == "Basketball Computer" || scene.name == "Basketball VR";
        if (!menu && !court)
        {
            inBasketballScene = false;
            if (transition != null) StopCoroutine(transition);
            transition = StartCoroutine(FadeOut());
            return;
        }
        if (court && onCourt && inBasketballScene) return;
        onCourt = court;
        inBasketballScene = true;
        AudioClip next = menu ? menuClip : NextCourtClip();
        if (next != null) ChangeTrack(next, menu ? MenuVolume : CourtVolume);
    }

    private AudioClip NextCourtClip()
    {
        if (courtPlaylist == null || courtPlaylist.Length == 0) return null;
        AudioClip clip = courtPlaylist[courtIndex % courtPlaylist.Length];
        courtIndex++;
        return clip;
    }

    private void Update()
    {
        if (!inBasketballScene || transition != null || !onCourt) return;
        AudioSource current = sources[activeSource];
        if (current.isPlaying && current.clip != null &&
            current.time < current.clip.length - 1.35f) return;
        AudioClip next = NextCourtClip();
        if (next != null) ChangeTrack(next, CourtVolume);
    }

    private void ChangeTrack(AudioClip clip, float targetVolume)
    {
        if (transition != null) StopCoroutine(transition);
        int next = 1 - activeSource;
        sources[next].Stop();
        sources[next].clip = clip;
        sources[next].volume = 0f;
        sources[next].loop = !onCourt;
        sources[next].Play();
        transition = StartCoroutine(Crossfade(activeSource, next, targetVolume));
    }

    private IEnumerator Crossfade(int previous, int next, float targetVolume)
    {
        float oldVolume = sources[previous].volume;
        float elapsed = 0f;
        const float duration = 1.35f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float blend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration));
            sources[previous].volume = oldVolume * (1f - blend);
            sources[next].volume = targetVolume * blend;
            yield return null;
        }
        sources[previous].Stop();
        sources[next].volume = targetVolume;
        activeSource = next;
        transition = null;
    }

    private IEnumerator FadeOut()
    {
        float a = sources[0].volume;
        float b = sources[1].volume;
        float elapsed = 0f;
        while (elapsed < 0.5f)
        {
            elapsed += Time.unscaledDeltaTime;
            float blend = Mathf.Clamp01(elapsed / 0.5f);
            sources[0].volume = a * (1f - blend);
            sources[1].volume = b * (1f - blend);
            yield return null;
        }
        sources[0].Stop();
        sources[1].Stop();
        transition = null;
    }
}
