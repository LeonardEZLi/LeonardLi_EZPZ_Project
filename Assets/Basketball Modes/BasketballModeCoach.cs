using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using UnityEngine.XR;

/// <summary>
/// Basketball-scene-only HUD, guided practice, and close-range finishes.
/// Uses the existing EZPZ Holdable release event; other scenes are unaffected.
/// </summary>
[DefaultExecutionOrder(250)]
public sealed partial class BasketballModeCoach : MonoBehaviour
{
    public enum ControlMode { Computer, VR }

    [SerializeField] private ControlMode mode;
    [SerializeField] private TextMeshProUGUI tutorialText;
    [SerializeField] private TextMeshProUGUI zoneText;
    [SerializeField] private Transform northRim;
    [SerializeField] private Transform southRim;
    [SerializeField] private CooldownGate challengeGate;
    [SerializeField] private AudioClip dunkClip;
    [SerializeField] private AudioClip footstepClip;
    [SerializeField] private AudioClip footstepClipB;
    [SerializeField] private AudioClip outsideFootstepClip;
    [SerializeField] private AudioClip squeakClip;
    [SerializeField] private AudioClip jumpClip;
    [SerializeField] private AudioClip landingClip;
    [SerializeField] private AudioClip floorClip;
    [SerializeField] private AudioClip releaseClip;
    [SerializeField] private float finishRadius = 4.19f;
    [SerializeField] private float closeRadius = 1.80f;
    [SerializeField] private float threePointRange = 6.71f;
    [SerializeField] private float deepThreeRange = 8.74f;

    private readonly Dictionary<Holdable, UnityAction> releaseListeners = new Dictionary<Holdable, UnityAction>();
    private readonly HashSet<Holdable> heldBalls = new HashSet<Holdable>();
    private readonly Dictionary<Holdable, Vector3> pickupPositions = new Dictionary<Holdable, Vector3>();
    private readonly Dictionary<Holdable, Vector3> heldRestLocalPositions = new Dictionary<Holdable, Vector3>();
    private readonly List<InputDevice> rightControllers = new List<InputDevice>();
    private readonly List<InputDevice> leftControllers = new List<InputDevice>();
    private readonly List<Image> throwBars = new List<Image>();
    private readonly List<RaycastInteractor> shotInteractors = new List<RaycastInteractor>();
    private Holdable[] balls;
    private Holdable requestedDunk;
    private bool vrTrainingWasDown;
    private bool finishingDunk;
    private bool finishingShot;
    private float towardSpeed;
    private float currentRadialSpeed;
    private float approachTime;
    private float footstepClock;
    private float currentMoveSpeed;
    private float dribblePhase;
    private float courtFloorY;
    private float airborneTime;
    private float lastFootstepTime = -10f;
    private float lastRunningSpeed;
    private int approachSteps;
    private int footstepCount;
    private Vector3 previousApproachPosition;
    private Transform movementOrigin;
    private CharacterController movementController;
    private StarterAssets.FirstPersonController computerController;
    private Transform activeAimRim;
    private bool activeFloaterAim;
    private AudioSource footstepSource;
    private Holdable activeDribbleBall;
    private Transform dribbleParent;
    private Vector3 dribbleBaseLocalPosition;
    private bool alternateStep;
    private bool wasMoving;
    private bool wasGrounded;
    private Transform viewLiftTarget;
    private float viewLiftBaseY;
    private Vector3 viewLiftBaseLocalPosition;
    private Coroutine viewLiftRoutine;
    private bool computerControlSuspended;
    private Holdable guidedBall;
    private bool guidedBallWasTrigger;

    private void Start()
    {
        balls = FindObjectsByType<Holdable>();
        foreach (Holdable ball in balls)
        {
            if (ball == null || !ball.name.StartsWith("Ball ")) continue;
            Holdable captured = ball;
            UnityAction listener = () => OnBallReleased(captured);
            captured.onDrop.AddListener(listener);
            releaseListeners.Add(captured, listener);
            if (floorClip != null)
                captured.gameObject.AddComponent<BasketballBallAudio>().Initialize(floorClip);
        }

        if (mode == ControlMode.Computer)
        {
            GameObject player = GameObject.FindWithTag("Player");
            if (player != null) movementOrigin = player.transform;
            GameObject cameraTarget = GameObject.FindWithTag("CinemachineTarget");
            if (cameraTarget != null) viewLiftTarget = cameraTarget.transform;
        }
        else if (Camera.main != null)
        {
            // Move the XR camera's parent, leaving headset tracking untouched.
            viewLiftTarget = Camera.main.transform.parent;
            movementController = Camera.main.GetComponentInParent<CharacterController>();
            if (movementController != null) movementOrigin = movementController.transform;
        }
        if (movementOrigin != null && movementController == null)
            movementController = movementOrigin.GetComponent<CharacterController>();
        if (mode == ControlMode.Computer && movementOrigin != null)
            computerController = movementOrigin.GetComponent<StarterAssets.FirstPersonController>();
        GameObject courtFloor = GameObject.Find("Floor Collider");
        Collider floorCollider = courtFloor != null ? courtFloor.GetComponent<Collider>() : null;
        courtFloorY = floorCollider != null ? floorCollider.bounds.max.y : 0f;
        wasGrounded = movementController == null || movementController.isGrounded;
        foreach (RaycastInteractor interactor in FindObjectsByType<RaycastInteractor>())
        {
            interactor.beforeThrow += TryDunkOnShot;
            shotInteractors.Add(interactor);
            if (interactor.throwForceBar != null && !throwBars.Contains(interactor.throwForceBar))
                throwBars.Add(interactor.throwForceBar);
        }
        footstepSource = new GameObject("Court Footsteps").AddComponent<AudioSource>();
        footstepSource.spatialBlend = 0.35f;
        footstepSource.playOnAwake = false;
        previousApproachPosition = ApproachPosition();
        if (viewLiftTarget != null)
        {
            viewLiftBaseLocalPosition = viewLiftTarget.localPosition;
            viewLiftBaseY = viewLiftBaseLocalPosition.y;
        }
        if (challengeGate != null)
            challengeGate.onSuccessfulExecute.AddListener(OnTrainingStarted);
        InitializeGuidedTutorial();
        UpdateZone();
    }

    private void OnDisable()
    {
        StopDribble();
        CleanupGuidedTutorial();
        activeAimRim = null;
        activeFloaterAim = false;
        if (viewLiftRoutine != null) StopCoroutine(viewLiftRoutine);
        RestoreViewHeight();
        RestoreComputerControl();
        ReleaseGuidedBall();
        foreach (Image bar in throwBars)
            if (bar != null) bar.enabled = true;
    }

    private void OnDestroy()
    {
        foreach (RaycastInteractor interactor in shotInteractors)
            if (interactor != null) interactor.beforeThrow -= TryDunkOnShot;
        foreach (KeyValuePair<Holdable, UnityAction> pair in releaseListeners)
            if (pair.Key != null) pair.Key.onDrop.RemoveListener(pair.Value);
        if (challengeGate != null)
            challengeGate.onSuccessfulExecute.RemoveListener(OnTrainingStarted);
        if (footstepSource != null) Destroy(footstepSource.gameObject);
    }

    private void OnTrainingStarted()
    {
        NotifyTrainingStarted();
    }

    private void Update()
    {
        Vector3 currentPosition = ApproachPosition();
        float moveSpeed = PlanarDistance(currentPosition, previousApproachPosition) /
            Mathf.Max(Time.deltaTime, 0.001f);
        currentMoveSpeed = moveSpeed;
        UpdateApproach(currentPosition);
        UpdateGroundContact();
        UpdateFootsteps(moveSpeed);

        foreach (Holdable ball in releaseListeners.Keys)
        {
            if (ball == null) continue;
            if (ball.moving && ball.myRayManipulator != null)
            {
                if (heldBalls.Add(ball))
                {
                    pickupPositions[ball] = ApproachPosition();
                    NotifyBallPickedUp(ball);
                }
            }
        }

        UpdateTrainingRestart();
        UpdateThrowBars();
        UpdateGuidedTutorial();
        UpdateZone();
    }

    private void LateUpdate()
    {
        UpdateFinishAim();
        UpdateTutorialView();
        KeepComputerBallAboveFloor();
        UpdateDribble();
    }

    private void KeepComputerBallAboveFloor()
    {
        if (mode != ControlMode.Computer || finishingShot || finishingDunk) return;
        foreach (Holdable ball in releaseListeners.Keys)
        {
            if (ball == null || !ball.moving || ball.myRayManipulator == null ||
                ball.transform.parent != ball.myRayManipulator.pickupAttachPoint)
            {
                heldRestLocalPositions.Remove(ball);
                continue;
            }

            if (!heldRestLocalPositions.TryGetValue(ball, out Vector3 restPosition))
            {
                restPosition = ball.transform.localPosition;
                heldRestLocalPositions.Add(ball, restPosition);
            }
            ball.transform.localPosition = restPosition;

            Collider ballCollider = ball.GetComponent<Collider>();
            float radius = ballCollider != null ? ballCollider.bounds.extents.y : 0.12f;
            Vector3 position = ball.transform.position;
            position.y = Mathf.Max(position.y, courtFloorY + radius + 0.02f);
            ball.transform.position = position;
        }
    }

    private void UpdateFinishAim()
    {
        if (activeAimRim == null || Camera.main == null) return;
        Vector3 target = HoopOpening(activeAimRim) +
            Vector3.up * (activeFloaterAim ? 0f : 0.12f);
        if (mode == ControlMode.Computer)
        {
            if (computerController != null)
                computerController.AimCameraAt(target,
                    activeFloaterAim ? 150f : 85f,
                    activeFloaterAim ? 0.08f : 0.18f,
                    activeFloaterAim ? -82f : -28f);
            return;
        }
        if (viewLiftTarget == null) return;
        Vector3 flat = target - Camera.main.transform.position;
        flat.y = 0f;
        Vector3 forward = Camera.main.transform.forward;
        forward.y = 0f;
        if (flat.sqrMagnitude < 0.16f || forward.sqrMagnitude < 0.01f) return;
        float difference = Vector3.SignedAngle(forward, flat, Vector3.up);
        if (Mathf.Abs(difference) < 2f) return;
        float yaw = Mathf.Clamp(difference * 1.8f * Time.deltaTime,
            -18f * Time.deltaTime, 18f * Time.deltaTime);
        viewLiftTarget.Rotate(Vector3.up, yaw, Space.World);
    }

    private bool SprintHeld()
    {
        if (mode == ControlMode.Computer)
        {
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            return keyboard != null &&
                (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
        }

        leftControllers.Clear();
        InputDevices.GetDevicesWithCharacteristics(
            InputDeviceCharacteristics.Left | InputDeviceCharacteristics.Controller,
            leftControllers);
        foreach (InputDevice device in leftControllers)
        {
            bool value;
            if (device.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out value) && value)
                return true;
        }
        return false;
    }

    private bool TrainingPressed()
    {
        leftControllers.Clear();
        InputDevices.GetDevicesWithCharacteristics(
            InputDeviceCharacteristics.Left | InputDeviceCharacteristics.Controller,
            leftControllers);
        bool down = false;
        foreach (InputDevice device in leftControllers)
        {
            bool value;
            if (device.TryGetFeatureValue(CommonUsages.primaryButton, out value) && value)
                down = true;
        }
        bool pressed = down && !vrTrainingWasDown;
        vrTrainingWasDown = down;
        return pressed;
    }

    private Vector3 ApproachPosition()
    {
        return movementOrigin != null ? movementOrigin.position : ViewPosition();
    }

    private void UpdateApproach(Vector3 position)
    {
        Transform rim = NearestRim(position);
        float dt = Time.deltaTime;
        if (rim != null && dt > 0.001f)
        {
            Vector3 direction = HoopOpening(rim) - position;
            direction.y = 0f;
            Vector3 displacement = position - previousApproachPosition;
            displacement.y = 0f;
            float radialSpeed = direction.sqrMagnitude > 0.01f
                ? Vector3.Dot(displacement / dt, direction.normalized) : 0f;
            currentRadialSpeed = radialSpeed;
            towardSpeed = Mathf.Lerp(towardSpeed, radialSpeed,
                1f - Mathf.Exp(-12f * dt));
            approachTime = towardSpeed >= 0.55f
                ? Mathf.Min(approachTime + dt, 0.5f)
                : Mathf.Max(approachTime - 2f * dt, 0f);
        }
        else currentRadialSpeed = 0f;
        previousApproachPosition = position;
    }

    private bool IsApproachingHoop()
    {
        return towardSpeed >= 0.45f && currentRadialSpeed >= 0.35f &&
            approachTime >= 0.10f;
    }

    private bool IsVeryClose(Vector3 position, Transform rim)
    {
        return IsInFinishHalfCircle(position, rim) &&
            PlanarDistance(position, HoopOpening(rim)) <= closeRadius;
    }

    private bool IsStandingDunkRange(Vector3 position, Transform rim)
    {
        return IsInFinishHalfCircle(position, rim) &&
            PlanarDistance(position, HoopOpening(rim)) <= 1.10f;
    }

    private void UpdateFootsteps(float speed)
    {
        if (finishingShot || finishingDunk || speed < 0.65f ||
            (mode == ControlMode.Computer && movementController != null &&
             !movementController.isGrounded))
        {
            footstepClock = 0f;
            wasMoving = false;
            if (Time.time - lastFootstepTime > 0.55f) approachSteps = 0;
            return;
        }
        float interval = Mathf.Lerp(0.46f, 0.29f,
            Mathf.InverseLerp(0.65f, 4.5f, speed));
        if (!wasMoving) footstepClock = interval;
        wasMoving = true;
        footstepClock += Time.deltaTime;
        if (footstepClock >= interval)
        {
            footstepClock -= interval;
            PlayFootstep();
            Vector3 position = ViewPosition();
            Transform rim = NearestRim(position);
            if (rim != null && IsInFinishHalfCircle(position, rim) && IsApproachingHoop())
            {
                approachSteps = Time.time - lastFootstepTime < 0.55f
                    ? Mathf.Min(approachSteps + 1, 2) : 1;
                lastFootstepTime = Time.time;
                lastRunningSpeed = speed;
            }
            else approachSteps = 0;
        }
    }

    private void PlayFootstep()
    {
        if (footstepClip == null || footstepSource == null) return;
        Vector3 feet = ApproachPosition();
        bool onCourt = Mathf.Abs(feet.x) <= 7.62f &&
            Mathf.Abs(feet.z) <= 14.325f;
        footstepSource.transform.position = feet;
        footstepSource.pitch = Random.Range(0.95f, 1.04f);
        AudioClip clip = !onCourt && outsideFootstepClip != null
            ? outsideFootstepClip
            : alternateStep && footstepClipB != null
                ? footstepClipB : footstepClip;
        alternateStep = !alternateStep;
        float speedMix = Mathf.InverseLerp(0.65f, 4.5f, currentMoveSpeed);
        footstepSource.PlayOneShot(clip, onCourt
            ? Mathf.Lerp(0.07f, 0.11f, speedMix)
            : Mathf.Lerp(0.05f, 0.08f, speedMix));
        footstepCount++;
        if (onCourt && currentMoveSpeed > 2.2f && squeakClip != null &&
            footstepCount % 9 == 0)
            footstepSource.PlayOneShot(squeakClip, 0.025f);
    }

    private void UpdateGroundContact()
    {
        if (mode != ControlMode.Computer || movementController == null) return;
        bool grounded = movementController.isGrounded;
        if (!grounded)
        {
            if (wasGrounded && movementController.velocity.y > 0.2f)
                PlayTakeoff(0.5f);
            airborneTime += Time.deltaTime;
        }
        else
        {
            if (!wasGrounded && airborneTime > 0.10f)
                PlayLanding(0.5f);
            airborneTime = 0f;
        }
        wasGrounded = grounded;
    }

    private void PlayTakeoff(float height)
    {
        if (jumpClip == null || footstepSource == null) return;
        footstepSource.transform.position = ApproachPosition();
        footstepSource.pitch = Random.Range(0.97f, 1.04f);
        footstepSource.PlayOneShot(jumpClip, Mathf.Lerp(0.23f, 0.38f,
            Mathf.InverseLerp(0.2f, 1.5f, height)));
    }

    private void PlayLanding(float height)
    {
        if (landingClip == null || footstepSource == null) return;
        footstepSource.transform.position = ApproachPosition();
        footstepSource.pitch = Random.Range(0.92f, 1.03f);
        footstepSource.PlayOneShot(landingClip, Mathf.Lerp(0.26f, 0.44f,
            Mathf.InverseLerp(0.2f, 1.5f, height)));
    }

    private void PlayReleaseSound()
    {
        if (releaseClip == null || footstepSource == null) return;
        footstepSource.transform.position = ViewPosition();
        footstepSource.pitch = Random.Range(0.96f, 1.04f);
        footstepSource.PlayOneShot(releaseClip, 0.36f);
    }

    private void UpdateThrowBars()
    {
        Vector3 position = ViewPosition();
        Transform rim = NearestRim(position);
        bool assisted = rim != null &&
            (IsVeryClose(position, rim) ||
             (IsInFinishHalfCircle(position, rim) && IsApproachingHoop()));
        bool carryingBall = false;
        foreach (Holdable ball in releaseListeners.Keys)
            if (ball != null && ball.moving && ball.myRayManipulator != null)
            {
                carryingBall = true;
                break;
            }
        bool show = !(finishingShot || finishingDunk || (carryingBall && assisted));
        foreach (Image bar in throwBars)
            if (bar != null) bar.enabled = show;
    }

    private void UpdateDribble()
    {
        Holdable candidate = null;
        if (!finishingShot && !finishingDunk)
        {
            foreach (Holdable ball in releaseListeners.Keys)
            {
                if (ball == null || !ball.moving || ball.myRayManipulator == null) continue;
                RaycastInteractor interactor = ball.myRayManipulator;
                bool finishBounce = activeDribbleBall == ball &&
                    dribblePhase > 0.02f && dribblePhase < 0.95f;
                if (interactor.holdableSubject == ball && interactor.throwFlag &&
                    interactor.primaryLiftFlag && ball.transform.parent == interactor.pickupAttachPoint &&
                    (currentMoveSpeed >= 0.55f || finishBounce) &&
                    pickupPositions.TryGetValue(ball, out Vector3 pickedAt) &&
                    PlanarDistance(ApproachPosition(), pickedAt) >= 0.25f)
                {
                    candidate = ball;
                    break;
                }
            }
        }
        if (candidate != activeDribbleBall)
        {
            StopDribble();
            if (candidate == null) return;
            activeDribbleBall = candidate;
            dribbleParent = candidate.transform.parent;
            dribbleBaseLocalPosition = candidate.transform.localPosition;
            dribblePhase = 0f;
        }
        if (activeDribbleBall == null || dribbleParent == null) return;
        Vector3 handPosition = dribbleParent.TransformPoint(dribbleBaseLocalPosition);
        Collider ballCollider = activeDribbleBall.GetComponent<Collider>();
        float radius = ballCollider != null ? ballCollider.bounds.extents.y : 0.12f;
        handPosition.y = DribbleWaistHeight(radius);
        float drop = Mathf.Max(0f, handPosition.y - courtFloorY - radius);
        if (drop < 0.20f) return;
        float previous = dribblePhase;
        float rate = Mathf.Lerp(1.45f, 2.35f,
            Mathf.InverseLerp(0.2f, 4.5f, currentMoveSpeed));
        dribblePhase = Mathf.Repeat(dribblePhase + Time.deltaTime * rate, 1f);
        float down = Mathf.Pow(Mathf.Sin(Mathf.PI * dribblePhase), 1.2f);
        activeDribbleBall.transform.position = handPosition - Vector3.up * drop * down;
        if (previous < 0.5f && dribblePhase >= 0.5f)
        {
            BasketballBallAudio audio = activeDribbleBall.GetComponent<BasketballBallAudio>();
            if (audio != null)
                audio.PlayDribble(Mathf.InverseLerp(0.2f, 4.5f, currentMoveSpeed));
        }
    }

    private float DribbleWaistHeight(float ballRadius)
    {
        float feetY = movementController != null
            ? movementController.bounds.min.y
            : movementOrigin != null ? movementOrigin.position.y : courtFloorY;
        float playerHeight = mode == ControlMode.VR && Camera.main != null
            ? Mathf.Clamp(ViewPosition().y - feetY, 1.2f, 2.2f)
            : movementController != null && movementController.bounds.size.y > 1f
                ? movementController.bounds.size.y
                : Mathf.Max(1.4f, ViewPosition().y - feetY);
        return Mathf.Max(feetY + playerHeight * 0.5f,
            courtFloorY + ballRadius + 0.2f);
    }

    private void StopDribble()
    {
        if (activeDribbleBall != null && dribbleParent != null &&
            activeDribbleBall.transform.parent == dribbleParent)
            activeDribbleBall.transform.localPosition = dribbleBaseLocalPosition;
        activeDribbleBall = null;
        dribbleParent = null;
        dribblePhase = 0f;
    }

    private IEnumerator RunThreeSteps(Transform rim, Holdable releasedBall,
        float takeoffDistance)
    {
        Transform cameraTransform = Camera.main != null ? Camera.main.transform : null;
        Vector3 handOffset = releasedBall != null && cameraTransform != null
            ? cameraTransform.InverseTransformPoint(releasedBall.transform.position)
            : Vector3.zero;
        // Count footsteps already made during the approach. The finish only
        // completes the remaining running stride(s), then jumps.
        int countedSteps = Time.time - lastFootstepTime <= 0.55f ? approachSteps : 0;
        int stepsRemaining = Mathf.Clamp(3 - countedSteps, 1, 3);
        float distanceToTakeoff = PlanarDistance(ApproachPosition(), HoopOpening(rim)) -
            takeoffDistance;
        stepsRemaining = Mathf.Min(stepsRemaining,
            Mathf.Max(1, Mathf.CeilToInt(distanceToTakeoff / 0.85f)));
        float stride = Mathf.Lerp(0.32f, 0.26f,
            Mathf.InverseLerp(1.5f, 5f, lastRunningSpeed));
        for (int step = 0; step < stepsRemaining; step++)
        {
            float elapsed = 0f;
            while (elapsed < stride && rim != null)
            {
                float dt = Time.deltaTime;
                elapsed += dt;
                if (movementController != null && movementController.enabled)
                {
                    Vector3 toward = HoopOpening(rim) - ApproachPosition();
                    toward.y = 0f;
                    float remaining = toward.magnitude - takeoffDistance;
                    if (remaining > 0.01f)
                        movementController.Move(toward.normalized *
                            Mathf.Min(remaining, Mathf.Max(3.1f, lastRunningSpeed) * dt));
                }
                if (releasedBall != null && cameraTransform != null)
                {
                    float gather = step == stepsRemaining - 1
                        ? Mathf.SmoothStep(0f, 0.11f, Mathf.Clamp01(elapsed / stride))
                        : 0f;
                    releasedBall.transform.position =
                        cameraTransform.TransformPoint(handOffset) + Vector3.up * gather;
                }
                yield return null;
            }
            PlayFootstep();
        }
        approachSteps = 0;
    }

    private bool TryDunkOnShot(Holdable ball)
    {
        if (guidePhase != GuidePhase.Active && guidePhase != GuidePhase.Finished)
            return false;
        if (guideStage == GuideStage.ReserveBalls || guideStage == GuideStage.ShotZones ||
            finishingDunk || finishingShot || !SprintHeld() || ball == null ||
            !ball.moving || ball.myRayManipulator == null) return false;
        Vector3 view = ViewPosition();
        Transform rim = NearestRim(view);
        if (rim == null || !IsInFinishHalfCircle(view, rim) ||
            (!IsApproachingHoop() && !IsStandingDunkRange(view, rim)))
            return false;
        finishingDunk = true;
        activeAimRim = rim;
        StartCoroutine(PerformDunk(ball, rim, !IsStandingDunkRange(view, rim)));
        return true;
    }

    private IEnumerator PerformDunk(Holdable ball, Transform rim, bool threeStep)
    {
        if (ball == null || rim == null || !ball.moving || ball.myRayManipulator == null)
        {
            finishingDunk = false;
            activeAimRim = null;
            yield break;
        }
        Rigidbody body = ball.GetComponent<Rigidbody>();
        Collider hitbox = ball.GetComponent<Collider>();
        if (body == null)
        {
            finishingDunk = false;
            activeAimRim = null;
            yield break;
        }
        SuspendComputerControl();
        if (activeDribbleBall == ball) StopDribble();
        requestedDunk = ball;
        ball.ForceDrop();
        if (ball == null)
        {
            finishingDunk = false;
            RestoreComputerControl();
            yield break;
        }
        bool wasTrigger = hitbox != null && hitbox.isTrigger;
        body.linearVelocity = Vector3.zero;
        body.isKinematic = true;
        if (hitbox != null) hitbox.isTrigger = true;
        guidedBall = ball;
        guidedBallWasTrigger = wasTrigger;
        if (threeStep)
            yield return RunThreeSteps(rim, ball, 1.10f);
        if (ball == null || rim == null)
        {
            ReleaseGuidedBall();
            finishingDunk = false;
            activeAimRim = null;
            RestoreComputerControl();
            yield break;
        }

        Vector3 opening = HoopOpening(rim);
        Vector3 outside = ViewPosition() - opening;
        outside.y = 0f;
        if (outside.sqrMagnitude < 0.01f)
            outside = -Mathf.Sign(rim.position.z) * Vector3.forward;
        outside.Normalize();
        Vector3 rimSide = opening + outside * 0.49f + Vector3.up * 0.38f;
        Vector3 releasePoint = opening + outside * 0.27f + Vector3.up * 0.23f;
        Vector3 ballStart = ball.transform.position;
        bool startsUnderRim = PlanarDistance(ballStart, opening) < 0.44f &&
            ballStart.y < opening.y + 0.20f;
        Vector3 safeOutside = opening + outside * 0.55f;
        safeOutside.y = ballStart.y;
        Vector3 towardRim = -outside;
        float viewReach = Mathf.Clamp(PlanarDistance(ViewPosition(), opening) - 0.63f,
            0f, 0.30f);
        Transform cameraTransform = Camera.main != null ? Camera.main.transform : null;
        Vector3 handLocal = cameraTransform != null
            ? cameraTransform.InverseTransformPoint(ball.transform.position) : Vector3.zero;
        float height = Mathf.Clamp(opening.y - ViewPosition().y - 0.20f,
            1.05f, 1.75f);
        PlayTakeoff(height);
        const float rise = 0.36f;
        const float hang = 0.44f;
        const float fall = 0.46f;
        const float releaseTime = 0.43f;
        const float ballDropTime = 0.12f;
        float elapsed = 0f;
        bool ballReleased = false;
        while (elapsed < rise + hang + fall && rim != null)
        {
            elapsed += Time.deltaTime;
            float elevation = JumpElevation(elapsed, rise, hang, fall);
            SetDunkViewPose(height * elevation, viewReach * elevation, towardRim);
            if (ball != null && elapsed < releaseTime)
            {
                float progress = Mathf.Clamp01(elapsed / releaseTime);
                Vector3 hand = cameraTransform != null
                    ? cameraTransform.TransformPoint(handLocal) : ball.transform.position;
                if (startsUnderRim && progress < 0.20f)
                    ball.transform.position = Vector3.Lerp(ballStart, safeOutside,
                        Mathf.SmoothStep(0f, 1f, progress / 0.20f));
                else if (progress < 0.74f)
                    ball.transform.position = Vector3.Lerp(
                        startsUnderRim ? safeOutside : hand, rimSide,
                        Mathf.SmoothStep(0f, 1f,
                            startsUnderRim ? (progress - 0.20f) / 0.54f
                                           : progress / 0.74f));
                else
                    ball.transform.position = Vector3.Lerp(rimSide, releasePoint,
                        Mathf.SmoothStep(0f, 1f, (progress - 0.74f) / 0.26f));
            }
            else if (ball != null && !ballReleased)
            {
                ball.transform.position = releasePoint;
                PlayReleaseSound();
                ballReleased = true;
            }
            else if (ball != null && elapsed < releaseTime + ballDropTime)
            {
                float drop = Mathf.Clamp01((elapsed - releaseTime) / ballDropTime);
                ball.transform.position = Vector3.Lerp(releasePoint,
                    opening + Vector3.up * 0.04f, Mathf.SmoothStep(0f, 1f, drop));
            }
            else if (ball != null && body.isKinematic)
            {
                ball.transform.position = opening + Vector3.up * 0.04f;
                if (hitbox != null) hitbox.isTrigger = wasTrigger;
                body.isKinematic = false;
                body.useGravity = true;
                body.linearVelocity = Vector3.down * 2.4f;
                guidedBall = null;
                if (dunkClip != null)
                    AudioSource.PlayClipAtPoint(dunkClip, opening, 0.85f);
            }
            yield return null;
        }
        if (ball != null && body.isKinematic)
        {
            if (hitbox != null) hitbox.isTrigger = wasTrigger;
            body.isKinematic = false;
            body.useGravity = true;
        }
        guidedBall = null;
        RestoreViewHeight();
        PlayLanding(height);
        RestoreComputerControl();
        activeAimRim = null;
        finishingDunk = false;
    }

    private void OnBallReleased(Holdable ball)
    {
        if (ball == null) return;
        if (activeDribbleBall == ball) StopDribble();
        bool wasHeld = heldBalls.Remove(ball) || ball.myRayManipulator != null || requestedDunk == ball;
        pickupPositions.Remove(ball);
        heldRestLocalPositions.Remove(ball);
        if (!wasHeld) return;
        if (requestedDunk != ball && (finishingDunk || finishingShot))
        {
            PlayReleaseSound();
            return;
        }
        Vector3 view = ViewPosition();
        Transform rim = NearestRim(view);
        if (requestedDunk == ball)
        {
            requestedDunk = null;
            NotifyTutorialShot(ball, "DUNK", view);
        }
        else if (rim != null && IsVeryClose(view, rim))
        {
            finishingShot = true;
            activeAimRim = rim;
            activeFloaterAim = true;
            NotifyTutorialShot(ball, "FLOATER", view);
            PlayReleaseSound();
            StartCoroutine(AssistFloater(ball, rim));
        }
        else if (rim != null && IsInFinishHalfCircle(view, rim) && IsApproachingHoop())
        {
            finishingShot = true;
            activeAimRim = rim;
            NotifyTutorialShot(ball, "LAYUP", view);
            StartCoroutine(AssistLayup(ball, rim));
        }
        else
        {
            NotifyTutorialShot(ball, "SHOT", view);
            PlayReleaseSound();
        }
    }

    private void StartViewLift(float height, float rise, float hang, float fall)
    {
        if (viewLiftTarget == null) return;
        if (viewLiftRoutine != null) StopCoroutine(viewLiftRoutine);
        RestoreViewHeight();
        if (height > 0.2f) PlayTakeoff(height);
        viewLiftRoutine = StartCoroutine(AnimateViewLift(height, rise, hang, fall));
    }

    private void SuspendComputerControl()
    {
        if (mode == ControlMode.Computer && computerController != null &&
            computerController.enabled)
        {
            computerController.enabled = false;
            computerControlSuspended = true;
        }
    }

    private void RestoreComputerControl()
    {
        if (!computerControlSuspended) return;
        if (computerController != null) computerController.enabled = true;
        computerControlSuspended = false;
    }

    private void ReleaseGuidedBall()
    {
        if (guidedBall != null)
        {
            Collider hitbox = guidedBall.GetComponent<Collider>();
            Rigidbody body = guidedBall.GetComponent<Rigidbody>();
            if (hitbox != null) hitbox.isTrigger = guidedBallWasTrigger;
            if (body != null)
            {
                body.isKinematic = false;
                body.useGravity = true;
            }
        }
        guidedBall = null;
    }

    private void SetFinishViewHeight(float height)
    {
        if (viewLiftTarget == null) return;
        Vector3 position = viewLiftTarget.localPosition;
        position.y = viewLiftBaseY + height;
        viewLiftTarget.localPosition = position;
    }

    private void SetDunkViewPose(float height, float reach, Vector3 direction)
    {
        if (viewLiftTarget == null) return;
        Vector3 localDirection = viewLiftTarget.parent != null
            ? viewLiftTarget.parent.InverseTransformDirection(direction)
            : direction;
        localDirection.y = 0f;
        Vector3 position = viewLiftBaseLocalPosition + localDirection.normalized * reach;
        position.y = viewLiftBaseY + height;
        viewLiftTarget.localPosition = position;
    }

    private static float JumpElevation(float elapsed, float rise, float hang,
        float fall)
    {
        if (elapsed < rise)
            return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / rise));
        if (elapsed < rise + hang) return 1f;
        return 1f - Mathf.SmoothStep(0f, 1f,
            Mathf.Clamp01((elapsed - rise - hang) / fall));
    }

    private IEnumerator AnimateViewLift(float height, float rise, float hang, float fall)
    {
        float elapsed = 0f;
        float duration = rise + hang + fall;
        while (elapsed < duration && viewLiftTarget != null)
        {
            elapsed += Time.deltaTime;
            float elevation;
            if (elapsed < rise)
            {
                float progress = Mathf.Clamp01(elapsed / rise);
                elevation = Mathf.SmoothStep(0f, 1f, progress);
            }
            else if (elapsed < rise + hang)
            {
                float progress = Mathf.Clamp01((elapsed - rise) / hang);
                elevation = 1f - 0.025f * Mathf.Sin(Mathf.PI * progress);
            }
            else
            {
                float progress = Mathf.Clamp01((elapsed - rise - hang) / fall);
                elevation = 1f - Mathf.SmoothStep(0f, 1f, progress);
            }
            Vector3 position = viewLiftTarget.localPosition;
            position.y = viewLiftBaseY + elevation * height;
            viewLiftTarget.localPosition = position;
            yield return null;
        }
        RestoreViewHeight();
        if (height > 0.2f) PlayLanding(height);
        activeAimRim = null;
        activeFloaterAim = false;
        viewLiftRoutine = null;
    }

    private void RestoreViewHeight()
    {
        if (viewLiftTarget == null) return;
        viewLiftTarget.localPosition = viewLiftBaseLocalPosition;
    }

    private IEnumerator AssistLayup(Holdable ball, Transform rim)
    {
        // EZPZ finishes its ordinary release in this frame. The guided finish
        // then owns the ball and view on one shared timeline.
        yield return null;
        if (ball == null || rim == null || ball.moving)
        {
            finishingShot = false;
            activeAimRim = null;
            yield break;
        }
        Rigidbody body = ball.GetComponent<Rigidbody>();
        Collider hitbox = ball.GetComponent<Collider>();
        if (body == null)
        {
            finishingShot = false;
            activeAimRim = null;
            yield break;
        }
        bool wasTrigger = hitbox != null && hitbox.isTrigger;
        body.linearVelocity = Vector3.zero;
        body.isKinematic = true;
        if (hitbox != null) hitbox.isTrigger = true;
        guidedBall = ball;
        guidedBallWasTrigger = wasTrigger;
        SuspendComputerControl();
        yield return RunThreeSteps(rim, ball, 2.05f);
        if (ball == null || rim == null)
        {
            ReleaseGuidedBall();
            finishingShot = false;
            activeAimRim = null;
            RestoreComputerControl();
            yield break;
        }
        Transform cameraTransform = Camera.main != null ? Camera.main.transform : null;
        Vector3 handLocal = cameraTransform != null
            ? cameraTransform.InverseTransformPoint(ball.transform.position) : Vector3.zero;
        Vector3 opening = HoopOpening(rim);
        const float rise = 0.34f;
        const float hang = 0.12f;
        const float fall = 0.48f;
        const float releaseTime = 0.28f;
        const float flightTime = 0.52f;
        const float height = 0.95f;
        PlayTakeoff(height);
        float elapsed = 0f;
        Vector3 releasePoint = ball.transform.position;
        bool shotReleased = false;
        bool ballFree = false;
        while (elapsed < rise + hang + fall && rim != null)
        {
            elapsed += Time.deltaTime;
            SetFinishViewHeight(height * JumpElevation(elapsed, rise, hang, fall));
            if (ball != null && elapsed < releaseTime)
            {
                if (cameraTransform != null)
                    ball.transform.position = cameraTransform.TransformPoint(handLocal);
            }
            else if (ball != null && !shotReleased)
            {
                releasePoint = ball.transform.position;
                shotReleased = true;
                PlayReleaseSound();
            }
            else if (ball != null && !ballFree &&
                elapsed < releaseTime + flightTime)
            {
                float progress = Mathf.Clamp01((elapsed - releaseTime) / flightTime);
                Vector3 top = opening + Vector3.up * 0.31f;
                Vector3 position = Vector3.Lerp(releasePoint, top,
                    Mathf.SmoothStep(0f, 1f, progress));
                position.y = Mathf.Lerp(releasePoint.y, top.y, progress) +
                    0.55f * 4f * progress * (1f - progress);
                // The ball may not rise through the rim from underneath,
                // even when a VR hand starts unusually close to its centre.
                Vector3 radial = position - opening;
                radial.y = 0f;
                if (position.y < opening.y + 0.20f && radial.magnitude < 0.45f)
                {
                    Vector3 outward = releasePoint - opening;
                    outward.y = 0f;
                    if (outward.sqrMagnitude < 0.01f)
                        outward = -Mathf.Sign(rim.position.z) * Vector3.forward;
                    outward.Normalize();
                    position.x = opening.x + outward.x * 0.45f;
                    position.z = opening.z + outward.z * 0.45f;
                }
                ball.transform.position = position;
            }
            else if (ball != null && !ballFree)
            {
                ball.transform.position = opening + Vector3.up * 0.31f;
                if (hitbox != null) hitbox.isTrigger = wasTrigger;
                body.isKinematic = false;
                body.useGravity = true;
                body.linearVelocity = Vector3.down * 1.7f;
                guidedBall = null;
                ballFree = true;
            }
            yield return null;
        }
        if (ball != null && body.isKinematic)
        {
            if (hitbox != null) hitbox.isTrigger = wasTrigger;
            body.isKinematic = false;
            body.useGravity = true;
        }
        guidedBall = null;
        RestoreViewHeight();
        PlayLanding(height);
        RestoreComputerControl();
        activeAimRim = null;
        finishingShot = false;
    }

    private IEnumerator AssistFloater(Holdable ball, Transform rim)
    {
        yield return null;
        if (ball == null || rim == null || ball.moving)
        {
            finishingShot = false;
            activeAimRim = null;
            activeFloaterAim = false;
            yield break;
        }
        Rigidbody body = ball.GetComponent<Rigidbody>();
        Collider hitbox = ball.GetComponent<Collider>();
        if (body == null)
        {
            finishingShot = false;
            activeAimRim = null;
            activeFloaterAim = false;
            yield break;
        }
        bool wasTrigger = hitbox != null && hitbox.isTrigger;
        body.linearVelocity = Vector3.zero;
        body.isKinematic = true;
        if (hitbox != null) hitbox.isTrigger = true;
        guidedBall = ball;
        guidedBallWasTrigger = wasTrigger;
        StartViewLift(0.18f, 0.18f, 0.16f, 0.32f);
        yield return FinishBallAtRim(ball, rim, body, hitbox, wasTrigger,
            0.53f, 0.55f, 2.1f);
        guidedBall = null;
        finishingShot = false;
    }

    private IEnumerator FinishBallAtRim(Holdable ball, Transform rim,
        Rigidbody body, Collider hitbox, bool wasTrigger,
        float duration, float arc, float downSpeed)
    {
        if (ball == null || rim == null) yield break;
        Vector3 opening = HoopOpening(rim);
        Vector3 from = ball.transform.position;
        Vector3 outward = from - opening;
        outward.y = 0f;
        if (outward.sqrMagnitude < 0.01f)
            outward = -Mathf.Sign(rim.position.z) * Vector3.forward;
        outward.Normalize();
        // Leave the space directly below the hoop before rising. Then approach
        // the opening entirely above rim height; only the final drop crosses it.
        Vector3 safeStart = from;
        if (PlanarDistance(from, opening) < 0.48f && from.y < opening.y + 0.38f)
        {
            safeStart.x = opening.x + outward.x * 0.48f;
            safeStart.z = opening.z + outward.z * 0.48f;
        }
        float sideDistance = Mathf.Max(0.52f, PlanarDistance(safeStart, opening));
        Vector3 controlRise = opening + outward * sideDistance +
            Vector3.up * (0.50f + arc);
        Vector3 controlApex = opening + outward * 0.16f +
            Vector3.up * (0.70f + arc);
        Vector3 aboveCenter = opening + Vector3.up * 0.36f;
        float elapsed = 0f;
        while (elapsed < duration && ball != null)
        {
            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            if (progress < 0.10f && safeStart != from)
                ball.transform.position = Vector3.Lerp(from, safeStart,
                    Mathf.SmoothStep(0f, 1f, progress / 0.10f));
            else
            {
                float t = safeStart != from
                    ? Mathf.Clamp01((progress - 0.10f) / 0.90f) : progress;
                float u = 1f - t;
                ball.transform.position = u * u * u * safeStart +
                    3f * u * u * t * controlRise +
                    3f * u * t * t * controlApex +
                    t * t * t * aboveCenter;
            }
            yield return null;
        }
        if (ball == null) yield break;
        ball.transform.position = aboveCenter;
        if (hitbox != null) hitbox.isTrigger = wasTrigger;
        body.isKinematic = false;
        body.useGravity = true;
        body.linearVelocity = Vector3.down * downSpeed;
    }

    private Vector3 HoopOpening(Transform rim)
    {
        Vector3 opening = rim.position;
        opening.y += 0.45f;
        opening.z -= Mathf.Sign(rim.position.z) * 0.29f;
        return opening;
    }

    private Transform NearestRim(Vector3 position)
    {
        if (northRim == null) return southRim;
        if (southRim == null) return northRim;
        return PlanarDistance(position, northRim.position) < PlanarDistance(position, southRim.position)
            ? northRim : southRim;
    }

    private bool IsInFinishHalfCircle(Vector3 position, Transform rim)
    {
        return IsValidPosition(position, rim) &&
            PlanarDistance(position, HoopOpening(rim)) <= finishRadius &&
            Mathf.Sign(rim.position.z) *
                (position.z - HoopOpening(rim).z) <= 0f;
    }

    private bool IsInPaint(Vector3 position, Transform rim)
    {
        float inward = -Mathf.Sign(rim.position.z) *
            (position.z - HoopOpening(rim).z);
        return Mathf.Abs(position.x) <= 2.44f &&
            inward >= 0f && inward <= finishRadius;
    }

    private bool IsOutsideThreePointLine(Vector3 position, Transform rim)
    {
        // Match the three-point arc and straight corner lines drawn on the court floor.
        float side = Mathf.Sign(rim.position.z);
        float arcCentreZ = side * 12.423f;
        float arcDistance = Vector2.Distance(
            new Vector2(position.x, position.z), new Vector2(0f, arcCentreZ));
        const float cornerX = 6.25f;
        float joinZ = 12.423f - Mathf.Sqrt(
            threePointRange * threePointRange - cornerX * cornerX);
        float inward = side * (HoopOpening(rim).z - position.z);
        float cornerDepth = Mathf.Abs(HoopOpening(rim).z) - joinZ;
        return arcDistance >= threePointRange ||
            (Mathf.Abs(position.x) >= cornerX && inward >= 0f &&
             inward <= cornerDepth);
    }

    private static bool IsValidPosition(Vector3 position, Transform rim)
    {
        if (Mathf.Abs(position.x) > 7.62f || Mathf.Abs(position.z) > 14.325f)
            return false;
        // Reject the space behind the actual hoop opening.
        float openingZ = rim.position.z - Mathf.Sign(rim.position.z) * 0.29f;
        return Mathf.Sign(rim.position.z) * (position.z - openingZ) <= 0.05f;
    }

    private static float PlanarDistance(Vector3 a, Vector3 b)
    {
        return Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
    }

    private Vector3 ViewPosition()
    {
        if (Camera.main != null) return Camera.main.transform.position;
        GameObject player = GameObject.FindWithTag("Player");
        return player != null ? player.transform.position : Vector3.zero;
    }

    private void UpdateZone()
    {
        if (zoneText == null) return;
        Vector3 position = ViewPosition();
        Transform rim = NearestRim(position);
        if (rim == null) return;
        float distance = PlanarDistance(position, HoopOpening(rim));
        string normal = "SHOT  |  SUGGESTED CHARGE " + SuggestedCharge(distance) + "%";
        if (position.z < -14.325f &&
            (guideStage == GuideStage.Choice || guideStage == GuideStage.Door ||
             guideStage == GuideStage.CentreBall))
        {
            zoneText.text = "WELCOME TO THE COURT\nFOLLOW THE ENTRY GUIDE";
            zoneText.color = new Color(0.51f, 0.95f, 0.86f);
            return;
        }
        if (!IsValidPosition(position, rim))
        {
            zoneText.text = "BEHIND BOARD / OUT OF COURT\nSHOT NOT RECOMMENDED";
            zoneText.color = new Color(1f, 0.48f, 0.45f);
        }
        else if (IsVeryClose(position, rim))
        {
            zoneText.text = distance <= 1.10f
                ? "AT RIM / HIGHER\nFLOATER  |  STANDING DUNK  |  NO CHARGE"
                : "CLOSE / HIGHER\nFLOATER  |  NO CHARGE";
            zoneText.color = new Color(0.51f, 0.95f, 0.66f);
        }
        else if (IsInFinishHalfCircle(position, rim) && IsApproachingHoop())
        {
            zoneText.text = "RUNNING INSIDE FT ARC / HIGHER\n3-STEP LAYUP  |  3-STEP DUNK  |  NO CHARGE";
            zoneText.color = new Color(0.51f, 0.95f, 0.66f);
        }
        else if (IsInPaint(position, rim) || IsInFinishHalfCircle(position, rim))
        {
            zoneText.text = "INSIDE FT ARC / HIGHER\n" + normal +
                "  |  RUN IN: LAYUP / DUNK";
            zoneText.color = new Color(0.51f, 0.95f, 0.66f);
        }
        else if (!IsOutsideThreePointLine(position, rim))
        {
            zoneText.text = "MID-RANGE / MEDIUM\n" + normal;
            zoneText.color = new Color(1f, 0.84f, 0.48f);
        }
        else if (distance <= deepThreeRange)
        {
            zoneText.text = "THREE-POINT / LOWER\n" + normal;
            zoneText.color = new Color(1f, 0.58f, 0.46f);
        }
        else
        {
            zoneText.text = "DEEP THREE / VERY LOW\nSHOT  |  CHARGE NEAR MAXIMUM";
            zoneText.color = new Color(1f, 0.42f, 0.4f);
        }
    }
}
