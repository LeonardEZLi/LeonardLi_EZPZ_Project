using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class BasketballModeCoach
{
    private GameObject shotMeterRoot;
    private readonly Image[] shotMeterSegments = new Image[5];
    private RectTransform shotMeterNeedle;
    private TextMeshProUGUI shotMeterText;
    private readonly Color[] shotMeterColors = {
        new Color(0.79f, 0.20f, 0.18f),
        new Color(0.98f, 0.72f, 0.22f),
        new Color(0.18f, 0.86f, 0.51f),
        new Color(0.98f, 0.72f, 0.22f),
        new Color(0.79f, 0.20f, 0.18f)
    };

    private float GreenCenter(float distance)
    {
        return Mathf.Lerp(0.34f, 0.86f,
            Mathf.InverseLerp(1.8f, deepThreeRange, distance));
    }

    private float GreenWidth(float distance)
    {
        return distance >= deepThreeRange ? 0f :
            Mathf.Lerp(0.21f, 0.055f,
                Mathf.InverseLerp(1.8f, deepThreeRange, distance));
    }

    private float YellowWidth(float distance)
    {
        return Mathf.Lerp(0.20f, 0.035f,
            Mathf.InverseLerp(1.8f, deepThreeRange + 1.5f, distance));
    }

    private void CreateShotMeter()
    {
        Canvas canvas = tutorialText != null ? tutorialText.GetComponentInParent<Canvas>() : null;
        if (canvas == null) return;
        shotMeterRoot = NewImage("Shot power meter", canvas.transform,
            new Color(0.025f, 0.075f, 0.10f, 0.72f));
        Center((RectTransform)shotMeterRoot.transform, 44f, 416f, 370f, 0f);
        RectTransform track = (RectTransform)NewImage("Power track",
            shotMeterRoot.transform, new Color(0.88f, 0.92f, 0.92f)).transform;
        Center(track, 14f, 366f, 0f, -5f);
        for (int i = 0; i < shotMeterSegments.Length; i++)
        {
            shotMeterSegments[i] = NewImage("Power zone " + i, track,
                shotMeterColors[i]).GetComponent<Image>();
            RectTransform segment = (RectTransform)shotMeterSegments[i].transform;
            segment.anchorMin = Vector2.zero;
            segment.anchorMax = new Vector2(1f, 0f);
            segment.offsetMin = Vector2.zero;
            segment.offsetMax = Vector2.zero;
        }
        shotMeterNeedle = (RectTransform)NewImage("Current power", track,
            Color.white).transform;
        shotMeterNeedle.anchorMin = shotMeterNeedle.anchorMax = new Vector2(0.5f, 0f);
        shotMeterNeedle.sizeDelta = new Vector2(24f, 3f);
        shotMeterText = NewText("Power readout", shotMeterRoot.transform,
            tutorialText.font, 13f, Color.white, 0f, 194f, 60f, 20f,
            TextAlignmentOptions.Center, FontStyles.Bold);
        shotMeterRoot.SetActive(false);
    }

    private float MeterPower(RaycastInteractor interactor, Holdable ball)
    {
        return interactor == null || ball == null ? 0f :
            Mathf.Clamp01(interactor.primaryHoldTime /
                Mathf.Max(0.1f, ball.maxThrowHoldTime));
    }

    private void UpdateShotMeter(RaycastInteractor interactor, Holdable ball,
        Transform rim, bool visible)
    {
        if (shotMeterRoot == null) return;
        shotMeterRoot.SetActive(visible && interactor != null && ball != null &&
            interactor.throwFlag && !interactor.primaryLiftFlag &&
            rim != null && (guidePhase == GuidePhase.Active ||
                            guidePhase == GuidePhase.Finished));
        if (!shotMeterRoot.activeSelf) return;
        float distance = PlanarDistance(ViewPosition(), HoopOpening(rim));
        float center = GreenCenter(distance);
        float green = GreenWidth(distance);
        float yellow = YellowWidth(distance);
        float[] edges = {
            0f,
            Mathf.Clamp01(center - green * 0.5f - yellow),
            Mathf.Clamp01(center - green * 0.5f),
            Mathf.Clamp01(center + green * 0.5f),
            Mathf.Clamp01(center + green * 0.5f + yellow),
            1f
        };
        for (int i = 0; i < shotMeterSegments.Length; i++)
        {
            RectTransform rect = (RectTransform)shotMeterSegments[i].transform;
            rect.anchorMin = new Vector2(0f, edges[i]);
            rect.anchorMax = new Vector2(1f, edges[i + 1]);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            shotMeterSegments[i].enabled = edges[i + 1] > edges[i];
        }
        float power = MeterPower(interactor, ball);
        shotMeterNeedle.anchorMin = shotMeterNeedle.anchorMax =
            new Vector2(0.5f, power);
        shotMeterNeedle.anchoredPosition = Vector2.zero;
        shotMeterText.text = Mathf.RoundToInt(power * 100f) + "%";
    }

    private Transform VRAimTransform(RaycastInteractor shootingHand)
    {
        if (mode != ControlMode.VR || shootingHand == null) return null;
        Transform shootingRay = shootingHand.rayPointer != null
            ? shootingHand.rayPointer : shootingHand.transform;
        Transform aimRay = null;
        float nearestHandDistance = float.PositiveInfinity;
        foreach (RaycastInteractor candidate in shotInteractors)
        {
            if (candidate == null || candidate == shootingHand ||
                candidate.holdableSubject != null) continue;
            Transform candidateRay = candidate.rayPointer != null
                ? candidate.rayPointer : candidate.transform;
            float handDistance = Vector3.Distance(shootingRay.position,
                candidateRay.position);
            if (handDistance >= nearestHandDistance) continue;
            nearestHandDistance = handDistance;
            aimRay = candidateRay;
        }
        return aimRay;
    }

    private bool TryMeterShot(Holdable ball, float power, Vector3 aim)
    {
        if (ball == null || ball.myRayManipulator == null) return false;
        Vector3 view = ViewPosition();
        Transform rim = NearestRim(view);
        if (rim == null || IsVeryClose(view, rim) ||
            (IsInFinishHalfCircle(view, rim) && IsApproachingHoop()))
            return false;
        RaycastInteractor interactor = ball.myRayManipulator;
        Transform sight = mode == ControlMode.Computer && Camera.main != null
            ? Camera.main.transform : VRAimTransform(interactor);
        if (sight == null)
            sight = interactor.rayPointer != null ? interactor.rayPointer : interactor.transform;
        Vector3 sightRight = sight.right;
        Vector3 sightUp = sight.up;
        if (activeDribbleBall == ball || vrDribbleBall == ball) StopDribble();
        Vector3 release = ball.transform.position;
        DropVRBall(interactor, ball);
        if (ball == null) return true;
        if (mode == ControlMode.VR) ball.transform.position = release;
        Rigidbody body = ball.GetComponent<Rigidbody>();
        if (body == null) return true;
        release = ball.transform.position;
        Vector3 target = HoopOpening(rim);
        float distance = PlanarDistance(view, target);
        float center = GreenCenter(distance);
        float delta = Mathf.Abs(power - center);
        float greenHalf = GreenWidth(distance) * 0.5f;
        float yellow = YellowWidth(distance);
        Vector3 aimOrigin = mode == ControlMode.Computer && Camera.main != null
            ? Camera.main.transform.position : release;
        Vector3 referenceAim = target - Vector3.up * 0.45f - aimOrigin;
        Vector3 shotAim = aim.sqrMagnitude > 0.01f
            ? aim.normalized : referenceAim.normalized;
        float angle = Vector3.Angle(shotAim, referenceAim);
        float tolerance = Mathf.Clamp(
            Mathf.Atan2(0.48f, Mathf.Max(0.5f, referenceAim.magnitude)) *
            Mathf.Rad2Deg, 2.5f, 8f);
        float difficulty = Mathf.InverseLerp(1.8f, deepThreeRange + 1.5f, distance);
        float chance = delta <= greenHalf && greenHalf > 0f ? 1f :
            delta <= greenHalf + yellow ? Mathf.Lerp(0.68f, 0.34f, difficulty) :
            Mathf.Lerp(0.15f, 0.035f, difficulty);
        if (angle > tolerance) chance = 0f;
        if (!IsValidPosition(view, rim)) chance = 0f;
        SetShotFeedbackReason(view, rim, shotAim, referenceAim,
            sightRight, sightUp, tolerance, power, center, greenHalf, yellow);
        bool made = chance > 0f && Random.value < chance;
        if (made)
        {
            StartCoroutine(GuideNormalMake(ball, target,
                Mathf.Clamp(0.75f + distance * 0.065f, 0.85f, 1.45f)));
            return true;
        }
        float flight = Mathf.Clamp(0.75f + distance * 0.065f, 0.85f, 1.45f);
        Vector3 idealVelocity = (target + Vector3.up * 0.36f - release) / flight -
            Physics.gravity * (0.5f * flight);
        if (angle <= tolerance)
        {
            float powerError = power - center;
            float verticalMiss = Mathf.Sign(powerError) *
                Mathf.Max(0.75f, Mathf.Abs(powerError) * 5f);
            body.linearVelocity = idealVelocity + Vector3.up * verticalMiss;
            return true;
        }
        float speedScale = delta <= greenHalf ? 1f :
            Mathf.Clamp(1f + (power - center) * 0.5f, 0.7f, 1.3f);
        Vector3 horizontal = Vector3.ProjectOnPlane(shotAim, Vector3.up);
        if (horizontal.sqrMagnitude < 0.001f)
            horizontal = Vector3.ProjectOnPlane(referenceAim, Vector3.up);
        float pitchOffset = Vector3.SignedAngle(referenceAim, shotAim,
            Vector3.Cross(referenceAim, Vector3.up).normalized);
        float vertical = idealVelocity.y + Mathf.Clamp(pitchOffset, -35f, 35f) * 0.075f;
        Vector3 directionVelocity = horizontal.normalized *
            Vector3.ProjectOnPlane(idealVelocity, Vector3.up).magnitude +
            Vector3.up * vertical;
        body.linearVelocity = directionVelocity.normalized *
            idealVelocity.magnitude * speedScale;
        return true;
    }

    private IEnumerator GuideNormalMake(Holdable ball, Vector3 opening,
        float flight)
    {
        Rigidbody body = ball.GetComponent<Rigidbody>();
        Collider hitbox = ball.GetComponent<Collider>();
        if (body == null) yield break;
        bool wasTrigger = hitbox != null && hitbox.isTrigger;
        Vector3 start = ball.transform.position;
        Vector3 top = opening + Vector3.up * 0.36f;
        Vector3 velocity = (top - start) / flight -
            Physics.gravity * (0.5f * flight);
        body.linearVelocity = Vector3.zero;
        body.isKinematic = true;
        body.useGravity = false;
        if (hitbox != null) hitbox.isTrigger = true;
        float elapsed = 0f;
        while (elapsed < flight && ball != null)
        {
            elapsed = Mathf.Min(flight, elapsed + Time.deltaTime);
            ball.transform.position = start + velocity * elapsed +
                0.5f * Physics.gravity * elapsed * elapsed;
            yield return null;
        }
        if (ball == null) yield break;
        ball.transform.position = top;
        body.isKinematic = false;
        body.useGravity = true;
        body.linearVelocity = Vector3.down * 2.2f;
        while (ball != null && ball.transform.position.y > opening.y - 0.65f)
            yield return null;
        if (ball != null && hitbox != null) hitbox.isTrigger = wasTrigger;
    }
}
