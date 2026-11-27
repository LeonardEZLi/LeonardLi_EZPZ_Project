using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.SceneManagement;

// Uses the existing court, ball, door, score sensors and challenge events.
public sealed partial class BasketballModeCoach
{
    private enum GuideStage
    {
        Choice = -1, Door, CentreBall, ReserveBalls, FreeThrow,
        ShotZones, Layup, Floater, RunDunk, StandingDunk,
        StartChallenge, FinishChallenge, Complete, Skipped
    }

    private enum GuidePhase { Choice, Intro, Active, Success, Finished }

    private GuideStage guideStage = GuideStage.Choice;
    private GuideStage nextGuideStage;
    private GuidePhase guidePhase = GuidePhase.Choice;
    private static bool restartInFreePractice;
    private int entryWaypoint;
    private GameObject doorObject;
    private GameObject scoreSensors;
    private Holdable centreBall;
    private NumberHolder totalMade;
    private CountdownEvent challengeClock;
    private GameObject createdEventSystem;
    private GameObject tutorialGhost;
    private GameObject tutorialGhostBall;
    private Animation tutorialGhostAnimation;
    private Transform ghostLeftShoulder;
    private Transform ghostRightShoulder;
    private Transform ghostLeftElbow;
    private Transform ghostRightElbow;
    private Transform ghostLeftWrist;
    private Transform ghostRightWrist;
    private Transform ghostLeftKnee;
    private Transform ghostRightKnee;
    private Transform ghostLeftHip;
    private Transform ghostRightHip;
    private Transform ghostLeftAnkle;
    private Transform ghostRightAnkle;
    private Transform ghostSpine;
    private Quaternion ghostSpineRest;
    private Quaternion ghostLeftKneeRest;
    private Quaternion ghostRightKneeRest;
    private Quaternion ghostLeftHipRest;
    private Quaternion ghostRightHipRest;
    private Quaternion ghostLeftAnkleRest;
    private Quaternion ghostRightAnkleRest;
    private Transform[] ghostRig;
    private Vector3[] ghostRestPositions;
    private Quaternion[] ghostRestRotations;
    private Material ghostBallMaterial;
    private readonly List<Material> tutorialGhostMaterials = new List<Material>();
    private Coroutine ghostDemoRoutine;
    private GameObject guideMarker;
    private GameObject guideZoneRoot;
    private GameObject[] guideZones;
    private Mesh[] guideZoneMeshes;
    private Material guideZoneMaterial;
    private LineRenderer guideRing;
    private LineRenderer[] guideDashes;
    private LineRenderer guideArrowLeft;
    private LineRenderer guideArrowRight;
    private LineRenderer guideEntryBeacon;
    private Material guideMaterial;
    private Vector3 guideTarget;
    private bool hasGuideTarget;
    private bool guideArrived;
    private bool trackedShot;
    private bool trackedMake;
    private Holdable trackedBall;
    private float madeAtShot;
    private float shotStarted;
    private float retryUntil;
    private bool retryVisible;
    private float previousListenerVolume;
    private bool guideChoiceAWasDown;
    private bool guideChoiceBWasDown;
    private int lastGuideSelectionFrame = -1;
    private bool guidedInitialized;
    private Coroutine reservePresentation;
    private Coroutine zonePresentation;
    private LineRenderer[] reserveRings;
    private readonly Vector3[] reserveBallPositions = new Vector3[10];
    private Vector3 demoSpot;
    private Transform northScoreboard;
    private readonly Dictionary<InteractableTrigger, UnityAction> tutorialGoalListeners =
        new Dictionary<InteractableTrigger, UnityAction>();

    private void InitializeGuidedTutorial()
    {
        guidedInitialized = true;
        previousListenerVolume = AudioListener.volume;
        AudioListener.volume = Mathf.Min(previousListenerVolume, 0.72f);
        doorObject = GameObject.Find("Door");
        GameObject board = GameObject.Find("North Scoreboard");
        if (board != null) northScoreboard = board.transform;
        challengeClock = challengeGate != null
            ? challengeGate.GetComponent<CountdownEvent>() : null;
        foreach (Transform child in FindObjectsByType<Transform>(FindObjectsInactive.Include))
            if (child.name == "Round Sensors") scoreSensors = child.gameObject;
        if (scoreSensors != null) scoreSensors.SetActive(false);
        if (challengeGate != null)
            foreach (NumberHolder number in challengeGate.GetComponents<NumberHolder>())
                if (number.prefix.Contains("TOTAL MADE")) totalMade = number;
        foreach (TextMeshPro display in FindObjectsByType<TextMeshPro>(FindObjectsInactive.Include))
            if ((display.name.StartsWith("North ") || display.name.StartsWith("South ")) &&
                (display.name.Contains("Round Made") ||
                 display.name.Contains("Round Shots") ||
                 display.name.Contains("Timer")))
                display.enabled = true;
        if (challengeClock != null && !challengeClock.clockRunning &&
            challengeClock.textDisplay != null)
            challengeClock.textDisplay.text = "00:00";
        foreach (InteractableTrigger sensor in
                 FindObjectsByType<InteractableTrigger>(FindObjectsInactive.Include))
        {
            if (!sensor.name.StartsWith("North Goal ")) continue;
            InteractableTrigger captured = sensor;
            UnityAction listener = () => OnTutorialGoalScored(captured);
            sensor.onTriggerEnter.AddListener(listener);
            tutorialGoalListeners.Add(sensor, listener);
        }
        float nearest = float.MaxValue;
        foreach (Holdable ball in balls)
        {
            if (ball == null || !ball.name.StartsWith("Ball ")) continue;
            float distance = PlanarDistance(ball.transform.position, Vector3.zero);
            if (distance < nearest) { nearest = distance; centreBall = ball; }
        }
        if (tutorialText != null)
        {
            RectTransform panel = tutorialText.transform.parent as RectTransform;
            Canvas canvas = panel != null ? panel.GetComponentInParent<Canvas>() : null;
            if (EventSystem.current == null)
            {
                createdEventSystem = new GameObject("Tutorial Event System");
                createdEventSystem.AddComponent<EventSystem>();
                createdEventSystem.AddComponent<InputSystemUIInputModule>();
            }
            if (canvas != null && canvas.GetComponent<GraphicRaycaster>() == null)
                canvas.gameObject.AddComponent<GraphicRaycaster>();
            BuildGuidePresentation();
        }
        if (zoneText != null) zoneText.gameObject.SetActive(false);
        CreateGuideMarker();
        FindReserveBallPositions();
        PresentChoice();
        if (restartInFreePractice)
        {
            restartInFreePractice = false;
            ResetScoreboardForFreePractice();
            SkipGuidedTutorial();
        }
    }

    private void BeginGuidedTutorial()
    {
        if (guidePhase != GuidePhase.Choice || !TakeGuideSelection()) return;
        EnterGuideStage(GuideStage.Door);
    }

    private void SkipGuidedTutorial()
    {
        if (guidePhase != GuidePhase.Choice || !TakeGuideSelection()) return;
        guideStage = GuideStage.Skipped;
        guidePhase = GuidePhase.Finished;
        if (challengeGate != null) challengeGate.cooldownClock = 0f;
        if (guideOverlay != null) guideOverlay.SetActive(false);
        if (guideBanner != null) guideBanner.SetActive(false);
        LockGuideControls(false);
        if (zoneText != null) zoneText.gameObject.SetActive(true);
        HideGuideText();
        HideGuideMarker();
        HideGuideZones();
    }

    private void ResetScoreboardForFreePractice()
    {
        if (challengeGate == null) return;
        foreach (NumberHolder counter in challengeGate.GetComponents<NumberHolder>())
        {
            counter.SetValue(0f);
            if (counter.textDisplay != null)
                counter.textDisplay.text = counter.prefix + counter.value.ToString(counter.format) + counter.suffix;
            if (counter.textDisplayUGui != null)
                counter.textDisplayUGui.text = counter.prefix + counter.value.ToString(counter.format) + counter.suffix;
        }
        if (challengeClock != null)
        {
            challengeClock.clock = 0f;
            challengeClock.clockRunning = false;
            challengeClock.triggerFlag = false;
            if (challengeClock.textDisplay != null) challengeClock.textDisplay.text = "00:00";
            if (challengeClock.textDisplayUGui != null) challengeClock.textDisplayUGui.text = "00:00";
        }
        challengeGate.cooldownClock = 0f;
        if (scoreSensors != null) scoreSensors.SetActive(false);
    }

    private void EnterGuideStage(GuideStage next)
    {
        guideStage = next;
        bool internalStage = next == GuideStage.ReserveBalls ||
            next == GuideStage.ShotZones || next == GuideStage.Floater ||
            next == GuideStage.StandingDunk;
        guidePhase = internalStage ? GuidePhase.Active : GuidePhase.Intro;
        guideArrived = false;
        trackedShot = false;
        trackedMake = false;
        trackedBall = null;
        retryVisible = false;
        hasGuideTarget = false;
        entryWaypoint = 0;
        HideGuideMarker();
        HideGuideZones();
        SetMiniMapHighlight(-1);
        if (next == GuideStage.Complete)
        {
            guideOverlay.SetActive(false);
            guideBanner.SetActive(false);
            LockGuideControls(false);
            HideGuideText();
            if (zoneText != null && zoneText.transform.parent is RectTransform zonePanel)
                zonePanel.anchoredPosition = new Vector2(24f, -24f);
            return;
        }
        if (next == GuideStage.Door && doorObject != null)
            SetGuideTarget(new Vector3(-1.55f, 0f, -36f));
        else if (next == GuideStage.CentreBall)
        {
            entryWaypoint = 1;
            SetGuideTarget(CorridorExitPoint());
        }
        if (internalStage) ActivateCurrentStage();
        else PresentIntro(next);
    }

    private void StartCurrentStep()
    {
        if (guidePhase != GuidePhase.Intro || !TakeGuideSelection()) return;
        ActivateCurrentStage();
    }

    private void ActivateCurrentStage()
    {
        guidePhase = GuidePhase.Active;
        if (guideStage == GuideStage.StartChallenge && challengeGate != null)
            challengeGate.cooldownClock = 0f;
        guideOverlay.SetActive(false);
        guideBanner.SetActive(true);
        ShowGuideZoneForStage();
        if (zoneText != null)
        {
            zoneText.gameObject.SetActive(true);
            if (zoneText.transform.parent is RectTransform panel)
                panel.anchoredPosition = new Vector2(24f, -192f);
        }
        LockGuideControls(false);
        ShowGuideText();
        StartTutorialGhostDemo();
        if (guideStage == GuideStage.ReserveBalls)
            reservePresentation = StartCoroutine(ShowReserveBalls());
        else if (guideStage == GuideStage.ShotZones)
            zonePresentation = StartCoroutine(ShowShotZones());
    }

    private void CompleteCurrentStep(GuideStage next)
    {
        if (guidePhase != GuidePhase.Active) return;
        nextGuideStage = next;
        guidePhase = GuidePhase.Success;
        HideGuideMarker();
        HideGuideZones();
        PresentSuccess(guideStage);
    }

    private void ContinueAfterSuccess()
    {
        if (guidePhase != GuidePhase.Success || !TakeGuideSelection()) return;
        if (nextGuideStage == GuideStage.Complete)
        {
            restartInFreePractice = true;
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
            return;
        }
        EnterGuideStage(nextGuideStage);
    }

    private bool TakeGuideSelection()
    {
        if (lastGuideSelectionFrame == Time.frameCount) return false;
        lastGuideSelectionFrame = Time.frameCount;
        return true;
    }

    private void SetGuideTarget(Vector3 target)
    {
        guideTarget = target;
        hasGuideTarget = true;
    }

    private static Vector3 CorridorExitPoint()
    {
        return new Vector3(-0.009f, 0f, -18.943f);
    }

    private static Vector3 RightRailOpening()
    {
        return new Vector3(8.008f, 0f, -15.328f);
    }

    private void UpdateGuidedTutorial()
    {
        if (challengeGate != null && guidePhase != GuidePhase.Finished &&
            guideStage != GuideStage.FinishChallenge &&
            !(guideStage == GuideStage.StartChallenge &&
              guidePhase == GuidePhase.Active))
            challengeGate.cooldownClock = Mathf.Max(challengeGate.cooldownClock, 0.5f);
        if (guidePhase == GuidePhase.Choice || guidePhase == GuidePhase.Intro ||
            guidePhase == GuidePhase.Success)
        {
            UpdateModalInput();
            return;
        }
        if (guidePhase != GuidePhase.Active) return;
        if (retryVisible && Time.time >= retryUntil)
        {
            retryVisible = false;
            ShowGuideText();
        }
        if (hasGuideTarget)
        {
            float radius = guideStage == GuideStage.Door ? 1.15f :
                entryWaypoint == 1 ? 1.5f : entryWaypoint == 2 ? 1.75f : 1.1f;
            Vector3 position = ApproachPosition();
            bool reached = PlanarDistance(position, guideTarget) <= radius;
            if (entryWaypoint == 1 &&
                Mathf.Abs(position.x - guideTarget.x) <= 2f &&
                position.z >= guideTarget.z - 1.5f)
                reached = true;
            if (!guideArrived && reached)
            {
                guideArrived = true;
                if (entryWaypoint == 1)
                {
                    entryWaypoint = 2;
                    guideArrived = false;
                    SetGuideTarget(RightRailOpening());
                }
                else if (entryWaypoint == 2)
                {
                    entryWaypoint = 0;
                    guideArrived = false;
                    SetGuideTarget(centreBall != null ? centreBall.transform.position : Vector3.zero);
                }
                ShowGuideText();
            }
            UpdateGuideMarker();
        }
        switch (guideStage)
        {
            case GuideStage.Door:
                if (doorObject != null && !doorObject.activeSelf)
                    CompleteCurrentStep(GuideStage.CentreBall);
                break;
            case GuideStage.CentreBall:
                if (centreBall != null && centreBall.moving &&
                    centreBall.myRayManipulator != null)
                    EnterGuideStage(GuideStage.ReserveBalls);
                break;
            case GuideStage.FreeThrow:
            case GuideStage.Layup:
            case GuideStage.Floater:
            case GuideStage.RunDunk:
            case GuideStage.StandingDunk:
                UpdateTrackedShot();
                break;
            case GuideStage.FinishChallenge:
                if (challengeClock != null && challengeClock.triggerFlag)
                    CompleteCurrentStep(GuideStage.Complete);
                break;
        }
    }

    private void UpdateModalInput()
    {
        if (mode == ControlMode.Computer) return;
        rightControllers.Clear();
        InputDevices.GetDevicesWithCharacteristics(
            InputDeviceCharacteristics.Right | InputDeviceCharacteristics.Controller,
            rightControllers);
        bool a = false, b = false;
        foreach (UnityEngine.XR.InputDevice device in rightControllers)
        {
            bool value;
            if (device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out value)) a |= value;
            if (device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out value)) b |= value;
        }
        if (a && !guideChoiceAWasDown)
        {
            BasketballUISound.Play();
            ActivateGuidePrimary();
        }
        else if (guidePhase == GuidePhase.Choice && b && !guideChoiceBWasDown)
        {
            BasketballUISound.Play();
            SkipGuidedTutorial();
        }
        guideChoiceAWasDown = a;
        guideChoiceBWasDown = b;
    }

    private void ActivateGuidePrimary()
    {
        if (guidePhase == GuidePhase.Choice) BeginGuidedTutorial();
        else if (guidePhase == GuidePhase.Intro) StartCurrentStep();
        else if (guidePhase == GuidePhase.Success) ContinueAfterSuccess();
    }

    private void UpdateTrackedShot()
    {
        if (!trackedShot || trackedBall == null || northRim == null) return;
        if (trackedMake && totalMade != null && totalMade.value > madeAtShot &&
            !finishingShot && !finishingDunk)
        {
            if (guideStage == GuideStage.FreeThrow)
                EnterGuideStage(GuideStage.ShotZones);
            else if (guideStage == GuideStage.Layup)
                EnterGuideStage(GuideStage.Floater);
            else if (guideStage == GuideStage.Floater)
                CompleteCurrentStep(mode == ControlMode.VR
                    ? GuideStage.StartChallenge : GuideStage.RunDunk);
            else if (guideStage == GuideStage.RunDunk)
                EnterGuideStage(GuideStage.StandingDunk);
            else CompleteCurrentStep(GuideStage.StartChallenge);
        }
        else if (Time.time - shotStarted > 4.2f &&
                 !finishingShot && !finishingDunk)
        {
            trackedShot = false;
            trackedBall = null;
            ShowRetry();
        }
    }

    private void OnTutorialGoalScored(InteractableTrigger sensor)
    {
        if (guidePhase != GuidePhase.Active || !trackedShot ||
            trackedBall == null || sensor.subject == null) return;
        Holdable scoredBall = sensor.subject.GetComponentInParent<Holdable>();
        Rigidbody body = scoredBall != null ? scoredBall.GetComponent<Rigidbody>() : null;
        if (scoredBall != trackedBall || body == null ||
            body.linearVelocity.y >= -0.05f ||
            scoredBall.transform.position.y >= HoopOpening(northRim).y) return;
        trackedMake = true;
    }

    private void ShowRetry(bool stillHolding = false)
    {
        if (guidePhase != GuidePhase.Active || guideBannerText == null) return;
        retryVisible = true;
        retryUntil = Time.time + 3.1f;
        guideBannerText.text = "<color=#FFAE78><b>TRY AGAIN</b></color>\n" +
            (mode == ControlMode.VR && stillHolding
                ? guideStage == GuideStage.FreeThrow
                    ? "Keep the ball. Aim with your free-hand laser, hold the trigger to charge, then release near the green zone."
                    : "Keep the ball. For the close finish, move toward the rim, raise your shooting hand and release the trigger."
                : mode == ControlMode.VR
                ? guideStage == GuideStage.FreeThrow
                    ? "Good effort. Press A to request a pass from a court trainer, aim with your free-hand laser and release near green."
                    : "Press A to request a pass from a court trainer, then try the close finish again."
                : "Press E to request a pass from a court trainer and try again. If a trainer is retrieving a ball, the pass comes when it returns.");
    }

    private bool ShouldSuggestTrainerRequest => guidePhase == GuidePhase.Active &&
        (guideStage == GuideStage.FreeThrow || guideStage == GuideStage.Layup ||
         guideStage == GuideStage.Floater || guideStage == GuideStage.RunDunk ||
         guideStage == GuideStage.StandingDunk);

    private string GetTrainerRequestHint()
    {
        return mode == ControlMode.Computer
            ? "Press E to request a pass from a court trainer. If both are retrieving balls, a pass comes when one returns."
            : "Press A on the right controller to request a pass from a court trainer. If both are retrieving balls, a pass comes when one returns.";
    }

    private void NotifyBallPickedUp(Holdable ball)
    {
        if (mode == ControlMode.VR && ball != null)
            PulseVR(ball.myRayManipulator, 0.72f, 0.08f);
        if (guidePhase == GuidePhase.Active && guideStage == GuideStage.CentreBall &&
            ball == centreBall)
            EnterGuideStage(GuideStage.ReserveBalls);
    }

    private void NotifyTutorialShot(Holdable ball, string shotType, Vector3 origin)
    {
        if (guidePhase != GuidePhase.Active ||
            (guideStage != GuideStage.FreeThrow && guideStage != GuideStage.Layup &&
             guideStage != GuideStage.Floater && guideStage != GuideStage.RunDunk &&
             guideStage != GuideStage.StandingDunk)) return;
        trackedShot = false;
        trackedBall = null;
        trackedMake = false;
        if (ball == null || northRim == null ||
            NearestRim(origin) != northRim)
        { ShowRetry(); return; }
        string required = guideStage == GuideStage.FreeThrow ? "SHOT" :
            guideStage == GuideStage.Layup ? "LAYUP" :
            guideStage == GuideStage.Floater ? "FLOATER" :
            guideStage == GuideStage.RunDunk || guideStage == GuideStage.StandingDunk
                ? "DUNK" : "";
        if (required != shotType) { ShowRetry(); return; }
        int requiredZone = guideStage == GuideStage.FreeThrow ? 0 :
            guideStage == GuideStage.Floater ? 5 :
            guideStage == GuideStage.StandingDunk ? 6 : 4;
        if (!IsInGuideZone(requiredZone, origin)) { ShowRetry(); return; }
        if (guideStage == GuideStage.RunDunk &&
            PlanarDistance(origin, HoopOpening(northRim)) < 1.1f)
        { ShowRetry(); return; }
        if (guideStage == GuideStage.StandingDunk &&
            PlanarDistance(origin, HoopOpening(northRim)) > 1.1f)
        { ShowRetry(); return; }
        trackedShot = true;
        trackedBall = ball;
        madeAtShot = totalMade != null ? totalMade.value : 0f;
        shotStarted = Time.time;
        ShowGuideText();
    }

    private void NotifyTrainingStarted()
    {
        if (guidePhase == GuidePhase.Active &&
            guideStage == GuideStage.StartChallenge)
        {
            guideStage = GuideStage.FinishChallenge;
            hasGuideTarget = false;
            HideGuideMarker();
            ShowGuideText();
        }
    }

    private void UpdateTrainingRestart()
    {
        if (challengeGate == null || challengeClock == null) return;
        bool pressed = mode == ControlMode.Computer
            ? Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame
            : TrainingPressed();
        if (!pressed || guidePhase == GuidePhase.Choice ||
            guidePhase == GuidePhase.Intro || guidePhase == GuidePhase.Success) return;
        if (guideStage != GuideStage.Skipped && guideStage != GuideStage.Complete &&
            guideStage != GuideStage.StartChallenge) return;
        if (challengeClock.clockRunning && !challengeClock.triggerFlag) return;
        bool carryingBall = false;
        foreach (Holdable ball in balls)
            if (ball != null && ball.moving && ball.myRayManipulator != null)
            { carryingBall = true; break; }
        if (!carryingBall) { ShowGuideText(); return; }
        challengeGate.AttemptExecute();
    }

    private IEnumerator ShowReserveBalls()
    {
        SetMiniMapHighlight(-1);
        HideGuideMarker();
        ShowGuideBanner("02 / BALLS AND COURT TRAINERS",
            "Ten spare balls are available: five at each end of the court. Two court trainers stand beside the baskets and can retrieve a loose ball and pass one to you. Press E on PC or A on a VR controller to request a ball.");
        yield return new WaitForSeconds(8f);
        reservePresentation = null;
        CompleteCurrentStep(GuideStage.FreeThrow);
    }

    private IEnumerator ShowShotZones()
    {
        float[] distances = { 2.45f, 6.0f, 7.65f };
        string[] names = { "PAINT / HIGHER RATE", "MID-RANGE / MODERATE", "THREE-POINT / LOWER" };
        string[] details = {
            mode == ControlMode.VR
                ? "In the paint, choose a close floater. No charge bar is used for this finish."
                : "In the paint, choose a floater or a standing dunk near the rim. No charge bar for either finish.",
            mode == ControlMode.VR
                ? "At mid-range, use the shot meter for a set shot, or move in for a three-step layup."
                : "At mid-range, aim at the basket when shooting, or run in for a layup or dunk.",
            mode == ControlMode.VR
                ? "Beyond the arc, use the shot meter. Its green zone narrows with distance, so the make rate is lower."
                : "Beyond the arc, aim at the basket and use the narrower green power zone. The make rate is lower."
        };
        for (int i = 0; i < distances.Length; i++)
        {
            SetMiniMapHighlight(i);
            string detail = details[i] + (i == 0 ? "" :
                mode == ControlMode.Computer
                    ? "Green power centre: about " + SuggestedCharge(distances[i]) +
                      "%. Your aim angle is important."
                    : "Aim with your free-hand laser, then hold the trigger and release near green. Your aim angle is important.");
            ShowGuideBanner(names[i], "Look at the highlighted area on the half-court map at the bottom-right. " + detail);
            yield return new WaitForSeconds(mode == ControlMode.VR ? 5f : 4f);
        }
        SetMiniMapHighlight(-1);
        HideGuideZones();
        HideGuideMarker();
        ShowGuideBanner("03 / HOW THE SCOREBOARD WORKS",
            "The scoreboard tracks total and timed-round shots and makes. The clock shows the time left in a round; the result appears when it ends.");
        yield return new WaitForSeconds(5.8f);
        zonePresentation = null;
        CompleteCurrentStep(GuideStage.Layup);
    }

    private void ShowGuideText()
    {
        if (guidePhase != GuidePhase.Active ||
            (retryVisible && Time.time < retryUntil)) return;
        string pick = mode == ControlMode.Computer
            ? "click the ball and release the left mouse button" :
              "reach toward the ball, press trigger and release to carry";
        string shot = "press and release the left mouse button";
        string sprint = mode == ControlMode.Computer
            ? "Shift" : "the left stick button (L3)";
        switch (guideStage)
        {
            case GuideStage.Door:
                ShowGuideBanner("01 / OPEN THE ENTRANCE",
                    "Outside the arena, look at the button on the door and press " +
                    (mode == ControlMode.Computer ? "the left mouse button" : "trigger") +
                    ". The door closes automatically after you pass.");
                break;
            case GuideStage.CentreBall:
                ShowGuideBanner(entryWaypoint != 0 ? "02 / ENTER THE COURT" :
                    "02 / PICK UP THE BALL", entryWaypoint != 0
                    ? "Follow the arrow in your view to enter the court."
                    : "Find the ball at centre court, then " + pick + ". Ten spare balls and two court trainers are available afterward.");
                break;
            case GuideStage.ReserveBalls:
                ShowGuideBanner("02 / BALLS AND COURT TRAINERS",
                    "There are ten spare balls, five at each end. The court trainers beside the baskets retrieve loose balls and pass one to you. Press E on PC or A on a VR controller to request a ball.");
                break;
            case GuideStage.FreeThrow:
                ShowGuideBanner("03 / SHOOTING",
                    mode == ControlMode.Computer
                    ? "Watch the ghost's shot, then request a ball with E. Aim toward the far basket, hold the left mouse button and release near the green zone. Its position changes with distance. If you miss, request another ball from a court trainer. Make one basket."
                    : "Watch the ghost's shot, then request a ball with A. Use both hands to aim the ball toward the far basket, with your off hand steadying and guiding it. Hold trigger to charge, raise your shooting hand and release near the green zone. If you miss, request another ball from a court trainer. Make one basket.");
                break;
            case GuideStage.ShotZones:
                ShowGuideBanner("03 / READ THE FLOOR",
                    "Watch the paint, mid-range and three-point areas highlighted on the half-court map at the bottom-right.");
                break;
            case GuideStage.Layup:
                ShowGuideBanner("04 / THREE-STEP LAYUP",
                    mode == ControlMode.VR
                    ? "Watch the ghost's layup, then request a ball with A. Run toward the far rim without sprinting. Finish with a one-hand layup using whichever hand feels natural, and release trigger while moving toward the hoop. The assisted layup does not move your view."
                    : "Watch the ghost's layup, then request a ball with E. Run toward the far rim through the highlighted area. Between 4.2 and 1.8 m, " +
                      shot + ". No power bar; make the layup to continue.");
                break;
            case GuideStage.Floater:
                ShowGuideBanner("04 / CLOSE FLOATER",
                    mode == ControlMode.VR
                    ? "Watch the ghost's floater, then request a ball with A and stop within 1.8 m of the far rim. Lift your shooting hand gently and release trigger during the upward motion. The assisted floater does not move your view."
                    : "Watch the ghost's floater, then request a ball with E. Stop within 1.8 m of the far rim, then " +
                      shot + " in the highlighted area. No power bar; make the floater to continue.");
                break;
            case GuideStage.RunDunk:
                ShowGuideBanner("05 / THREE-STEP DUNK",
                    mode == ControlMode.Computer
                    ? "Watch the ghost repeat a one-handed power dunk three times. Press E for a trainer pass, hold Shift and run toward the far hoop. Release the shot control in the highlighted area."
                    : "VR practice has no dunk move. Continue to the timed shooting challenge.");
                break;
            case GuideStage.StandingDunk:
                ShowGuideBanner("05 / STANDING DUNK",
                    mode == ControlMode.Computer
                    ? "Watch the ghost repeat a two-handed standing dunk three times. Press E for a trainer pass, stop within 1.1 m of the rim, hold Shift and use the shot control."
                    : "VR practice has no dunk move. Continue to the timed shooting challenge.");
                break;
            case GuideStage.StartChallenge:
                ShowGuideBanner("06 / FIRST TIMED ROUND",
                    "Use the ball you are holding or request one from a court trainer, then press " +
                    (mode == ControlMode.Computer ? "F" : "left X") +
                    " to try your first 60-second challenge.");
                break;
            case GuideStage.FinishChallenge:
                ShowGuideBanner("06 / 60-SECOND CHALLENGE",
                    "Keep picking up balls and shooting until the clock reaches zero. Your result appears at the end.");
                break;
        }
    }

    private void ShowGuideBanner(string heading, string detail)
    {
        if (guideBannerText == null) return;
        guideBannerText.text = "<color=#FFAF78><b>" + heading +
            "</b></color>\n" + detail;
    }

    private int SuggestedCharge(float distance)
    {
        return 5 * Mathf.RoundToInt(GreenCenter(distance) * 20f);
    }

    private void StartTutorialGhostDemo()
    {
        bool shootingLesson = guideStage == GuideStage.FreeThrow ||
            guideStage == GuideStage.Layup || guideStage == GuideStage.Floater;
        bool dunkLesson = mode == ControlMode.Computer &&
            (guideStage == GuideStage.RunDunk || guideStage == GuideStage.StandingDunk);
        if ((!shootingLesson && !dunkLesson) || basketballAssistantPrefab == null ||
            northRim == null) return;

        if (ghostDemoRoutine != null) StopCoroutine(ghostDemoRoutine);
        ghostDemoRoutine = null;
        CleanupTutorialGhost();
        Transform rim = northRim;
        Vector3 opening = HoopOpening(rim);
        Vector3 courtCenter = southRim != null
            ? (northRim.position + southRim.position) * 0.5f : Vector3.zero;
        Vector3 towardCourt = courtCenter - opening;
        towardCourt.y = 0f;
        if (towardCourt.sqrMagnitude < 0.01f) towardCourt = Vector3.back;
        towardCourt.Normalize();
        float startDistance = guideStage == GuideStage.FreeThrow ? 5.5f :
            guideStage == GuideStage.Floater ? 1.25f :
            guideStage == GuideStage.StandingDunk ? 0.95f :
            guideStage == GuideStage.Layup || guideStage == GuideStage.RunDunk
                ? (guideStage == GuideStage.Layup ? 3.4f : 2.45f) : 4.6f;
        Vector3 start = opening + towardCourt * startDistance;
        start.y = courtFloorY;
        tutorialGhost = Instantiate(basketballAssistantPrefab, start,
            Quaternion.LookRotation(-towardCourt));
        tutorialGhost.name = "Tutorial ghost demonstration";
        FitTutorialGhostToCourt();
        ConfigureTutorialGhost();
        tutorialGhostBall = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        tutorialGhostBall.name = "Tutorial ghost ball";
        Collider ghostCollider = tutorialGhostBall.GetComponent<Collider>();
        if (ghostCollider != null) Destroy(ghostCollider);
        tutorialGhostBall.transform.localScale = Vector3.one * 0.24f;
        ghostBallMaterial = CreateTutorialGhostMaterial(null, true);
        Renderer ballRenderer = tutorialGhostBall.GetComponent<Renderer>();
        ballRenderer.sharedMaterial = ghostBallMaterial;
        ballRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ballRenderer.receiveShadows = false;
        Vector3 openingPoseBall = tutorialGhost.transform.position +
            tutorialGhost.transform.forward * 0.25f + Vector3.up * 1.18f;
        tutorialGhostBall.transform.position = openingPoseBall;
        SetTutorialGhostArmPose(openingPoseBall, guideStage, 0f, false, towardCourt);
        ghostDemoRoutine = StartCoroutine(RunTutorialGhostDemo(guideStage,
            opening, towardCourt, startDistance));
    }

    private void FitTutorialGhostToCourt()
    {
        if (tutorialGhost == null) return;
        Renderer[] renderers = tutorialGhost.GetComponentsInChildren<Renderer>(true);
        Bounds bounds = default;
        bool hasBounds = false;
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null) continue;
            if (!hasBounds) { bounds = renderer.bounds; hasBounds = true; }
            else bounds.Encapsulate(renderer.bounds);
        }
        if (!hasBounds || bounds.size.y <= 0.01f) return;
        tutorialGhost.transform.localScale *= 2.06f / bounds.size.y;
        bounds = GetGhostBounds(renderers);
        tutorialGhost.transform.position += Vector3.up * (courtFloorY - bounds.min.y);
    }

    private static Bounds GetGhostBounds(Renderer[] renderers)
    {
        Bounds bounds = default;
        bool hasBounds = false;
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null) continue;
            if (!hasBounds) { bounds = renderer.bounds; hasBounds = true; }
            else bounds.Encapsulate(renderer.bounds);
        }
        return bounds;
    }

    private void ConfigureTutorialGhost()
    {
        if (tutorialGhost == null) return;
        tutorialGhostAnimation = tutorialGhost.GetComponent<Animation>();
        if (tutorialGhostAnimation != null)
        {
            tutorialGhostAnimation.Stop();
            tutorialGhostAnimation.playAutomatically = false;
            tutorialGhostAnimation.enabled = false;
            tutorialGhostAnimation.cullingType = AnimationCullingType.AlwaysAnimate;
            if (tutorialGhostAnimation.clip != null)
            {
                AnimationState state = tutorialGhostAnimation[tutorialGhostAnimation.clip.name];
                state.wrapMode = WrapMode.Loop;
                if (ghostLeftHip != null) state.AddMixingTransform(ghostLeftHip, true);
                if (ghostRightHip != null) state.AddMixingTransform(ghostRightHip, true);
                if (ghostLeftKnee != null) state.AddMixingTransform(ghostLeftKnee, true);
                if (ghostRightKnee != null) state.AddMixingTransform(ghostRightKnee, true);
                if (ghostLeftAnkle != null) state.AddMixingTransform(ghostLeftAnkle, true);
                if (ghostRightAnkle != null) state.AddMixingTransform(ghostRightAnkle, true);
            }
        }

        ghostRig = tutorialGhost.GetComponentsInChildren<Transform>(true);
        ghostRestPositions = new Vector3[ghostRig.Length];
        ghostRestRotations = new Quaternion[ghostRig.Length];
        for (int i = 0; i < ghostRig.Length; i++)
        {
            Transform bone = ghostRig[i];
            ghostRestPositions[i] = bone.localPosition;
            ghostRestRotations[i] = bone.localRotation;
            switch (bone.name)
            {
                case "bp_SH_lShoulderJ": ghostLeftShoulder = bone; break;
                case "bp_SH_rShoulderJ": ghostRightShoulder = bone; break;
                case "bp_SH_lElbowJ": ghostLeftElbow = bone; break;
                case "bp_SH_rElbowJ": ghostRightElbow = bone; break;
                case "bp_SH_lWristJ": ghostLeftWrist = bone; break;
                case "bp_SH_rWristJ": ghostRightWrist = bone; break;
                case "bp_SH_lKneeJ":
                    ghostLeftKnee = bone;
                    ghostLeftKneeRest = bone.localRotation;
                    break;
                case "bp_SH_rKneeJ":
                    ghostRightKnee = bone;
                    ghostRightKneeRest = bone.localRotation;
                    break;
                case "bp_SH_lHipJ":
                    ghostLeftHip = bone;
                    ghostLeftHipRest = bone.localRotation;
                    break;
                case "bp_SH_rHipJ":
                    ghostRightHip = bone;
                    ghostRightHipRest = bone.localRotation;
                    break;
                case "bp_SH_lAnkleJ":
                    ghostLeftAnkle = bone;
                    ghostLeftAnkleRest = bone.localRotation;
                    break;
                case "bp_SH_rAnkleJ":
                    ghostRightAnkle = bone;
                    ghostRightAnkleRest = bone.localRotation;
                    break;
                case "bp_SH_Spine01J":
                    ghostSpine = bone;
                    ghostSpineRest = bone.localRotation;
                    break;
            }
        }

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        foreach (Renderer renderer in tutorialGhost.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            Material[] sources = renderer.sharedMaterials;
            Material[] replacements = new Material[sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                Material source = sources[i];
                Texture texture = source != null && source.HasProperty("_MainTex")
                    ? source.GetTexture("_MainTex")
                    : source != null && source.HasProperty("_BaseMap")
                        ? source.GetTexture("_BaseMap") : null;
                replacements[i] = CreateTutorialGhostMaterial(texture, false, shader);
                tutorialGhostMaterials.Add(replacements[i]);
            }
            renderer.sharedMaterials = replacements;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
        foreach (Collider collider in tutorialGhost.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
    }

    private static Material CreateTutorialGhostMaterial(Texture texture, bool ball,
        Shader shader = null)
    {
        if (shader == null)
        {
            shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
        }
        Material material = new Material(shader);
        Color tint = ball ? new Color(0.52f, 0.94f, 1f, 0.62f)
            : new Color(0.52f, 0.9f, 1f, 0.34f);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", tint);
        if (material.HasProperty("_Color")) material.SetColor("_Color", tint);
        if (texture != null && material.HasProperty("_BaseMap"))
            material.SetTexture("_BaseMap", texture);
        if (texture != null && material.HasProperty("_MainTex"))
            material.SetTexture("_MainTex", texture);
        if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1f);
        if (material.HasProperty("_Blend")) material.SetFloat("_Blend", 0f);
        if (material.HasProperty("_Mode")) material.SetFloat("_Mode", 3f);
        if (material.HasProperty("_SrcBlend"))
            material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (material.HasProperty("_DstBlend"))
            material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 0f);
        material.DisableKeyword("_ALPHATEST_ON");
        material.EnableKeyword("_ALPHABLEND_ON");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.SetOverrideTag("RenderType", "Transparent");
        material.renderQueue = 3000;
        return material;
    }

    private IEnumerator RunTutorialGhostDemo(GuideStage stage, Vector3 opening,
        Vector3 towardCourt, float startDistance)
    {
        float duration = stage == GuideStage.FreeThrow ? 3.7f :
            stage == GuideStage.RunDunk || stage == GuideStage.StandingDunk ? 5.2f : 4.8f;
        Transform ghost = tutorialGhost.transform;
        Vector3 start = opening + towardCourt * startDistance;
        start.y = courtFloorY;
        float endDistance = stage == GuideStage.Floater ? 1.25f :
            stage == GuideStage.FreeThrow ? startDistance :
            stage == GuideStage.RunDunk ? 0.95f :
            stage == GuideStage.Layup ? 1.9f :
            stage == GuideStage.StandingDunk ? 0.95f : 1.95f;
        Vector3 end = opening + towardCourt * endDistance;
        end.y = courtFloorY;
        bool dunk = stage == GuideStage.RunDunk || stage == GuideStage.StandingDunk;
        ShowGuideBanner("WATCH THE DEMO", "Watch the ghost repeat this movement three times.");
        yield return new WaitForSeconds(2f);
        SetTutorialGhostRunning(false);
        for (int repetition = 0; repetition < 3 && guidePhase == GuidePhase.Active &&
            guideStage == stage && tutorialGhost != null; repetition++)
        {
            float elapsed = 0f;
            while (elapsed < duration && guidePhase == GuidePhase.Active &&
                guideStage == stage && tutorialGhost != null)
            {
                elapsed += Time.deltaTime;
                float phase = Mathf.Clamp01(elapsed / duration);
                float runEnd = stage == GuideStage.Layup ? 0.50f :
                    stage == GuideStage.RunDunk ? 0.48f : 0.56f;
                float movePhase = GetTwoStepTravel(phase, runEnd);
                Vector3 rootPosition = stage == GuideStage.Layup ||
                    stage == GuideStage.RunDunk
                    ? Vector3.Lerp(start, end, movePhase) : end;
                float jumpStart = stage == GuideStage.Layup ? 0.50f :
                    stage == GuideStage.RunDunk ? 0.48f : 0.52f;
                float jumpEnd = stage == GuideStage.StandingDunk ? 0.97f :
                    stage == GuideStage.RunDunk ? 0.92f : 0.86f;
                bool jump = stage == GuideStage.Floater ||
                    (stage == GuideStage.Layup && phase >= jumpStart && phase < jumpEnd) ||
                    (mode == ControlMode.Computer && dunk && phase >= jumpStart &&
                     phase < jumpEnd);
                float jumpHeight = stage == GuideStage.Floater ? 0.32f :
                    stage == GuideStage.RunDunk ? 1.42f :
                    stage == GuideStage.StandingDunk ? 1.38f : 0.62f;
                if (jump)
                {
                    float jumpPhase = Mathf.Clamp01((phase - jumpStart) /
                        (jumpEnd - jumpStart));
                    rootPosition.y += Mathf.Sin(jumpPhase * Mathf.PI) * jumpHeight;
                }
                if (stage == GuideStage.StandingDunk)
                    rootPosition.y -= StandingDunkCrouch(phase);
                // Keep the authored approach path continuous; collision rejection here
                // previously froze the ghost at the rim and made the finish look like a teleport.
                ghost.position = rootPosition;
                Vector3 face = opening - ghost.position;
                face.y = 0f;
                if (face.sqrMagnitude > 0.01f)
                    ghost.rotation = Quaternion.LookRotation(face);

                float raise = stage == GuideStage.FreeThrow
                    ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.48f, phase))
                    : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.38f, 0.68f, phase));
                Vector3 chest = ghost.position + ghost.forward * 0.26f + Vector3.up * 1.18f;
                Vector3 ballCenter = chest + Vector3.up * (raise * 0.60f) +
                    ghost.forward * (raise * 0.20f);
                float releaseStart = stage == GuideStage.FreeThrow ? 0.60f :
                    stage == GuideStage.Floater ? 0.70f :
                    stage == GuideStage.Layup ? 0.68f : 0.70f;
                bool release = phase >= releaseStart;
                if (dunk && phase >= 0.58f)
                {
                    Vector3 rimContact = opening + Vector3.up * 0.45f;
                    Vector3 belowRim = opening - Vector3.up * 0.58f;
                    if (phase < 0.70f)
                    {
                        float gather = Mathf.SmoothStep(0f, 1f,
                            Mathf.InverseLerp(0.58f, 0.70f, phase));
                        Vector3 carriedBall = chest + ghost.forward * 0.34f +
                            Vector3.up * 0.26f;
                        ballCenter = Vector3.Lerp(carriedBall, rimContact, gather);
                    }
                    else
                    {
                        float slam = Mathf.SmoothStep(0f, 1f,
                            Mathf.InverseLerp(0.70f, 0.86f, phase));
                        ballCenter = Vector3.Lerp(rimContact, belowRim, slam);
                    }
                }
                else if (release)
                {
                    float releasePhase = Mathf.InverseLerp(releaseStart, 1f, phase);
                    float flight = Mathf.Clamp01(releasePhase / 0.80f);
                    Vector3 target = opening + Vector3.up * 0.56f;
                    if (releasePhase < 0.80f)
                    {
                        Vector3 releasePoint = chest + ghost.forward * 0.34f +
                            Vector3.up * (stage == GuideStage.FreeThrow ? 0.92f : 0.48f);
                        float arc = stage == GuideStage.Floater ? 0.78f :
                            stage == GuideStage.Layup ? 0.48f : 1.38f;
                        ballCenter = Vector3.Lerp(releasePoint, target,
                            Mathf.SmoothStep(0f, 1f, flight));
                        ballCenter.y += Mathf.Sin(Mathf.PI * flight) * arc;
                    }
                    else
                    {
                        float drop = Mathf.SmoothStep(0f, 1f,
                            Mathf.InverseLerp(0.80f, 1f, releasePhase));
                        ballCenter = Vector3.Lerp(target,
                            opening - Vector3.up * 0.52f, drop);
                    }
                }
                SetTutorialGhostArmPose(ballCenter, stage, phase, release, towardCourt);
                ApplyTutorialGhostLegPose(stage, phase, jump);
                ApplyTutorialGhostTorsoPose(stage, phase, jump);
                if (tutorialGhostBall != null)
                    tutorialGhostBall.transform.position = ballCenter;
                yield return null;
            }
            if (repetition < 2 && guidePhase == GuidePhase.Active &&
                guideStage == stage && tutorialGhost != null)
            {
                SetTutorialGhostRunning(false);
                ghost.position = start;
                ghost.rotation = Quaternion.LookRotation(-towardCourt);
                if (tutorialGhostBall != null)
                {
                    tutorialGhostBall.transform.position = ghost.position +
                        ghost.forward * 0.26f + Vector3.up * 1.18f;
                    SetTutorialGhostArmPose(tutorialGhostBall.transform.position,
                        stage, 0f, false, towardCourt);
                }
                yield return new WaitForSeconds(1.0f);
            }
        }
        ghostDemoRoutine = null;
        CleanupTutorialGhost();
        if (guidePhase == GuidePhase.Active && guideStage == stage)
            ShowGuideText();
    }

    private Vector3 ConstrainTutorialGhostRoot(Vector3 desired, Vector3 previous)
    {
        const float radius = 0.28f;
        const float height = 1.82f;
        Vector3 bottom = desired + Vector3.up * radius;
        Vector3 top = desired + Vector3.up * (height - radius);
        if (!Physics.CheckCapsule(bottom, top, radius, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore)) return desired;

        Vector3 horizontalFallback = new Vector3(previous.x, desired.y, previous.z);
        bottom = horizontalFallback + Vector3.up * radius;
        top = horizontalFallback + Vector3.up * (height - radius);
        if (!Physics.CheckCapsule(bottom, top, radius, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore)) return horizontalFallback;
        return previous;
    }

    private static float GetTwoStepTravel(float phase, float runEnd)
    {
        float stepProgress = Mathf.Clamp01(phase / runEnd) * 2f;
        if (stepProgress >= 2f) return 1f;
        int completedSteps = Mathf.FloorToInt(stepProgress);
        float stepPhase = stepProgress - completedSteps;
        float strideTravel = Mathf.SmoothStep(0f, 1f,
            Mathf.InverseLerp(0.12f, 0.88f, stepPhase));
        return (completedSteps + strideTravel) * 0.5f;
    }

    private void SetTutorialGhostRunning(bool running)
    {
        if (tutorialGhostAnimation == null || tutorialGhostAnimation.clip == null) return;
        if (running)
        {
            tutorialGhostAnimation.enabled = true;
            if (!tutorialGhostAnimation.isPlaying)
                tutorialGhostAnimation.Play(tutorialGhostAnimation.clip.name);
        }
        else if (tutorialGhostAnimation.enabled)
        {
            tutorialGhostAnimation.Stop();
            tutorialGhostAnimation.enabled = false;
            ResetTutorialGhostRig();
        }
    }

    private void SetTutorialGhostArmPose(Vector3 ballCenter, GuideStage stage,
        float phase, bool releasing, Vector3 towardCourt)
    {
        if (tutorialGhost == null || ghostRig == null) return;
        if (tutorialGhostAnimation == null || !tutorialGhostAnimation.enabled)
            ResetTutorialGhostRig();
        Transform ghost = tutorialGhost.transform;
        Vector3 relaxedArm = ghost.position + Vector3.up * 1.06f - ghost.forward * 0.04f;
        Vector3 leftSupport = ballCenter - ghost.right * 0.17f +
            ghost.forward * 0.08f + Vector3.up * 0.02f;
        Vector3 rightControl = ballCenter + ghost.right * 0.10f +
            ghost.forward * 0.12f;
        Vector3 leftTarget = leftSupport;
        Vector3 rightTarget = rightControl;
        Vector3 leftPole = ghost.forward * 0.65f - ghost.right;
        Vector3 rightPole = ghost.forward * 0.65f + ghost.right;
        if (stage == GuideStage.FreeThrow)
        {
            if (phase < 0.60f)
                leftTarget = ballCenter - ghost.right * 0.20f + ghost.forward * 0.08f;
            else
                leftTarget = ballCenter - ghost.right * 0.18f + ghost.forward * 0.08f;
            if (releasing)
            {
                rightTarget = ghost.position + ghost.forward * 0.28f +
                    Vector3.up * 2.02f;
                leftTarget = relaxedArm - ghost.right * 0.28f;
                rightPole += Vector3.up * 0.82f;
            }
        }
        else if (stage == GuideStage.RunDunk)
        {
            Vector3 rimEdge = openingPointForGhost(ballCenter) +
                towardCourt * 0.23f;
            Vector3 handFollow = ballCenter + towardCourt * 0.30f;
            if (phase < 0.74f)
                rightTarget = ballCenter + ghost.forward * 0.08f;
            else if (phase < 0.78f)
                rightTarget = Vector3.Lerp(handFollow, rimEdge,
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.74f, 0.78f, phase)));
            else
                rightTarget = handFollow;
            leftTarget = relaxedArm - ghost.right * 0.40f;
            rightPole += Vector3.up * 0.92f;
        }
        else if (stage == GuideStage.Layup)
        {
            if (releasing)
            {
                leftTarget = relaxedArm - ghost.right * 0.36f;
                rightTarget = ghost.position + ghost.forward * 0.42f + Vector3.up * 2.28f;
                rightPole += Vector3.up * 0.58f;
            }
        }
        else if (stage == GuideStage.Floater)
        {
            if (releasing)
            {
                leftTarget = relaxedArm - ghost.right * 0.34f;
                rightTarget = ghost.position + ghost.forward * 0.38f + Vector3.up * 1.82f;
                rightPole += Vector3.up * 0.60f;
            }
        }
        else if (stage == GuideStage.StandingDunk && phase >= 0.70f)
        {
            // Two distinct contact points on the front arc of the rim.
            Vector3 rimEdge = openingPointForGhost(ballCenter) +
                towardCourt * 0.16f + Vector3.up * 0.02f;
            float contact = Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(0.70f, 0.77f, phase));
            Vector3 handCenter = Vector3.Lerp(ballCenter + towardCourt * 0.12f,
                rimEdge, contact);
            float recover = Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(0.80f, 0.94f, phase));
            handCenter = Vector3.Lerp(handCenter,
                ghost.position + ghost.forward * 0.32f + Vector3.up * 1.30f, recover);
            leftTarget = handCenter - ghost.right * 0.17f;
            rightTarget = handCenter + ghost.right * 0.17f;
            leftPole += Vector3.up * 0.8f;
            rightPole += Vector3.up * 0.8f;
        }
        else if (stage == GuideStage.StandingDunk)
        {
            leftTarget = ballCenter - ghost.right * 0.19f + ghost.forward * 0.20f;
            rightTarget = ballCenter + ghost.right * 0.19f + ghost.forward * 0.20f;
            rightPole += Vector3.up * 0.18f;
        }
        SolveTutorialGhostArm(ghostLeftShoulder, ghostLeftElbow, ghostLeftWrist,
            leftTarget, leftPole);
        SolveTutorialGhostArm(ghostRightShoulder, ghostRightElbow, ghostRightWrist,
            rightTarget, rightPole);
    }

    private Vector3 openingPointForGhost(Vector3 fallback)
    {
        return northRim != null ? HoopOpening(northRim) : fallback;
    }

    private void ApplyTutorialGhostLegPose(GuideStage stage, float phase, bool jumping)
    {
        if (tutorialGhost == null || ghostLeftHip == null || ghostRightHip == null ||
            ghostLeftKnee == null || ghostRightKnee == null ||
            ghostLeftAnkle == null || ghostRightAnkle == null) return;

        // The imported skeleton has different local axes on each side.
        // Solve hip/knee positions in world space rather than adding Euler angles.
        ghostLeftHip.localRotation = ghostLeftHipRest;
        ghostRightHip.localRotation = ghostRightHipRest;
        ghostLeftKnee.localRotation = ghostLeftKneeRest;
        ghostRightKnee.localRotation = ghostRightKneeRest;
        ghostLeftAnkle.localRotation = ghostLeftAnkleRest;
        ghostRightAnkle.localRotation = ghostRightAnkleRest;
        Transform root = tutorialGhost.transform;
        Quaternion leftFootRotation = ghostLeftAnkle.rotation;
        Quaternion rightFootRotation = ghostRightAnkle.rotation;
        float leftHeight = ghostLeftAnkle.position.y - root.position.y;
        float rightHeight = ghostRightAnkle.position.y - root.position.y;
        Vector3 leftFoot = root.position - root.right * 0.19f + Vector3.up * leftHeight;
        Vector3 rightFoot = root.position + root.right * 0.19f + Vector3.up * rightHeight;
        bool twoStep = stage == GuideStage.Layup || stage == GuideStage.RunDunk;
        float takeoff = stage == GuideStage.Layup ? 0.50f : 0.48f;
        if (stage == GuideStage.StandingDunk)
        {
            float crouch = StandingDunkCrouch(phase);
            float airborne = jumping ? Mathf.Sin(Mathf.InverseLerp(0.52f, 0.97f,
                phase) * Mathf.PI) : 0f;
            // Both feet stay level during the two-foot takeoff and landing.
            Vector3 footOffset = Vector3.up * (crouch + airborne * 0.10f) -
                root.forward * (airborne * 0.08f);
            leftFoot += footOffset;
            rightFoot += footOffset;
        }
        else if (twoStep && phase < takeoff)
        {
            float progress = Mathf.Clamp01(phase / takeoff) * 2f;
            int step = Mathf.Min(1, Mathf.FloorToInt(progress));
            float swing = progress - step;
            float advance = Mathf.SmoothStep(0f, 1f, swing);
            float travel = GetTwoStepTravel(phase, takeoff);
            const float distance = 1.5f;
            Vector3 origin = root.position - root.forward * (travel * distance);
            leftFoot = origin - root.right * 0.19f + Vector3.up * leftHeight;
            rightFoot = origin + root.right * 0.19f + Vector3.up * rightHeight;
            float lift = Mathf.Sin(swing * Mathf.PI) * 0.30f;
            if (step == 0)
                rightFoot += root.forward * (advance * distance * 0.5f) + Vector3.up * lift;
            else
            {
                rightFoot += root.forward * (distance * 0.5f);
                leftFoot += root.forward * (advance * distance) + Vector3.up * lift;
            }
        }
        else if (jumping)
        {
            float land = stage == GuideStage.Layup ? 0.86f :
                stage == GuideStage.StandingDunk ? 0.97f : 0.92f;
            float bend = Mathf.Sin(Mathf.InverseLerp(takeoff, land, phase) * Mathf.PI);
            rightFoot += Vector3.up * (0.32f * bend) - root.forward * (0.22f * bend);
            leftFoot += Vector3.up * (0.16f * bend) - root.forward * (0.12f * bend);
        }
        SolveTutorialGhostLeg(ghostLeftHip, ghostLeftKnee, ghostLeftAnkle,
            leftFoot, root.forward - root.right * 0.12f);
        SolveTutorialGhostLeg(ghostRightHip, ghostRightKnee, ghostRightAnkle,
            rightFoot, root.forward + root.right * 0.12f);
        ghostLeftAnkle.rotation = leftFootRotation;
        ghostRightAnkle.rotation = rightFootRotation;
    }

    private static void SolveTutorialGhostLeg(Transform hip, Transform knee,
        Transform ankle, Vector3 foot, Vector3 kneeDirection)
    {
        float thigh = Vector3.Distance(hip.position, knee.position);
        float shin = Vector3.Distance(knee.position, ankle.position);
        Vector3 delta = foot - hip.position;
        // Keep a visible knee bend even on the supporting leg.
        float reach = Mathf.Clamp(delta.magnitude, Mathf.Abs(thigh - shin) + 0.01f,
            Mathf.Max(0.02f, (thigh + shin) * 0.96f));
        Vector3 reachableFoot = hip.position + delta.normalized * reach;
        SolveTutorialGhostArm(hip, knee, ankle, reachableFoot, kneeDirection);
    }

    private static float StandingDunkCrouch(float phase)
    {
        float load = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.20f, 0.40f, phase));
        float extend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.40f, 0.52f, phase));
        float landing = Mathf.Sin(Mathf.InverseLerp(0.94f, 1f, phase) * Mathf.PI);
        return 0.20f * load * (1f - extend) + 0.10f * landing;
    }

    private void ApplyTutorialGhostTorsoPose(GuideStage stage, float phase, bool jumping)
    {
        if (ghostSpine == null) return;
        ghostSpine.localRotation = ghostSpineRest;
        if (stage == GuideStage.Floater && jumping)
        {
            float lift = Mathf.Sin(Mathf.InverseLerp(0.30f, 0.84f, phase) * Mathf.PI);
            ghostSpine.localRotation = ghostSpineRest *
                Quaternion.Euler(-12f * lift, 0f, 3f * lift);
        }
        else if (stage == GuideStage.Layup && phase >= 0.56f && phase < 0.84f)
            ghostSpine.localRotation = ghostSpineRest * Quaternion.Euler(-6f, 0f, 0f);
        else if ((stage == GuideStage.RunDunk || stage == GuideStage.StandingDunk) && jumping)
            ghostSpine.localRotation = ghostSpineRest * Quaternion.Euler(-12f, 0f, 0f);
    }

    private static void SolveTutorialGhostArm(Transform shoulder, Transform elbow,
        Transform wrist, Vector3 target, Vector3 pole)
    {
        if (shoulder == null || elbow == null || wrist == null) return;
        Vector3 origin = shoulder.position;
        float upper = Vector3.Distance(origin, elbow.position);
        float lower = Vector3.Distance(elbow.position, wrist.position);
        Vector3 delta = target - origin;
        float distance = Mathf.Clamp(delta.magnitude, 0.02f,
            Mathf.Max(0.02f, upper + lower - 0.02f));
        Vector3 direction = delta.normalized;
        pole = Vector3.ProjectOnPlane(pole, direction).normalized;
        if (pole.sqrMagnitude < 0.001f) pole = Vector3.up;
        float along = (upper * upper - lower * lower + distance * distance) /
            (2f * distance);
        float perpendicular = Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
        Vector3 desiredElbow = origin + direction * along + pole * perpendicular;
        shoulder.rotation = Quaternion.FromToRotation(elbow.position - origin,
            desiredElbow - origin) * shoulder.rotation;
        elbow.rotation = Quaternion.FromToRotation(wrist.position - elbow.position,
            target - elbow.position) * elbow.rotation;
    }

    private void ResetTutorialGhostRig()
    {
        if (ghostRig == null) return;
        for (int i = 0; i < ghostRig.Length; i++)
        {
            Transform bone = ghostRig[i];
            if (bone == null || bone == tutorialGhost.transform) continue;
            bone.localPosition = ghostRestPositions[i];
            bone.localRotation = ghostRestRotations[i];
        }
    }

    private void CleanupTutorialGhost()
    {
        if (tutorialGhost != null) Destroy(tutorialGhost);
        if (tutorialGhostBall != null) Destroy(tutorialGhostBall);
        tutorialGhost = null;
        tutorialGhostBall = null;
        tutorialGhostAnimation = null;
        ghostRig = null;
        ghostLeftShoulder = ghostRightShoulder = null;
        ghostLeftElbow = ghostRightElbow = null;
        ghostLeftWrist = ghostRightWrist = null;
        ghostLeftKnee = ghostRightKnee = null;
        ghostLeftHip = ghostRightHip = null;
        ghostLeftAnkle = ghostRightAnkle = null;
        if (ghostBallMaterial != null) Destroy(ghostBallMaterial);
        ghostBallMaterial = null;
        foreach (Material material in tutorialGhostMaterials)
            if (material != null) Destroy(material);
        tutorialGhostMaterials.Clear();
    }

    private void CreateGuideMarker()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) return;
        guideMaterial = new Material(shader);
        guideMarker = new GameObject("Tutorial path and destination");
        guideRing = NewGuideLine("Destination circle", 48);
        guideDashes = new LineRenderer[16];
        for (int i = 0; i < guideDashes.Length; i++)
            guideDashes[i] = NewGuideLine("Path dash " + i, 2);
        guideArrowLeft = NewGuideLine("Path arrow left", 2);
        guideArrowRight = NewGuideLine("Path arrow right", 2);
        guideEntryBeacon = NewGuideLine("Court entrance marker", 2);
        guideEntryBeacon.startWidth = guideEntryBeacon.endWidth = 0.075f;
        reserveRings = new LineRenderer[10];
        for (int i = 0; i < reserveRings.Length; i++)
            reserveRings[i] = NewGuideLine("Reserve ball " + (i + 1), 33);
        HideGuideMarker();
    }

    private LineRenderer NewGuideLine(string title, int points)
    {
        GameObject segment = new GameObject(title);
        segment.transform.SetParent(guideMarker.transform, false);
        LineRenderer line = segment.AddComponent<LineRenderer>();
        line.material = guideMaterial;
        line.positionCount = points;
        line.useWorldSpace = true;
        line.startWidth = line.endWidth = 0.044f;
        line.startColor = line.endColor = new Color(0.25f, 0.95f, 0.94f, 0.86f);
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        return line;
    }

    private void CreateGuideZones()
    {
        if (northRim == null) return;
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) return;
        guideZoneMaterial = new Material(shader);
        guideZoneMaterial.color = new Color(0.25f, 0.95f, 0.94f, 0.18f);
        guideZoneRoot = new GameObject("Tutorial floor areas");
        string[] names = {
            "Shooting area", "Inside area", "Mid-range area",
            "Three-point area", "Running finish area", "Floater area",
            "Standing dunk area"
        };
        guideZones = new GameObject[names.Length];
        guideZoneMeshes = new Mesh[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            GameObject area = new GameObject(names[i], typeof(MeshFilter),
                typeof(MeshRenderer));
            area.transform.SetParent(guideZoneRoot.transform, false);
            Mesh mesh = BuildGuideZoneMesh(i);
            guideZoneMeshes[i] = mesh;
            area.GetComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = area.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = guideZoneMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            guideZones[i] = area;
            area.SetActive(false);
        }
        guideZoneRoot.SetActive(false);
    }

    private Mesh BuildGuideZoneMesh(int zone)
    {
        const float cell = 0.12f;
        List<Vector3> vertices = new List<Vector3>();
        List<int> triangles = new List<int>();
        float y = courtFloorY + 0.055f;
        for (float x = -7.5f; x < 7.5f; x += cell)
        {
            float right = Mathf.Min(x + cell, 7.5f);
            for (float z = 0f; z < 14.25f; z += cell)
            {
                float far = Mathf.Min(z + cell, 14.25f);
                Vector3[] corners = {
                    new Vector3(x, y, z), new Vector3(x, y, far),
                    new Vector3(right, y, far), new Vector3(right, y, z)
                };
                bool[] inside = {
                    IsInGuideZone(zone, corners[0]),
                    IsInGuideZone(zone, corners[1]),
                    IsInGuideZone(zone, corners[2]),
                    IsInGuideZone(zone, corners[3])
                };
                if (!inside[0] && !inside[1] && !inside[2] && !inside[3])
                    continue;
                if (inside[0] && inside[1] && inside[2] && inside[3])
                {
                    int start = vertices.Count;
                    vertices.AddRange(corners);
                    triangles.Add(start); triangles.Add(start + 1);
                    triangles.Add(start + 2); triangles.Add(start);
                    triangles.Add(start + 2); triangles.Add(start + 3);
                    continue;
                }

                Vector3 centre = new Vector3((x + right) * 0.5f, y,
                    (z + far) * 0.5f);
                bool centreInside = IsInGuideZone(zone, centre);
                for (int i = 0; i < 4; i++)
                    AddGuideTriangle(zone, centre, corners[i],
                        corners[(i + 1) % 4], centreInside, inside[i],
                        inside[(i + 1) % 4], vertices, triangles);
            }
        }
        Mesh mesh = new Mesh();
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private void AddGuideTriangle(int zone, Vector3 a, Vector3 b, Vector3 c,
        bool aInside, bool bInside, bool cInside, List<Vector3> vertices,
        List<int> triangles)
    {
        Vector3[] points = { a, b, c };
        bool[] inside = { aInside, bInside, cInside };
        List<Vector3> clipped = new List<Vector3>(5);
        for (int i = 0; i < 3; i++)
        {
            int next = (i + 1) % 3;
            if (inside[i]) clipped.Add(points[i]);
            if (inside[i] != inside[next])
                clipped.Add(GuideBoundary(zone, points[i], points[next], inside[i]));
        }
        int start = vertices.Count;
        vertices.AddRange(clipped);
        for (int i = 1; i + 1 < clipped.Count; i++)
        {
            triangles.Add(start);
            triangles.Add(start + i);
            triangles.Add(start + i + 1);
        }
    }

    private Vector3 GuideBoundary(int zone, Vector3 a, Vector3 b, bool aInside)
    {
        for (int i = 0; i < 5; i++)
        {
            Vector3 middle = (a + b) * 0.5f;
            if (IsInGuideZone(zone, middle) == aInside) a = middle;
            else b = middle;
        }
        return (a + b) * 0.5f;
    }

    private bool IsInGuideZone(int zone, Vector3 point)
    {
        if (!IsValidPosition(point, northRim) ||
            NearestRim(point) != northRim) return false;
        float distance = PlanarDistance(point, HoopOpening(northRim));
        switch (zone)
        {
            case 0: return distance > closeRadius && distance <= deepThreeRange;
            case 1: return IsInPaint(point, northRim) || IsVeryClose(point, northRim);
            case 2: return distance > closeRadius &&
                !IsInPaint(point, northRim) &&
                !IsOutsideThreePointLine(point, northRim);
            case 3: return IsOutsideThreePointLine(point, northRim) &&
                distance <= deepThreeRange;
            case 4: return IsInFinishHalfCircle(point, northRim) &&
                distance > closeRadius;
            case 5: return IsVeryClose(point, northRim);
            case 6: return IsStandingDunkRange(point, northRim);
            default: return false;
        }
    }

    private void ShowGuideZoneForStage()
    {
        SetMiniMapHighlight(-1);
        switch (guideStage)
        {
            case GuideStage.FreeThrow: SetMiniMapHighlight(5); break;
            case GuideStage.Layup:
            case GuideStage.RunDunk: SetMiniMapHighlight(3); break;
            case GuideStage.Floater:
            case GuideStage.StandingDunk: SetMiniMapHighlight(4); break;
            default: SetMiniMapHighlight(-1); break;
        }
        HideGuideZones();
    }

    private void ShowGuideZone(int zone)
    {
        if (guideZoneRoot == null || guideZones == null) return;
        guideZoneRoot.SetActive(true);
        for (int i = 0; i < guideZones.Length; i++)
            guideZones[i].SetActive(i == zone);
    }

    private void HideGuideZones()
    {
        if (guideZoneRoot != null) guideZoneRoot.SetActive(false);
    }

    private void UpdateGuideMarker()
    {
        if (guideMarker == null || !hasGuideTarget) return;
        guideMarker.SetActive(true);
        guideRing.enabled = true;
        if (reserveRings != null)
            foreach (LineRenderer ring in reserveRings) ring.enabled = false;
        Vector3 center = guideTarget;
        center.y = guideStage == GuideStage.Door ? 0.045f : courtFloorY + 0.045f;
        guideEntryBeacon.enabled = entryWaypoint == 1 || entryWaypoint == 2;
        if (guideEntryBeacon.enabled)
        {
            guideEntryBeacon.SetPosition(0, center);
            guideEntryBeacon.SetPosition(1, center + Vector3.up * 2.2f);
        }
        UpdateGuideDirection(center);
        float markerRadius = 0.27f;
        for (int i = 0; i < guideRing.positionCount; i++)
        {
            float angle = 2f * Mathf.PI * i / (guideRing.positionCount - 1);
            guideRing.SetPosition(i, center + new Vector3(Mathf.Cos(angle), 0f,
                Mathf.Sin(angle)) * markerRadius);
        }
        Vector3 from = ApproachPosition();
        from.y = center.y;
        Vector3 delta = center - from;
        float length = delta.magnitude;
        Vector3 direction = length > 0.001f ? delta / length : Vector3.forward;
        float travel = Mathf.Max(0f, length - markerRadius - 0.3f);
        for (int i = 0; i < guideDashes.Length; i++)
        {
            float a = 0.55f + travel * i / guideDashes.Length;
            float b = Mathf.Min(a + 0.52f * travel / guideDashes.Length,
                length - markerRadius);
            bool visible = !guideArrived && a < b;
            guideDashes[i].enabled = visible;
            if (!visible) continue;
            guideDashes[i].SetPosition(0, from + direction * a);
            guideDashes[i].SetPosition(1, from + direction * b);
        }
        Vector3 tip = center - direction * markerRadius;
        Vector3 side = new Vector3(-direction.z, 0f, direction.x);
        guideArrowLeft.enabled = guideArrowRight.enabled = !guideArrived && length > 2f;
        if (guideArrowLeft.enabled)
        {
            guideArrowLeft.SetPosition(0, tip - direction * 0.42f + side * 0.25f);
            guideArrowLeft.SetPosition(1, tip);
            guideArrowRight.SetPosition(0, tip - direction * 0.42f - side * 0.25f);
            guideArrowRight.SetPosition(1, tip);
        }
    }

    private void FindReserveBallPositions()
    {
        for (int end = 0; end < 2; end++)
        {
            float sign = end == 0 ? -1f : 1f;
            float[] best = { float.MaxValue, float.MaxValue, float.MaxValue,
                float.MaxValue, float.MaxValue };
            foreach (Holdable ball in balls)
            {
                if (ball == null || !ball.name.StartsWith("Ball ") ||
                    Mathf.Sign(ball.transform.position.z) != sign ||
                    Mathf.Abs(ball.transform.position.z) < 10f) continue;
                float rank = Mathf.Abs(ball.transform.position.x);
                for (int i = 0; i < 5; i++)
                {
                    if (rank >= best[i]) continue;
                    for (int j = 4; j > i; j--)
                    {
                        best[j] = best[j - 1];
                        reserveBallPositions[end * 5 + j] =
                            reserveBallPositions[end * 5 + j - 1];
                    }
                    best[i] = rank;
                    reserveBallPositions[end * 5 + i] = ball.transform.position;
                    break;
                }
            }
        }
    }

    private void EnsureFiveReserveBallsPerEnd()
    {
        int nextBallNumber = 1;
        foreach (Holdable existing in balls)
            if (existing != null && existing.name.StartsWith("Ball "))
            {
                string suffix = existing.name.Substring(5);
                if (int.TryParse(suffix, out int number))
                    nextBallNumber = Mathf.Max(nextBallNumber, number + 1);
            }
        for (int end = 0; end < 2; end++)
        {
            float sign = end == 0 ? -1f : 1f;
            List<Holdable> reserve = new List<Holdable>();
            foreach (Holdable ball in balls)
                if (ball != null && ball.name.StartsWith("Ball ") &&
                    Mathf.Sign(ball.transform.position.z) == sign &&
                    Mathf.Abs(ball.transform.position.z) > 10f)
                    reserve.Add(ball);
            reserve.Sort((a, b) => Mathf.Abs(a.transform.position.x).CompareTo(
                Mathf.Abs(b.transform.position.x)));
            if (reserve.Count == 0) continue;
            int extra = 5 - reserve.Count;
            for (int i = 0; i < extra; i++)
            {
                Holdable clone = Instantiate(reserve[i % reserve.Count],
                    reserve[i % reserve.Count].transform.position,
                    reserve[i % reserve.Count].transform.rotation);
                clone.name = "Ball " + nextBallNumber++;
                reserve.Add(clone);
            }
            reserve.Sort((a, b) => a.transform.position.x.CompareTo(b.transform.position.x));
            float z = 0f;
            float y = 0f;
            foreach (Holdable ball in reserve) { z += ball.transform.position.z; y += ball.transform.position.y; }
            z /= reserve.Count;
            y /= reserve.Count;
            for (int i = 0; i < reserve.Count; i++)
            {
                Vector3 position = new Vector3((i - 2) * 1.905f, y, z);
                reserve[i].transform.position = position;
                reserveBallPositions[end * 5 + i] = position;
            }
        }
    }

    private void UpdateReserveBallMarkers()
    {
        if (guideMarker == null || reserveRings == null) return;
        guideMarker.SetActive(true);
        guideRing.enabled = false;
        foreach (LineRenderer dash in guideDashes) dash.enabled = false;
        guideArrowLeft.enabled = guideArrowRight.enabled = false;
        guideEntryBeacon.enabled = false;
        for (int i = 0; i < reserveRings.Length; i++)
        {
            LineRenderer ring = reserveRings[i];
            ring.enabled = true;
            Vector3 center = reserveBallPositions[i];
            center.y = courtFloorY + 0.05f;
            for (int j = 0; j < ring.positionCount; j++)
            {
                float angle = 2f * Mathf.PI * j / (ring.positionCount - 1);
                ring.SetPosition(j, center + 0.28f *
                    new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)));
            }
        }
    }

    private void HideGuideMarker()
    {
        if (guideMarker != null) guideMarker.SetActive(false);
        if (guideDirection != null) guideDirection.SetActive(false);
    }

    private void HideGuideText()
    {
        if (tutorialText != null) tutorialText.gameObject.SetActive(false);
        if (tutorialText == null || zoneText == null) return;
        RectTransform panel = tutorialText.transform.parent as RectTransform;
        RectTransform zone = zoneText.rectTransform;
        if (panel != null)
        {
            panel.sizeDelta = new Vector2(650f, 78f);
            panel.anchoredPosition = new Vector2(24f, -24f);
        }
        zone.anchorMin = Vector2.zero;
        zone.anchorMax = Vector2.one;
        zone.offsetMin = new Vector2(16f, 8f);
        zone.offsetMax = new Vector2(-16f, -8f);
    }

    private void CleanupGuidedTutorial()
    {
        if (!guidedInitialized) return;
        if (ghostDemoRoutine != null) StopCoroutine(ghostDemoRoutine);
        ghostDemoRoutine = null;
        CleanupTutorialGhost();
        foreach (KeyValuePair<InteractableTrigger, UnityAction> pair in tutorialGoalListeners)
            if (pair.Key != null) pair.Key.onTriggerEnter.RemoveListener(pair.Value);
        tutorialGoalListeners.Clear();
        AudioListener.volume = previousListenerVolume;
        if (reservePresentation != null) StopCoroutine(reservePresentation);
        if (zonePresentation != null) StopCoroutine(zonePresentation);
        DestroyGuidePresentation();
        if (guideMarker != null) Destroy(guideMarker);
        if (guideMaterial != null) Destroy(guideMaterial);
        if (guideZoneRoot != null) Destroy(guideZoneRoot);
        if (guideZoneMeshes != null)
            foreach (Mesh mesh in guideZoneMeshes)
                if (mesh != null) Destroy(mesh);
        if (guideZoneMaterial != null) Destroy(guideZoneMaterial);
        if (createdEventSystem != null) Destroy(createdEventSystem);
    }
}
