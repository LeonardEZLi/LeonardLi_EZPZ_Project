using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// One quiet selection cue shared by the cover and the guided tutorial.
public sealed class BasketballUISound : MonoBehaviour
{
    private static BasketballUISound instance;
    private AudioSource source;
    private AudioClip clickClip;
    private float lastClickTime = -10f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (instance == null)
        {
            GameObject root = new GameObject("Basketball UI Sound");
            DontDestroyOnLoad(root);
            instance = root.AddComponent<BasketballUISound>();
        }
        instance.AttachSceneButtons(SceneManager.GetActiveScene());
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        clickClip = Resources.Load<AudioClip>("BasketballUI/Select");
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (instance == this) instance = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => AttachSceneButtons(scene);

    private void AttachSceneButtons(Scene scene)
    {
        if (scene.name != "Basketball Home" && scene.name != "Basketball Computer" &&
            scene.name != "Basketball VR") return;
        foreach (Button button in FindObjectsByType<Button>(FindObjectsInactive.Include))
            if (button.gameObject.scene == scene) Attach(button);
    }

    public static void Attach(Button button)
    {
        if (button != null && button.GetComponent<BasketballButtonSound>() == null)
            button.gameObject.AddComponent<BasketballButtonSound>();
    }

    public static void Play()
    {
        if (instance != null && instance.source != null && instance.clickClip != null)
        {
            if (Time.unscaledTime - instance.lastClickTime < 0.07f) return;
            instance.lastClickTime = Time.unscaledTime;
            instance.source.PlayOneShot(instance.clickClip, 0.20f);
        }
    }
}

public sealed class BasketballButtonSound : MonoBehaviour,
    IPointerDownHandler, ISubmitHandler
{
    public void OnPointerDown(PointerEventData eventData) => BasketballUISound.Play();
    public void OnSubmit(BaseEventData eventData) => BasketballUISound.Play();
}
