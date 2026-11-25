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
    private Vector3 tutorialViewTarget;
    private bool hasGuideTarget;
    private bool tutorialViewActive;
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
    private readonly Vector3[] reserveBallPositions = new Vector3[6];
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
        CreateGuideZones();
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
        tutorialViewActive = false;
        HideGuideMarker();
        HideGuideZones();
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
        bool demonstration = guideStage == GuideStage.ReserveBalls ||
            guideStage == GuideStage.ShotZones;
        LockGuideControls(demonstration);
        if (demonstration && mode == ControlMode.Computer)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
        ShowGuideText();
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
        tutorialViewActive = false;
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
        else if (guideStage == GuideStage.ReserveBalls)
            UpdateReserveBallMarkers();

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
                CompleteCurrentStep(GuideStage.RunDunk);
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
                ? "Keep the ball. Press trigger again, raise your shooting hand and release during an upward motion toward the rim."
                : mode == ControlMode.VR
                ? "Good effort. Pick up a ball, raise your shooting hand and release the trigger during an upward motion. Make the required basket to continue."
                : "You can do even better this time. Pick up another ball, then try the required finish again.");
    }

    private void NotifyBallPickedUp(Holdable ball)
    {
        if (mode == ControlMode.VR && ball != null)
            PulseVR(ball.myRayManipulator, 0.22f, 0.045f);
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
        for (int end = 0; end < 2; end++)
        {
            ShowGuideBanner(end == 0 ? "02 / SOUTH SPARE BALLS" : "02 / NORTH SPARE BALLS",
                "The court has six spare balls for training: three at each end. Take a moment to see this group.");
            Vector3 centre = Vector3.zero;
            for (int i = 0; i < 3; i++) centre += reserveBallPositions[end * 3 + i];
            tutorialViewTarget = centre / 3f + Vector3.up * 1.2f;
            tutorialViewActive = true;
            yield return new WaitForSeconds(5.5f);
        }
        tutorialViewActive = false;
        reservePresentation = null;
        CompleteCurrentStep(GuideStage.FreeThrow);
    }

    private IEnumerator ShowShotZones()
    {
        float[] distances = { 2.45f, 6.0f, 7.65f };
        string[] names = { "INSIDE THE PAINT", "MID-RANGE", "THREE-POINT" };
        string[] details = {
            "In the paint, choose a floater or a standing dunk near the rim. No charge bar for either finish.",
            "At mid-range, aim at the basket when shooting, or run in for a layup or dunk. ",
            "Beyond the arc, aim at the basket and use the narrower green power zone. The make rate is lower. "
        };
        for (int i = 0; i < distances.Length; i++)
        {
            demoSpot = HoopOpening(northRim) - Vector3.forward * distances[i];
            demoSpot.y = courtFloorY + 0.06f;
            ShowGuideZone(i + 1);
            string detail = details[i] + (i == 0 ? "" :
                mode == ControlMode.Computer
                    ? "Green power centre: about " + SuggestedCharge(distances[i]) +
                      "%. Your aim angle is important."
                    : "Use a faster upward and forward arm motion from farther out. Your aim angle is important.");
            ShowGuideBanner(names[i], detail);
            tutorialViewTarget = demoSpot;
            tutorialViewActive = true;
            if (mode == ControlMode.VR)
                ShowGuideBanner(names[i], "Look down at the highlighted floor area. " + detail);
            if (mode == ControlMode.VR)
                yield return WaitForVRLook(demoSpot, 2.5f, 8f);
            else
                yield return new WaitForSeconds(3.5f);
            tutorialViewTarget = HoopOpening(northRim) + Vector3.up * 0.1f;
            if (mode == ControlMode.VR)
                ShowGuideBanner(names[i], "Now look up at the basket. " + detail);
            if (mode == ControlMode.VR)
                yield return WaitForVRLook(tutorialViewTarget, 2.5f, 8f);
            else
                yield return new WaitForSeconds(3.2f);
        }
        HideGuideZones();
        HideGuideMarker();
        ShowGuideBanner("03 / HOW THE SCOREBOARD WORKS",
            (mode == ControlMode.VR ? "Look up at the scoreboard. " : "") +
            "TOTAL SHOTS counts attempts; TOTAL MADE counts baskets. ROUND SHOTS and ROUND MADE record shots and baskets during timed challenges and reset for a new round. The clock shows remaining time; the result appears when it ends.");
        tutorialViewTarget = northScoreboard != null
            ? northScoreboard.position + Vector3.up * 0.35f
            : new Vector3(0f, 6f, 18.1f);
        if (mode == ControlMode.VR)
            yield return WaitForVRLook(tutorialViewTarget, 4f, 10f);
        else
            yield return new WaitForSeconds(5.8f);
        tutorialViewActive = false;
        zonePresentation = null;
        CompleteCurrentStep(GuideStage.Layup);
    }

    private IEnumerator WaitForVRLook(Vector3 target, float minimumTime, float maximumTime)
    {
        float elapsed = 0f;
        float steadyTime = 0f;
        bool continueWasDown = false;
        bool reminderShown = false;
        while (true)
        {
            float dt = Time.deltaTime;
            elapsed += dt;
            if (Camera.main != null)
            {
                Vector3 toward = target - Camera.main.transform.position;
                bool looking = toward.sqrMagnitude > 0.01f &&
                    Vector3.Dot(Camera.main.transform.forward, toward.normalized) >= 0.8f;
                steadyTime = looking ? steadyTime + dt : 0f;
            }
            if (elapsed >= minimumTime && steadyTime >= 0.4f) break;
            if (elapsed >= maximumTime)
            {
                if (!reminderShown && guideBannerText != null)
                {
                    guideBannerText.text += "\n<color=#FFAF78>Look toward the target, or press right A to continue.</color>";
                    reminderShown = true;
                }
                rightControllers.Clear();
                InputDevices.GetDevicesWithCharacteristics(
                    InputDeviceCharacteristics.Right | InputDeviceCharacteristics.Controller,
                    rightControllers);
                bool continueDown = false;
                foreach (UnityEngine.XR.InputDevice device in rightControllers)
                    if (device.TryGetFeatureValue(
                        UnityEngine.XR.CommonUsages.primaryButton, out bool pressed) && pressed)
                        continueDown = true;
                if (continueDown && !continueWasDown) break;
                continueWasDown = continueDown;
            }
            yield return null;
        }
    }

    private void UpdateTutorialView()
    {
        if (!tutorialViewActive || Camera.main == null) return;
        if (mode == ControlMode.Computer)
        {
            if (computerController != null)
                computerController.AimCameraAt(tutorialViewTarget, 75f, 0.28f,
                    -82f, 75f);
            return;
        }
        if (viewLiftTarget == null) return;
        Vector3 toward = tutorialViewTarget - Camera.main.transform.position;
        toward.y = 0f;
        Vector3 forward = Camera.main.transform.forward;
        forward.y = 0f;
        if (toward.sqrMagnitude < 0.1f || forward.sqrMagnitude < 0.1f) return;
        float angle = Vector3.SignedAngle(forward, toward, Vector3.up);
        viewLiftTarget.Rotate(Vector3.up,
            Mathf.Clamp(angle * 1.5f * Time.deltaTime,
                -40f * Time.deltaTime, 40f * Time.deltaTime), Space.World);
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
                    : "Find the ball at centre court, then " + pick + ". Picking it up reveals the six spare balls.");
                break;
            case GuideStage.ReserveBalls:
                ShowGuideBanner("02 / SIX SPARE BALLS",
                    "Six reserve balls are waiting at the two ends of the court for your training. Watch both groups.");
                break;
            case GuideStage.FreeThrow:
                ShowGuideBanner("03 / SHOOTING",
                    mode == ControlMode.Computer
                    ? "Carry a ball into the highlighted area. Aim toward the far basket, hold the left mouse button and try to release while the marker is in the green zone. Its position changes with distance. If you miss, use the feedback to adjust your next shot. Make one basket."
                    : "Carry a ball into the highlighted area. Aim toward the far basket and press trigger again. Raise the ball, then swing your shooting hand upward and release trigger. Hand speed moves the power marker; try to release while it is in the green zone. If you miss, use the feedback to adjust your next shot. Make one basket.");
                break;
            case GuideStage.ShotZones:
                ShowGuideBanner("03 / READ THE FLOOR",
                    "Watch the highlighted inside, mid-range and three-point areas, then look at the basket.");
                break;
            case GuideStage.Layup:
                ShowGuideBanner("04 / THREE-STEP LAYUP",
                    mode == ControlMode.VR
                    ? "Pick up a ball and press trigger again. Run toward the far rim without sprinting. In the highlighted area, raise your shooting arm toward the hoop and release trigger while moving. Make the layup to continue."
                    : "Pick up a ball. Run toward the far rim through the highlighted area. Between 4.2 and 1.8 m, " +
                      shot + ". No power bar; make the layup to continue.");
                break;
            case GuideStage.Floater:
                ShowGuideBanner("04 / CLOSE FLOATER",
                    mode == ControlMode.VR
                    ? "Pick up another ball and stop within 1.8 m of the far rim. Press trigger again, lift your shooting hand gently and release trigger during the upward motion. Make the floater to continue."
                    : "Pick up another ball. Stop within 1.8 m of the far rim, then " +
                      shot + " in the highlighted area. No power bar; make the floater to continue.");
                break;
            case GuideStage.RunDunk:
                ShowGuideBanner("05 / THREE-STEP DUNK",
                    "Pick up a ball. Hold " + sprint +
                    (mode == ControlMode.VR
                        ? " and sprint toward the far hoop. Press trigger again; in the highlighted area, lift your shooting arm toward the rim and release trigger while moving. Make the dunk to continue."
                        : " and run toward the far hoop; press and release the shot control in the highlighted area for a three-step dunk."));
                break;
            case GuideStage.StandingDunk:
                ShowGuideBanner("05 / STANDING DUNK",
                    "Pick up another ball. Stop within 1.1 m of the far rim, hold " + sprint +
                    (mode == ControlMode.VR
                        ? " and press trigger again. Raise your shooting hand near your head and toward the rim, then release trigger during the lift. Make the standing dunk to continue."
                        : " and press and release the shot control in the highlighted area. Make the dunk to continue."));
                break;
            case GuideStage.StartChallenge:
                ShowGuideBanner("06 / FIRST TIMED ROUND",
                    "Pick up a ball, then press " +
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
        reserveRings = new LineRenderer[6];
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
        switch (guideStage)
        {
            case GuideStage.FreeThrow: ShowGuideZone(0); break;
            case GuideStage.Layup:
            case GuideStage.RunDunk: ShowGuideZone(4); break;
            case GuideStage.Floater: ShowGuideZone(5); break;
            case GuideStage.StandingDunk: ShowGuideZone(6); break;
            default: HideGuideZones(); break;
        }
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
            float[] best = { float.MaxValue, float.MaxValue, float.MaxValue };
            foreach (Holdable ball in balls)
            {
                if (ball == null || !ball.name.StartsWith("Ball ") ||
                    Mathf.Sign(ball.transform.position.z) != sign ||
                    Mathf.Abs(ball.transform.position.z) < 10f) continue;
                float rank = Mathf.Abs(ball.transform.position.x);
                for (int i = 0; i < 3; i++)
                {
                    if (rank >= best[i]) continue;
                    for (int j = 2; j > i; j--)
                    {
                        best[j] = best[j - 1];
                        reserveBallPositions[end * 3 + j] =
                            reserveBallPositions[end * 3 + j - 1];
                    }
                    best[i] = rank;
                    reserveBallPositions[end * 3 + i] = ball.transform.position;
                    break;
                }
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
