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
    private GameObject guideDirection;
    private RectTransform guideDirectionArrow;
    private TextMeshProUGUI guideDirectionText;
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
        guideDirection = NewImage("Entry direction", canvas.transform,
            new Color(0.02f, 0.16f, 0.19f, 0.96f));
        RectTransform directionRect = (RectTransform)guideDirection.transform;
        Center(directionRect, 490f, 76f, 0f, 145f);
        guideDirectionArrow = (RectTransform)NewImage("Direction arrow",
            directionRect, Color.clear).transform;
        Center(guideDirectionArrow, 64f, 64f, -194f, 0f);
        Color arrowColor = new Color(0.27f, 0.95f, 0.84f);
        Center((RectTransform)NewImage("Arrow shaft", guideDirectionArrow,
            arrowColor).transform, 35f, 6f, -7f, 0f);
        RectTransform upper = (RectTransform)NewImage("Arrow upper edge",
            guideDirectionArrow, arrowColor).transform;
        Center(upper, 23f, 6f, 10f, 8f);
        upper.localRotation = Quaternion.Euler(0f, 0f, -45f);
        RectTransform lower = (RectTransform)NewImage("Arrow lower edge",
            guideDirectionArrow, arrowColor).transform;
        Center(lower, 23f, 6f, 10f, -8f);
        lower.localRotation = Quaternion.Euler(0f, 0f, 45f);
        guideDirectionText = NewText("Direction and distance",
            directionRect, font, 23f, Color.white, 38f, 0f, 375f, 58f,
            TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        guideDirection.SetActive(false);
    }

    private void UpdateGuideDirection(Vector3 target)
    {
        if (guideDirection == null) return;
        bool visible = guideStage == GuideStage.CentreBall &&
            entryWaypoint > 0 && guidePhase == GuidePhase.Active &&
            Camera.main != null;
        guideDirection.SetActive(visible);
        if (!visible) return;
        Vector3 toward = target - Camera.main.transform.position;
        toward.y = 0f;
        Vector3 forward = Camera.main.transform.forward;
        forward.y = 0f;
        Vector3 right = Camera.main.transform.right;
        right.y = 0f;
        float side = Vector3.Dot(right.normalized, toward.normalized);
        float ahead = Vector3.Dot(forward.normalized, toward.normalized);
        float arrowAngle = ahead < -0.25f ? -90f :
            side > 0.28f ? 0f : side < -0.28f ? 180f : 90f;
        guideDirectionArrow.localRotation = Quaternion.Euler(0f, 0f, arrowAngle);
        guideDirectionText.text =
            (entryWaypoint == 1 ? "CORRIDOR EXIT" : "COURT ENTRANCE") +
            "   " + Mathf.RoundToInt(toward.magnitude) + " m";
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
        guideModalBody.text = TutorialIntroBody(stage);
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
            case GuideStage.Door: return mode == ControlMode.Computer
                ? "Outside the arena, find the button on the door.\nClick it with the left mouse button. The door closes automatically."
                : "Outside the arena, find the button on the door.\nPress it with your VR trigger. The door closes automatically.";
            case GuideStage.CentreBall: return "Enter the court, then pick up the centre ball.\nTen spare balls and two court trainers are available around the court.";
            case GuideStage.ReserveBalls: return mode == ControlMode.Computer
                ? "Ten spare balls are available, five at each end. Two court trainers retrieve loose balls and pass one to you. Press E to request a pass."
                : "Ten spare balls are available, five at each end. Two court trainers retrieve loose balls and pass one to you. Press A on the right controller to request a pass.";
            case GuideStage.FreeThrow: return mode == ControlMode.VR
                ? "Move into the highlighted shooting area. Aim at the basket, press trigger again and swing upward. Hand speed moves the power marker; try to release while it is in the green zone. If a shot misses, feedback will help you adjust your next one.\nMake a basket to continue."
                : "Move into the highlighted shooting area and aim at the basket. Hold the left mouse button and try to release while the power marker is in the green zone. Its position and width change with distance. If a shot misses, feedback will help you adjust your next one.\nMake a basket to continue.";
            case GuideStage.ShotZones: return mode == ControlMode.VR
                ? "Read the highlighted paint, mid-range and three-point areas on the mini-map. The scoreboard and basket remain under your control to look at."
                : "Read the highlighted paint, mid-range and three-point areas on the mini-map. The scoreboard and basket remain under your control to look at.";
            case GuideStage.Layup: return mode == ControlMode.VR
                ? "Watch the ghost repeat a running layup three times. Then press A on the right controller for a ball, run toward the hoop, raise your shooting hand and release trigger while moving. Your view stays still. Then request a ball for a close floater."
                : "Watch the ghost repeat a three-step layup three times. Then press E for a ball, run toward the hoop and release the shot control in the highlighted area. Then request a ball for a close floater.";
            case GuideStage.Floater: return mode == ControlMode.VR
                ? "Watch the ghost repeat a one-foot floater three times. Then press A for a ball, stop close to the hoop and release trigger as you lift your shooting hand. Your view stays still."
                : "Watch the ghost repeat a floater three times. Then press E for a ball, stop close to the hoop and use the shot control for a soft floater.";
            case GuideStage.RunDunk: return mode == ControlMode.VR
                ? "VR practice has no dunk step. Continue with the timed shooting challenge."
                : "Watch the ghost repeat a one-handed running dunk three times. Then press E for a ball, hold Shift and run toward the hoop. Use the shot control in the highlighted area. Then request a ball for a standing dunk.";
            case GuideStage.StandingDunk: return mode == ControlMode.VR
                ? "VR practice has no dunk step. Continue with the timed shooting challenge."
                : "Watch the ghost repeat a two-handed standing dunk three times. Then press E for a ball near the rim. Stop, hold Shift and use the shot control to dunk and hang from the rim.";
            case GuideStage.StartChallenge: return mode == ControlMode.Computer
                ? "Use the ball you are holding or press E for a trainer pass. Press F to start your first 60-second challenge."
                : "Use the ball you are holding or press A for a trainer pass. Press left X to start your first 60-second challenge.";
            default: return "Follow the on-screen instructions.";
        }
    }

    private string TutorialIntroBody(GuideStage stage)
    {
        switch (stage)
        {
            case GuideStage.FreeThrow:
                return mode == ControlMode.Computer
                    ? "Watch the ghost demonstrate three one-handed shots. Then press E to request a ball from a trainer. Aim toward the basket, hold the left mouse button and release near the green power zone. H returns Home; T skips the tutorial."
                    : "Watch the ghost demonstrate three one-handed shots. Then press A on the right controller to request a ball. Use both hands to aim the ball toward the basket; let your off hand steady and guide it, then raise your shooting hand and release trigger near the green power zone."
                    + "\nIf you miss, request another ball from the trainer.";
            case GuideStage.Layup:
                return mode == ControlMode.Computer
                    ? "Watch the ghost demonstrate a one-hand running layup three times. Then press E for a trainer pass, run toward the hoop and finish with whichever hand feels natural in the highlighted area."
                : "Watch the ghost demonstrate a one-hand running layup three times. Then press A for a court trainer pass, run toward the hoop, finish with whichever hand feels natural and release trigger while moving. Your view stays still.";
            case GuideStage.RunDunk:
                return "Watch the ghost demonstrate a one-handed running power dunk three times. Then press E for a trainer pass, hold Shift and run toward the hoop. Release the shot control in the highlighted area.";
            default: return GuideIntro(stage);
        }
    }

    private string GuideSuccess(GuideStage stage)
    {
        switch (stage)
        {
            case GuideStage.Door: return "You learned how to use the entrance control and open the court.";
            case GuideStage.CentreBall: return "You picked up and carried the centre-court ball.";
            case GuideStage.ReserveBalls: return "You found the ten spare balls and learned how to request help from either court trainer.";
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
        if (guideDirection != null) Destroy(guideDirection);
    }
}
