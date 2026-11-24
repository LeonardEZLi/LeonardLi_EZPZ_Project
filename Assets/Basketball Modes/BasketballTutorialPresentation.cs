using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Court-themed central briefings and a separate, readable instruction strip.
public sealed partial class BasketballModeCoach
{
    private GameObject guideOverlay;
    private GameObject guideBanner;
    private TextMeshProUGUI guideModalTitle;
    private TextMeshProUGUI guideModalBody;
    private TextMeshProUGUI guideBannerText;
    private TextMeshProUGUI guidePrimaryLabel;
    private Button guidePrimaryButton;
    private Button guideSkipButton;
    private readonly List<Behaviour> lockedVrProviders = new List<Behaviour>();
    private bool guideControlsLocked;
    private bool vrCanvasConfigured;

    private void ConfigureVRCanvas()
    {
        if (mode != ControlMode.VR || vrCanvasConfigured ||
            tutorialText == null || Camera.main == null) return;
        Canvas canvas = tutorialText.GetComponentInParent<Canvas>();
        if (canvas == null) return;
        RectTransform root = canvas.GetComponent<RectTransform>();
        if (root == null) return;

        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        root.SetParent(Camera.main.transform, false);
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0.5f, 0.5f);
        root.sizeDelta = new Vector2(1920f, 1080f);
        root.localPosition = new Vector3(0f, 0f, 2.2f);
        root.localRotation = Quaternion.identity;
        root.localScale = Vector3.one * 0.0011f;
        vrCanvasConfigured = true;
    }

    private void BuildGuidePresentation()
    {
        if (tutorialText == null) return;
        Canvas canvas = tutorialText.GetComponentInParent<Canvas>();
        if (canvas == null) return;
        TMP_FontAsset font = tutorialText.font;
        HideGuideText();

        guideOverlay = NewImage("Training briefing overlay", canvas.transform,
            new Color(0.015f, 0.035f, 0.07f, 0.76f));
        // The briefing is modal: clicks outside its buttons cannot reach the court.
        guideOverlay.GetComponent<Image>().raycastTarget = true;
        RectTransform overlay = (RectTransform)guideOverlay.transform;
        Stretch(overlay, 0f);

        GameObject frame = NewImage("White outline", overlay,
            new Color(0.89f, 0.95f, 0.96f, 0.84f));
        RectTransform frameRect = (RectTransform)frame.transform;
        Center(frameRect, 830f, 382f, 0f, 0f);
        GameObject card = NewImage("Midnight court card", frameRect,
            new Color(0.035f, 0.09f, 0.14f, 0.98f));
        RectTransform cardRect = (RectTransform)card.transform;
        Stretch(cardRect, 1.5f);
        GameObject accent = NewImage("Court orange rule", cardRect,
            new Color(0.97f, 0.43f, 0.14f, 1f));
        RectTransform accentRect = (RectTransform)accent.transform;
        accentRect.anchorMin = new Vector2(0f, 1f);
        accentRect.anchorMax = new Vector2(1f, 1f);
        accentRect.pivot = new Vector2(0.5f, 1f);
        accentRect.anchoredPosition = Vector2.zero;
        accentRect.sizeDelta = new Vector2(0f, 8f);
        NewText("TRAINING CAMP  /  SHOT TIME", cardRect, font, 17f,
            new Color(0.98f, 0.65f, 0.36f), 0f, 142f, 750f, 31f,
            TextAlignmentOptions.Center, FontStyles.Bold);
        guideModalTitle = NewText("Briefing title", cardRect, font, 34f,
            Color.white, 0f, 80f, 740f, 58f,
            TextAlignmentOptions.Center, FontStyles.Bold);
        guideModalBody = NewText("Briefing detail", cardRect, font, 21f,
            new Color(0.82f, 0.90f, 0.93f), 0f, -12f, 720f, 112f,
            TextAlignmentOptions.Center, FontStyles.Normal);
        guidePrimaryButton = NewButton("Primary training action", cardRect, font,
            new Color(0.95f, 0.37f, 0.12f), 0f, -127f, 340f, 56f,
            out guidePrimaryLabel);
        TextMeshProUGUI skipLabel;
        guideSkipButton = NewButton("Skip training", cardRect, font,
            new Color(0.14f, 0.29f, 0.37f), 0f, -127f, 250f, 56f,
            out skipLabel);
        skipLabel.text = mode == ControlMode.VR
            ? "B  /  SKIP TUTORIAL" : "SKIP TUTORIAL";
        guideSkipButton.onClick.AddListener(SkipGuidedTutorial);
        NewText("Controller hint", cardRect, font, 14f,
            new Color(0.57f, 0.73f, 0.78f), 0f, -171f, 720f, 26f,
            TextAlignmentOptions.Center, FontStyles.Normal).text =
            mode == ControlMode.Computer ? "CLICK A BUTTON TO SELECT" :
                "RIGHT A TO CONTINUE   /   RIGHT B TO SKIP AT START";

        guideBanner = NewImage("Training instruction strip", canvas.transform,
            new Color(0.74f, 0.87f, 0.90f, 0.9f));
        RectTransform bannerFrame = (RectTransform)guideBanner.transform;
        bannerFrame.anchorMin = bannerFrame.anchorMax = new Vector2(0.5f, 1f);
        bannerFrame.pivot = new Vector2(0.5f, 1f);
        bannerFrame.anchoredPosition = new Vector2(0f, -20f);
        bannerFrame.sizeDelta = new Vector2(920f, 156f);
        GameObject bannerFill = NewImage("Instruction navy", bannerFrame,
            new Color(0.035f, 0.085f, 0.13f, 0.96f));
        Stretch((RectTransform)bannerFill.transform, 1.5f);
        GameObject sideAccent = NewImage("Instruction orange", bannerFill.transform,
            new Color(0.97f, 0.43f, 0.14f));
        RectTransform side = (RectTransform)sideAccent.transform;
        side.anchorMin = new Vector2(0f, 0f);
        side.anchorMax = new Vector2(0f, 1f);
        side.pivot = new Vector2(0f, 0.5f);
        side.anchoredPosition = Vector2.zero;
        side.sizeDelta = new Vector2(7f, 0f);
        guideBannerText = NewText("Detailed instructions", bannerFill.transform,
            font, 20f, Color.white, 0f, 0f, 860f, 128f,
            TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
        guideBanner.SetActive(false);
    }

    private static GameObject NewImage(string title, Transform parent, Color tint)
    {
        GameObject root = new GameObject(title, typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        root.transform.SetParent(parent, false);
        Image image = root.GetComponent<Image>();
        image.color = tint;
        image.raycastTarget = false;
        return root;
    }

    private static TextMeshProUGUI NewText(string title, Transform parent,
        TMP_FontAsset font, float size, Color tint, float x, float y,
        float width, float height, TextAlignmentOptions align, FontStyles style)
    {
        GameObject root = new GameObject(title, typeof(RectTransform),
            typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        root.transform.SetParent(parent, false);
        Center((RectTransform)root.transform, width, height, x, y);
        TextMeshProUGUI text = root.GetComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSize = size;
        text.enableAutoSizing = true;
        text.fontSizeMin = Mathf.Max(13f, size - 5f);
        text.fontSizeMax = size;
        text.fontStyle = style;
        text.color = tint;
        text.alignment = align;
        text.raycastTarget = false;
        return text;
    }

    private static Button NewButton(string title, Transform parent,
        TMP_FontAsset font, Color tint, float x, float y,
        float width, float height, out TextMeshProUGUI label)
    {
        GameObject outline = NewImage(title + " outline", parent,
            new Color(0.92f, 0.96f, 0.97f, 0.95f));
        Center((RectTransform)outline.transform, width + 3f, height + 3f, x, y);
        GameObject buttonRoot = NewImage(title, outline.transform, tint);
        Stretch((RectTransform)buttonRoot.transform, 1.5f);
        Image image = buttonRoot.GetComponent<Image>();
        image.raycastTarget = true;
        Button button = buttonRoot.AddComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.colors = new ColorBlock
        {
            normalColor = Color.white,
            highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f),
            pressedColor = new Color(0.77f, 0.77f, 0.77f, 1f),
            selectedColor = Color.white,
            disabledColor = Color.gray,
            colorMultiplier = 1f,
            fadeDuration = 0.09f
        };
        label = NewText(title + " label", buttonRoot.transform, font, 19f,
            Color.white, 0f, 0f, width - 16f, height - 7f,
            TextAlignmentOptions.Center, FontStyles.Bold);
        BasketballUISound.Attach(button);
        return button;
    }

    private static void Center(RectTransform rect, float width, float height,
        float x, float y)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static void Stretch(RectTransform rect, float inset)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);
    }

    private void PresentChoice()
    {
        if (guideOverlay == null) return;
        guideOverlay.SetActive(true);
        guideBanner.SetActive(false);
        guideModalTitle.text = "YOUR COURT. YOUR START.";
        guideModalBody.text = "Learn the entrance, shot zones and every finish through guided practice.\nChoose how you want to begin.";
        guidePrimaryLabel.text = mode == ControlMode.VR
            ? "A  /  START TUTORIAL" : "START TUTORIAL";
        guidePrimaryButton.onClick.RemoveAllListeners();
        guidePrimaryButton.onClick.AddListener(BeginGuidedTutorial);
        guideSkipButton.transform.parent.gameObject.SetActive(true);
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        RectTransform primary = (RectTransform)guidePrimaryButton.transform.parent;
        RectTransform skip = (RectTransform)guideSkipButton.transform.parent;
        primary.anchoredPosition = new Vector2(-154f, -127f);
        skip.anchoredPosition = new Vector2(170f, -127f);
        primary.sizeDelta = new Vector2(304f, 59f);
        skip.sizeDelta = new Vector2(260f, 59f);
        LockGuideControls(true);
    }

    private void PresentIntro(GuideStage stage)
    {
        guideOverlay.SetActive(true);
        guideBanner.SetActive(false);
        guideSkipButton.transform.parent.gameObject.SetActive(false);
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        ((RectTransform)guidePrimaryButton.transform.parent).anchoredPosition =
            new Vector2(0f, -127f);
        guideModalTitle.text = GuideTitle(stage);
        guideModalBody.text = GuideIntro(stage);
        guidePrimaryLabel.text = mode == ControlMode.VR
            ? "PRESS A TO START" : "CLICK HERE TO START";
        guidePrimaryButton.onClick.RemoveAllListeners();
        guidePrimaryButton.onClick.AddListener(StartCurrentStep);
        LockGuideControls(true);
    }

    private void PresentSuccess(GuideStage stage)
    {
        guideOverlay.SetActive(true);
        guideBanner.SetActive(false);
        guideSkipButton.transform.parent.gameObject.SetActive(false);
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        guideModalTitle.text = stage == GuideStage.FinishChallenge ?
            "TUTORIAL COMPLETE" : "GREAT WORK";
        guideModalBody.text = GuideSuccess(stage);
        guidePrimaryLabel.text = stage == GuideStage.FinishChallenge ?
            (mode == ControlMode.VR ? "A  /  FREE PRACTICE" : "START FREE PRACTICE") :
            (mode == ControlMode.VR ? "PRESS A TO CONTINUE" : "CLICK TO CONTINUE");
        guidePrimaryButton.onClick.RemoveAllListeners();
        guidePrimaryButton.onClick.AddListener(ContinueAfterSuccess);
        LockGuideControls(true);
        if (mode == ControlMode.Computer)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    private string GuideTitle(GuideStage stage)
    {
        switch (stage)
        {
            case GuideStage.Door: return "01  /  ENTER THE COURT";
            case GuideStage.CentreBall: return "02  /  PICK UP THE BALL";
            case GuideStage.FreeThrow: return "03  /  SHOOTING";
            case GuideStage.Layup: return "04  /  LAYUP AND FLOATER";
            case GuideStage.RunDunk: return "05  /  TWO WAYS TO DUNK";
            case GuideStage.StartChallenge: return "06  /  THE 60-SECOND RUN";
            default: return "SHOT TIME";
        }
    }

    private string GuideIntro(GuideStage stage)
    {
        switch (stage)
        {
            case GuideStage.Door: return "Outside the arena, find the entrance control.\nOpen the door yourself to begin.";
            case GuideStage.CentreBall: return "Enter the court, then pick up the centre ball.\nSix spare balls are placed at the two ends of the court.";
            case GuideStage.ReserveBalls: return "Six spare balls are placed at the two ends of the court.\nTake a moment to see where they are.";
            case GuideStage.FreeThrow: return mode == ControlMode.VR
                ? "Move into the highlighted shooting area. Press trigger again and raise the ball. You can bring your other controller close without pressing its trigger. Swing up toward the basket and release the shooting trigger.\nMake a basket to continue."
                : "Move into the highlighted shooting area and make a basket.\nThen learn about the inside, mid-range and three-point areas.";
            case GuideStage.ShotZones: return mode == ControlMode.VR
                ? "Watch the highlighted paint, mid-range and three-point areas.\nLook down at each floor area, then up at the basket."
                : "Watch the highlighted paint, mid-range and three-point areas.\nAt each stop, the view moves from the floor to the hoop.";
            case GuideStage.Layup: return mode == ControlMode.VR
                ? "Pick up a ball and press trigger again. Run toward the hoop, raise your shooting arm and release trigger while moving.\nThen pick up another ball for a close floater."
                : "Pick up a ball and make a moving three-step layup.\nThen pick up another ball for a close floater.";
            case GuideStage.Floater: return mode == ControlMode.VR
                ? "Pick up another ball and stop close to the hoop. Press trigger again, gently lift your shooting hand and release during the upward motion."
                : "Pick up a ball and stop close to the hoop.\nUse the normal shot control for a soft floater.";
            case GuideStage.RunDunk: return mode == ControlMode.VR
                ? "Pick up a ball, press trigger again and sprint toward the hoop with left stick click. Lift your shooting arm toward the rim and release trigger while moving.\nThen try a standing dunk."
                : "Pick up a ball and sprint toward the hoop for a three-step dunk.\nThen pick up another ball for a standing dunk under the rim.";
            case GuideStage.StandingDunk: return mode == ControlMode.VR
                ? "Pick up a ball close to the rim and stop. Hold left stick click, press trigger again, lift your shooting hand toward the rim and release trigger during the lift."
                : "Take a ball directly under the near side of the rim.\nStop, then use the special finish control.";
            case GuideStage.StartChallenge: return "Try your first 60-second challenge.\nPick up a ball and use the indicated control to begin.";
            default: return "Follow the on-screen instructions.";
        }
    }

    private string GuideSuccess(GuideStage stage)
    {
        switch (stage)
        {
            case GuideStage.Door: return "You learned how to use the entrance control and open the court.";
            case GuideStage.CentreBall: return "You picked up and carried the centre-court ball.";
            case GuideStage.ReserveBalls: return "You picked up the centre ball and found all six spare balls around the court.";
            case GuideStage.ShotZones: return "You made a shot and learned the inside, mid-range and three-point areas.";
            case GuideStage.Floater: return "You can now make a moving layup and a soft floater near the rim.";
            case GuideStage.StandingDunk: return "You learned the running three-step dunk and the standing dunk under the rim.";
            case GuideStage.FinishChallenge: return "You completed your first timed round. Great work! Begin free practice and explore the court at your own pace.";
            default: return "You are ready to practice.";
        }
    }

    private void LockGuideControls(bool locked)
    {
        if (guideControlsLocked == locked) return;
        guideControlsLocked = locked;
        foreach (RaycastInteractor interactor in shotInteractors)
            if (interactor != null) interactor.SetPrimaryInputBlocked(locked);
        if (mode == ControlMode.Computer)
        {
            if (locked) SuspendComputerControl();
            else RestoreComputerControl();
            Cursor.lockState = locked ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = locked;
            return;
        }
        if (locked)
        {
            if (movementOrigin == null) return;
            foreach (Behaviour behaviour in movementOrigin.GetComponentsInChildren<Behaviour>(true))
            {
                string name = behaviour.GetType().Name;
                if (!behaviour.enabled ||
                    (!name.Contains("MoveProvider") && !name.Contains("TurnProvider")))
                    continue;
                behaviour.enabled = false;
                lockedVrProviders.Add(behaviour);
            }
        }
        else
        {
            foreach (Behaviour behaviour in lockedVrProviders)
                if (behaviour != null) behaviour.enabled = true;
            lockedVrProviders.Clear();
        }
    }

    private void DestroyGuidePresentation()
    {
        LockGuideControls(false);
        if (guideOverlay != null) Destroy(guideOverlay);
        if (guideBanner != null) Destroy(guideBanner);
    }
}
