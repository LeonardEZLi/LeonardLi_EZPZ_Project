using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

public sealed partial class BasketballModeCoach
{
    private const int courtMapPixels = 256;
    private const float courtHalfWidth = 7.62f;
    private const float courtHalfLength = 14.65f;
    private const float hoopFromBaseline = 1.5442f;
    private const float threePointRadius = 6.71f;
    private const float deepThreeRadius = 8.74f;
    private const float keyHalfWidth = 2.44f;
    private const float keyDepth = 5.79f;

    private GameObject courtMapRoot;
    private RectTransform courtMapImageRect;
    private Image courtMapHighlight;
    private Image courtMapPlayer;
    private Image courtMapPlayerHalo;
    private Sprite courtMapSprite;
    private Sprite[] courtMapHighlightSprites;
    private Sprite courtMapDotSprite;
    private Texture2D courtMapTexture;
    private Texture2D courtMapDotTexture;
    private Texture2D[] courtMapHighlightTextures;
    private Button tutorialSkipButton;
    private Transform[] celebrationEmitters;
    private ParticleSystem[] celebrationSmoke;
    private AudioSource celebrationChime;
    private AudioClip goalHornClip;
    private readonly Dictionary<InteractableTrigger, UnityAction> celebrationListeners =
        new Dictionary<InteractableTrigger, UnityAction>();
    private float nextCelebrationTime;

    private void InitializeCourtHud()
    {
        Canvas canvas = tutorialText != null
            ? tutorialText.GetComponentInParent<Canvas>() : null;
        if (canvas != null)
        {
            if (mode == ControlMode.VR)
            {
                GraphicRaycaster screenRaycaster = canvas.GetComponent<GraphicRaycaster>();
                if (screenRaycaster != null) screenRaycaster.enabled = false;
                if (canvas.GetComponent<TrackedDeviceGraphicRaycaster>() == null)
                    canvas.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
            }
            CreateCourtMiniMap(canvas);
            CreateHomeControls(canvas);
        }
        InitializeCourtCelebration();
    }

    private void UpdateCourtHud()
    {
        if (mode == ControlMode.Computer && Keyboard.current != null)
        {
            if (Keyboard.current.hKey.wasPressedThisFrame)
            {
                ReturnHome();
                return;
            }
            if (Keyboard.current.tKey.wasPressedThisFrame)
            {
                BasketballUISound.Play();
                SkipTutorialFromHud();
            }
        }
        if (courtMapImageRect == null) return;
        Vector3 mapPosition = ApproachPosition();
        Transform rim = NearestRim(mapPosition);
        if (rim == null) return;
        Vector3 centre = HoopOpening(rim);
        Vector3 middle = northRim != null && southRim != null
            ? (HoopOpening(northRim) + HoopOpening(southRim)) * 0.5f
            : centre + (rim == northRim ? Vector3.back : Vector3.forward) * courtHalfLength;
        Vector3 away = middle - centre;
        away.y = 0f;
        if (away.sqrMagnitude < 0.01f) away = rim == northRim ? Vector3.back : Vector3.forward;
        away.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, away).normalized;
        Vector3 relative = mapPosition - centre;
        Vector2 normalized = new Vector2(
            Mathf.Clamp01(0.5f + Vector3.Dot(relative, right) / (courtHalfWidth * 2f)),
            Mathf.Clamp01((Vector3.Dot(relative, away) + hoopFromBaseline) / courtHalfLength));
        courtMapPlayer.rectTransform.anchorMin = courtMapPlayer.rectTransform.anchorMax = normalized;
        courtMapPlayer.rectTransform.anchoredPosition = Vector2.zero;
        courtMapPlayerHalo.rectTransform.anchorMin = courtMapPlayerHalo.rectTransform.anchorMax = normalized;
        courtMapPlayerHalo.rectTransform.anchoredPosition = Vector2.zero;

        if (tutorialSkipButton != null)
        {
            bool tutorialOpen = guidePhase != GuidePhase.Finished;
            tutorialSkipButton.transform.parent.gameObject.SetActive(tutorialOpen);
        }
    }

    private void CreateCourtMiniMap(Canvas canvas)
    {
        courtMapRoot = NewImage("Half court map", canvas.transform,
            new Color(0.015f, 0.045f, 0.07f, 0.92f));
        RectTransform root = (RectTransform)courtMapRoot.transform;
        root.anchorMin = root.anchorMax = new Vector2(1f, 0f);
        root.pivot = new Vector2(1f, 0f);
        root.anchoredPosition = new Vector2(-22f, 22f);
        root.sizeDelta = new Vector2(258f, 252f);

        TextMeshProUGUI title = NewText("Court map title", root, tutorialText.font,
            17f, Color.white, 0f, 113f, 238f, 26f,
            TextAlignmentOptions.Center, FontStyles.Bold);
        title.text = "SHOT CHANCE BY AREA";
        GameObject outline = NewImage("Court map outline", root,
            new Color(0.84f, 0.92f, 0.94f, 0.8f));
        Center((RectTransform)outline.transform, 226f, 198f, 0f, -8f);
        GameObject field = NewImage("Court map field", outline.transform,
            new Color(0.06f, 0.09f, 0.11f));
        Stretch((RectTransform)field.transform, 2f);
        Image mapImage = field.GetComponent<Image>();
        courtMapImageRect = (RectTransform)field.transform;
        Center(courtMapImageRect, 200f, 188f, 0f, 0f);
        courtMapSprite = BuildCourtMapSprite();
        mapImage.sprite = courtMapSprite;
        mapImage.color = Color.white;
        mapImage.type = Image.Type.Simple;
        mapImage.preserveAspect = false;
        mapImage.raycastTarget = false;

        GameObject highlight = NewImage("Court map tutorial highlight", field.transform,
            new Color(1f, 1f, 1f, 1f));
        Stretch((RectTransform)highlight.transform, 0f);
        courtMapHighlight = highlight.GetComponent<Image>();
        courtMapHighlight.raycastTarget = false;
        courtMapHighlight.enabled = false;

        courtMapDotSprite = BuildCircleSprite(32, Color.white);
        GameObject halo = NewImage("Player map marker outline", field.transform,
            new Color(0.015f, 0.04f, 0.055f, 0.98f));
        courtMapPlayerHalo = halo.GetComponent<Image>();
        courtMapPlayerHalo.sprite = courtMapDotSprite;
        courtMapPlayerHalo.rectTransform.anchorMin = courtMapPlayerHalo.rectTransform.anchorMax =
            new Vector2(0.5f, 0.5f);
        courtMapPlayerHalo.rectTransform.sizeDelta = new Vector2(19f, 19f);
        courtMapPlayerHalo.raycastTarget = false;
        GameObject player = NewImage("Player map marker", field.transform,
            new Color(0.92f, 1f, 1f, 1f));
        courtMapPlayer = player.GetComponent<Image>();
        courtMapPlayer.sprite = courtMapDotSprite;
        courtMapPlayer.rectTransform.anchorMin = courtMapPlayer.rectTransform.anchorMax =
            new Vector2(0.5f, 0.5f);
        courtMapPlayer.rectTransform.sizeDelta = new Vector2(12f, 12f);
        courtMapPlayer.raycastTarget = false;

        TextMeshProUGUI legend = NewText("Court map legend", root, tutorialText.font,
            9f, Color.white, 0f, -119f, 248f, 22f,
            TextAlignmentOptions.Center, FontStyles.Bold);
        legend.text = "<color=#59E887>CLOSE / HIGH</color>  <color=#FFD34E>MID</color>  " +
            "<color=#FF655B>3PT / LOW</color>  <color=#B8C1C9>DEEP / VERY LOW</color>";
    }

    private Sprite BuildCourtMapSprite()
    {
        courtMapTexture = new Texture2D(courtMapPixels, courtMapPixels,
            TextureFormat.RGBA32, false);
        courtMapTexture.name = "Half court zones and lines";
        courtMapTexture.filterMode = FilterMode.Bilinear;
        Color[] pixels = new Color[courtMapPixels * courtMapPixels];
        for (int y = 0; y < courtMapPixels; y++)
        for (int x = 0; x < courtMapPixels; x++)
        {
            Vector2 court = PixelToCourt(x, y);
            pixels[y * courtMapPixels + x] = ZoneColor(court.x, court.y);
        }
        DrawCourtLine(pixels, new Vector2(-courtHalfWidth, 0f),
            new Vector2(courtHalfWidth, 0f), 1.5f);
        DrawCourtLine(pixels, new Vector2(-courtHalfWidth, courtHalfLength),
            new Vector2(courtHalfWidth, courtHalfLength), 1.5f);
        DrawCourtLine(pixels, new Vector2(-courtHalfWidth, 0f),
            new Vector2(-courtHalfWidth, courtHalfLength), 1.5f);
        DrawCourtLine(pixels, new Vector2(courtHalfWidth, 0f),
            new Vector2(courtHalfWidth, courtHalfLength), 1.5f);
        DrawCourtLine(pixels, new Vector2(-keyHalfWidth, 0f),
            new Vector2(-keyHalfWidth, keyDepth), 1.25f);
        DrawCourtLine(pixels, new Vector2(keyHalfWidth, 0f),
            new Vector2(keyHalfWidth, keyDepth), 1.25f);
        DrawCourtLine(pixels, new Vector2(-keyHalfWidth, keyDepth),
            new Vector2(keyHalfWidth, keyDepth), 1.25f);
        DrawCourtArc(pixels, new Vector2(0f, keyDepth), 1.8f,
            0f, Mathf.PI * 2f, 1f);
        DrawCourtArc(pixels, new Vector2(0f, hoopFromBaseline), 1.22f,
            0f, Mathf.PI, 0.9f);
        DrawCourtLine(pixels, new Vector2(-0.9f, hoopFromBaseline - 0.16f),
            new Vector2(0.9f, hoopFromBaseline - 0.16f), 1.2f);
        DrawCourtArc(pixels, new Vector2(0f, hoopFromBaseline), 0.225f,
            0f, Mathf.PI * 2f, 1.4f);
        float cornerJoin = hoopFromBaseline +
            Mathf.Sqrt(threePointRadius * threePointRadius - 6.6f * 6.6f);
        DrawCourtLine(pixels, new Vector2(-6.6f, 0f), new Vector2(-6.6f, cornerJoin), 1.3f);
        DrawCourtLine(pixels, new Vector2(6.6f, 0f), new Vector2(6.6f, cornerJoin), 1.3f);
        for (int i = 0; i < 160; i++)
        {
            float x = Mathf.Lerp(-6.6f, 6.6f, i / 159f);
            float y = hoopFromBaseline +
                Mathf.Sqrt(threePointRadius * threePointRadius - x * x);
            DrawCourtPoint(pixels, new Vector2(x, y), 1.4f, Color.white);
        }
        DrawCourtArc(pixels, new Vector2(0f, courtHalfLength), 1.8f,
            Mathf.PI, Mathf.PI * 2f, 0.9f);
        courtMapTexture.SetPixels(pixels);
        courtMapTexture.Apply(false, false);
        return Sprite.Create(courtMapTexture,
            new Rect(0f, 0f, courtMapPixels, courtMapPixels),
            new Vector2(0.5f, 0.5f), courtMapPixels);
    }

    private Color ZoneColor(float x, float y)
    {
        switch (ZoneIndex(x, y))
        {
            case 0: return new Color(0.10f, 0.58f, 0.27f, 1f);
            case 1: return new Color(0.83f, 0.58f, 0.05f, 1f);
            case 2: return new Color(0.78f, 0.13f, 0.10f, 1f);
            default: return new Color(0.13f, 0.17f, 0.21f, 1f);
        }
    }

    private int ZoneIndex(float x, float y)
    {
        float distance = Vector2.Distance(new Vector2(x, y),
            new Vector2(0f, hoopFromBaseline));
        if (distance <= finishRadius) return 0;
        const float deepLineTolerance = 0.06f;
        float cornerJoin = hoopFromBaseline +
            Mathf.Sqrt(threePointRadius * threePointRadius - 6.6f * 6.6f);
        bool outsideThree = Mathf.Abs(x) >= 6.6f
            ? y <= cornerJoin + deepLineTolerance
                ? Mathf.Abs(x) >= 6.6f
                : distance >= threePointRadius
            : distance >= threePointRadius;
        if (!outsideThree) return 1;
        return distance <= deepThreeRadius ? 2 : 3;
    }

    private void SetMiniMapHighlight(int zone)
    {
        if (courtMapHighlight == null) return;
        if (zone < 0 || zone > 5)
        {
            courtMapHighlight.enabled = false;
            return;
        }
        if (courtMapHighlightSprites == null)
            BuildCourtMapHighlights();
        courtMapHighlight.sprite = courtMapHighlightSprites[zone];
        Color[] zoneColors = {
            new Color(0.45f, 1f, 0.58f, 0.82f),
            new Color(1f, 0.89f, 0.36f, 0.82f),
            new Color(1f, 0.45f, 0.36f, 0.82f),
            new Color(0.36f, 0.91f, 1f, 0.82f),
            new Color(0.86f, 0.62f, 1f, 0.82f),
            new Color(0.38f, 0.9f, 0.92f, 0.76f)
        };
        courtMapHighlight.color = zoneColors[zone];
        courtMapHighlight.enabled = true;
    }

    private void BuildCourtMapHighlights()
    {
        courtMapHighlightTextures = new Texture2D[6];
        courtMapHighlightSprites = new Sprite[6];
        for (int zone = 0; zone < 6; zone++)
        {
            Color[] pixels = new Color[courtMapPixels * courtMapPixels];
            for (int y = 0; y < courtMapPixels; y++)
            for (int x = 0; x < courtMapPixels; x++)
            {
                Vector2 court = PixelToCourt(x, y);
                if (IsMiniMapTutorialZone(zone, court))
                    pixels[y * courtMapPixels + x] = Color.white;
            }
            courtMapHighlightTextures[zone] = new Texture2D(courtMapPixels,
                courtMapPixels, TextureFormat.RGBA32, false);
            courtMapHighlightTextures[zone].name = "Court map highlight " + zone;
            courtMapHighlightTextures[zone].SetPixels(pixels);
            courtMapHighlightTextures[zone].Apply(false, false);
            courtMapHighlightSprites[zone] = Sprite.Create(
                courtMapHighlightTextures[zone],
                new Rect(0f, 0f, courtMapPixels, courtMapPixels),
                new Vector2(0.5f, 0.5f), courtMapPixels);
        }
    }

    private bool IsMiniMapTutorialZone(int zone, Vector2 court)
    {
        if (zone <= 2) return ZoneIndex(court.x, court.y) == zone;
        float rimDistance = Vector2.Distance(court,
            new Vector2(0f, hoopFromBaseline));
        if (zone == 3)
            return court.y >= hoopFromBaseline && rimDistance > closeRadius &&
                rimDistance <= finishRadius;
        if (zone == 4) return court.y >= 0f && rimDistance <= closeRadius;
        return rimDistance > closeRadius && rimDistance <= deepThreeRadius;
    }

    private Vector2 PixelToCourt(int x, int y)
    {
        return new Vector2(
            Mathf.Lerp(-courtHalfWidth, courtHalfWidth,
                x / (float)(courtMapPixels - 1)),
            Mathf.Lerp(0f, courtHalfLength,
                y / (float)(courtMapPixels - 1)));
    }

    private void DrawCourtLine(Color[] pixels, Vector2 from, Vector2 to, float width)
    {
        int steps = Mathf.CeilToInt(Vector2.Distance(from, to) * 18f);
        for (int i = 0; i <= steps; i++)
            DrawCourtPoint(pixels, Vector2.Lerp(from, to, i / (float)steps),
                width, Color.white);
    }

    private void DrawCourtArc(Color[] pixels, Vector2 centre, float radius,
        float start, float end, float width)
    {
        int steps = Mathf.CeilToInt(Mathf.Abs(end - start) * radius * 18f);
        for (int i = 0; i <= steps; i++)
        {
            float angle = Mathf.Lerp(start, end, i / (float)steps);
            DrawCourtPoint(pixels, centre + new Vector2(Mathf.Cos(angle),
                Mathf.Sin(angle)) * radius, width, Color.white);
        }
    }

    private void DrawCourtPoint(Color[] pixels, Vector2 point, float width, Color color)
    {
        Vector2 map = new Vector2(
            (point.x + courtHalfWidth) / (courtHalfWidth * 2f),
            point.y / courtHalfLength);
        int x = Mathf.RoundToInt(map.x * (courtMapPixels - 1));
        int y = Mathf.RoundToInt(map.y * (courtMapPixels - 1));
        int radius = Mathf.CeilToInt(width * 0.5f);
        for (int py = y - radius; py <= y + radius; py++)
        for (int px = x - radius; px <= x + radius; px++)
            if (px >= 0 && px < courtMapPixels && py >= 0 && py < courtMapPixels)
                pixels[py * courtMapPixels + px] = color;
    }

    private Sprite BuildCircleSprite(int size, Color tint)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        courtMapDotTexture = texture;
        Color[] pixels = new Color[size * size];
        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.46f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float distance = Vector2.Distance(new Vector2(x, y), center);
            float alpha = Mathf.Clamp01(radius + 0.75f - distance);
            pixels[y * size + x] = new Color(tint.r, tint.g, tint.b, alpha);
        }
        texture.SetPixels(pixels);
        texture.Apply(false, false);
        return Sprite.Create(texture, new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f), size);
    }

    private void CreateHomeControls(Canvas canvas)
    {
        TextMeshProUGUI homeLabel;
        Button homeButton = CreateCornerButton(canvas.transform, "Home", -190f,
            new Color(0.10f, 0.19f, 0.25f, 0.96f), out homeLabel);
        homeLabel.text = mode == ControlMode.Computer ? "HOME  H" : "HOME";
        homeButton.onClick.AddListener(() =>
        {
            ReturnHome();
        });
        homeButton.transform.parent.gameObject.name = "Home button frame";
        TextMeshProUGUI skipLabel;
        tutorialSkipButton = CreateCornerButton(canvas.transform, "Skip Tutorial", -64f,
            new Color(0.14f, 0.29f, 0.37f, 0.96f), out skipLabel);
        skipLabel.text = mode == ControlMode.VR ? "SKIP  B" : "SKIP  T";
        tutorialSkipButton.onClick.AddListener(() =>
        {
            BasketballUISound.Play();
            SkipTutorialFromHud();
        });
        tutorialSkipButton.transform.parent.gameObject.name = "Tutorial skip button frame";
    }

    private Button CreateCornerButton(Transform parent, string label, float x,
        Color tint, out TextMeshProUGUI text)
    {
        Button button = NewButton(label, parent, tutorialText.font, tint,
            0f, 0f, 122f, 42f, out text);
        RectTransform frame = (RectTransform)button.transform.parent;
        frame.anchorMin = frame.anchorMax = new Vector2(1f, 1f);
        frame.pivot = new Vector2(0.5f, 0.5f);
        frame.anchoredPosition = new Vector2(x, -34f);
        return button;
    }

    private Button CreateCornerButton(Transform parent, string label, float x,
        Color tint)
    {
        TextMeshProUGUI text;
        Button button = CreateCornerButton(parent, label, x, tint, out text);
        text.text = label.ToUpperInvariant();
        return button;
    }

    private void SkipTutorialFromHud()
    {
        if (guidePhase == GuidePhase.Finished) return;
        if (guidePhase == GuidePhase.Choice)
        {
            SkipGuidedTutorial();
            return;
        }
        restartInFreePractice = true;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    private void ReturnHome()
    {
        BasketballUISound.Play();
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        Time.timeScale = 1f;
        SceneManager.LoadScene("Basketball Home");
    }

    private void InitializeCourtCelebration()
    {
        celebrationEmitters = new Transform[4];
        celebrationSmoke = new ParticleSystem[4];
        int index = 0;
        Transform[] rims = { northRim, southRim };
        Transform[] backboards = { northBackboard, southBackboard };
        Vector3 courtCentre = northRim != null && southRim != null
            ? (northRim.position + southRim.position) * 0.5f : Vector3.zero;
        for (int hoop = 0; hoop < rims.Length; hoop++)
        {
            Transform rim = rims[hoop];
            if (rim == null) continue;
            Transform backboard = backboards[hoop];
            if (backboard == null) continue;
            Vector3 behindBackboard = backboard.position - courtCentre;
            behindBackboard.y = 0f;
            behindBackboard.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, behindBackboard).normalized;
            Renderer boardRenderer = backboard.GetComponent<Renderer>();
            Collider boardCollider = backboard.GetComponent<Collider>();
            Bounds boardBounds = boardRenderer != null ? boardRenderer.bounds :
                boardCollider != null ? boardCollider.bounds : new Bounds(backboard.position, Vector3.zero);
            float backboardDepth = Mathf.Abs(behindBackboard.x) * boardBounds.extents.x +
                Mathf.Abs(behindBackboard.y) * boardBounds.extents.y +
                Mathf.Abs(behindBackboard.z) * boardBounds.extents.z;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 emitterPosition = backboard.position + right * (side * 0.82f) +
                    behindBackboard * (backboardDepth + 0.22f);
                emitterPosition.y = boardBounds.max.y + 0.08f;
                if (celebrationSmokePrefab == null) continue;
                ParticleSystem smoke = Instantiate(celebrationSmokePrefab,
                    emitterPosition, Quaternion.LookRotation(Vector3.up, behindBackboard));
                smoke.gameObject.name = "Goal smoke " + rim.name + " " + side;
                ConfigureCelebrationSmoke(smoke);
                var main = smoke.main;
                main.playOnAwake = false;
                main.loop = false;
                main.duration = 1.1f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(2.4f, 3.4f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(1.1f, 1.8f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.75f, 1.2f);
                main.gravityModifier = -0.025f;
                var emission = smoke.emission;
                emission.enabled = true;
                emission.rateOverTime = 12f;
                emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 8) });
                var shape = smoke.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 12f;
                shape.radius = 0.16f;
                smoke.transform.localScale = Vector3.one;
                smoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                celebrationEmitters[index] = smoke.transform;
                celebrationSmoke[index] = smoke;
                index++;
            }
        }
        celebrationChime = gameObject.AddComponent<AudioSource>();
        celebrationChime.playOnAwake = false;
        celebrationChime.spatialBlend = 0f;
        celebrationChime.volume = 0.78f;
        goalHornClip = CreateGoalHorn();
        celebrationChime.pitch = 0.88f;

        foreach (InteractableTrigger sensor in
                 FindObjectsByType<InteractableTrigger>(FindObjectsInactive.Include))
        {
            if (!sensor.name.StartsWith("North Goal ") &&
                !sensor.name.StartsWith("South Goal ")) continue;
            InteractableTrigger captured = sensor;
            UnityAction listener = () => OnCourtGoalSensor(captured);
            sensor.onTriggerEnter.AddListener(listener);
            celebrationListeners.Add(sensor, listener);
        }
    }

    private void OnCourtGoalSensor(InteractableTrigger sensor)
    {
        if (Time.time < nextCelebrationTime || sensor == null || sensor.subject == null) return;
        Holdable ball = sensor.subject.GetComponentInParent<Holdable>();
        Rigidbody body = ball != null ? ball.GetComponent<Rigidbody>() : null;
        Transform rim = sensor.name.StartsWith("North") ? northRim : southRim;
        if (body == null || rim == null || body.linearVelocity.y >= -0.05f ||
            ball.transform.position.y >= HoopOpening(rim).y) return;
        nextCelebrationTime = Time.time + 0.8f;
        if (celebrationSmoke != null)
            foreach (ParticleSystem smoke in celebrationSmoke)
                if (smoke != null && smoke.name.Contains(rim.name))
                    smoke.Play(true);
        if (celebrationChime != null && goalHornClip != null)
            celebrationChime.PlayOneShot(goalHornClip, 0.72f);
    }

    private static AudioClip CreateGoalHorn()
    {
        const int sampleRate = 22050;
        const float duration = 0.78f;
        int count = Mathf.CeilToInt(sampleRate * duration);
        float[] samples = new float[count];
        for (int i = 0; i < count; i++)
        {
            float time = i / (float)sampleRate;
            float attack = Mathf.SmoothStep(0f, 1f, time / 0.035f);
            float release = 1f - Mathf.SmoothStep(0f, 1f,
                Mathf.Clamp01((time - 0.49f) / 0.29f));
            float bend = -7f * Mathf.Clamp01(time / duration);
            float wave = 0f;
            wave += HornVoice(392f + bend, time);
            wave += HornVoice(494f + bend * 1.18f, time);
            samples[i] = (float)System.Math.Tanh(wave * 0.72f) * attack * release * 0.46f;
        }
        AudioClip clip = AudioClip.Create("Court goal horn", count, 1,
            sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    private static float HornVoice(float fundamental, float time)
    {
        float voice = 0f;
        for (int harmonic = 1; harmonic <= 6; harmonic++)
            voice += Mathf.Sin(2f * Mathf.PI * fundamental * harmonic * time) *
                (harmonic % 2 == 0 ? 0.36f : 0.64f) / harmonic;
        return voice;
    }

    private void CleanupCourtHud()
    {
        foreach (KeyValuePair<InteractableTrigger, UnityAction> pair in celebrationListeners)
            if (pair.Key != null) pair.Key.onTriggerEnter.RemoveListener(pair.Value);
        celebrationListeners.Clear();
        if (courtMapRoot != null) Destroy(courtMapRoot);
        if (celebrationEmitters != null)
            foreach (Transform emitter in celebrationEmitters)
                if (emitter != null) Destroy(emitter.gameObject);
        if (celebrationChime != null) Destroy(celebrationChime);
        if (goalHornClip != null) Destroy(goalHornClip);
        if (courtMapSprite != null) Destroy(courtMapSprite);
        if (courtMapTexture != null) Destroy(courtMapTexture);
        if (courtMapDotSprite != null) Destroy(courtMapDotSprite);
        if (courtMapDotTexture != null) Destroy(courtMapDotTexture);
        if (courtMapHighlightSprites != null)
            foreach (Sprite sprite in courtMapHighlightSprites)
                if (sprite != null) Destroy(sprite);
        if (courtMapHighlightTextures != null)
            foreach (Texture2D texture in courtMapHighlightTextures)
                if (texture != null) Destroy(texture);
    }
}
