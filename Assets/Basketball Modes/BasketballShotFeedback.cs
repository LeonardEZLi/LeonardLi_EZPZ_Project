using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public sealed partial class BasketballModeCoach
{
    private GameObject shotFeedbackPanel;
    private TextMeshProUGUI shotFeedbackMessage;
    private readonly Dictionary<InteractableTrigger, UnityAction> shotFeedbackSensors =
        new Dictionary<InteractableTrigger, UnityAction>();
    private readonly List<BasketballBallAudio> shotFeedbackAudio =
        new List<BasketballBallAudio>();
    private Holdable feedbackBall;
    private Transform feedbackRim;
    private string feedbackAimReason;
    private string feedbackPowerReason;
    private Color feedbackAimColor;
    private Color feedbackPowerColor;
    private float feedbackShotTime;
    private float feedbackMadeAtShot;
    private float feedbackHideTime;
    private int feedbackShotId;
    private bool feedbackScored;
    private bool feedbackMissDisplayed;
    private bool feedbackClearlyOff;
    private bool feedbackHitSurface;

    private float feedbackResultDelay = 1.2f;

    private static readonly Color FeedbackGreen = new Color(0.42f, 0.95f, 0.56f);
    private static readonly Color FeedbackYellow = new Color(1f, 0.82f, 0.30f);
    private static readonly Color FeedbackRed = new Color(1f, 0.43f, 0.39f);

    private void InitializeShotFeedback()
    {
        Canvas canvas = tutorialText != null ? tutorialText.GetComponentInParent<Canvas>() : null;
        if (canvas == null) return;
        shotFeedbackPanel = NewImage("Shot feedback", canvas.transform,
            new Color(0.025f, 0.075f, 0.105f, 0.94f));
        shotFeedbackPanel.GetComponent<Image>().raycastTarget = false;
        RectTransform frame = (RectTransform)shotFeedbackPanel.transform;
        frame.anchorMin = frame.anchorMax = frame.pivot = Vector2.one;
        frame.anchoredPosition = new Vector2(-24f, -22f);
        frame.sizeDelta = new Vector2(500f, 190f);
        NewText("Shot feedback title", frame, tutorialText.font, 15f,
            new Color(0.78f, 0.88f, 0.91f), 0f, 72f, 460f, 28f,
            TextAlignmentOptions.MidlineLeft, FontStyles.Bold).text = "SHOT FEEDBACK";
        shotFeedbackMessage = NewText("Shot feedback message", frame,
            tutorialText.font, 21f, Color.white, 0f, -22f, 460f, 132f,
            TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        shotFeedbackMessage.lineSpacing = 9f;
        shotFeedbackPanel.SetActive(false);
        foreach (InteractableTrigger sensor in
                 FindObjectsByType<InteractableTrigger>(FindObjectsInactive.Include))
        {
            if (!sensor.name.StartsWith("North Goal ") &&
                !sensor.name.StartsWith("South Goal ")) continue;
            InteractableTrigger captured = sensor;
            UnityAction listener = () => OnShotFeedbackGoal(captured);
            sensor.onTriggerEnter.AddListener(listener);
            shotFeedbackSensors.Add(sensor, listener);
        }
        foreach (Holdable ball in releaseListeners.Keys)
        {
            if (ball == null) continue;
            BasketballBallAudio audio = ball.GetComponent<BasketballBallAudio>();
            if (audio == null) continue;
            audio.ShotSurfaceContact += OnShotSurfaceContact;
            shotFeedbackAudio.Add(audio);
        }
    }

    private void RegisterShotFeedback(Holdable ball)
    {
        feedbackBall = ball;
        feedbackRim = NearestRim(ViewPosition());
        feedbackShotTime = Time.time;
        float shotDistance = feedbackRim != null
            ? PlanarDistance(ViewPosition(), HoopOpening(feedbackRim)) : 0f;
        float expectedFlight = Mathf.Clamp(0.75f + shotDistance * 0.065f,
            0.85f, 1.45f);
        feedbackResultDelay = expectedFlight + 0.3f;
        feedbackMadeAtShot = totalMade != null ? totalMade.value : 0f;
        feedbackShotId++;
        feedbackScored = false;
        feedbackMissDisplayed = false;
        feedbackClearlyOff = false;
        feedbackHitSurface = false;
        feedbackAimReason = null;
        feedbackPowerReason = null;
        if (shotFeedbackPanel != null) shotFeedbackPanel.SetActive(false);
        StartCoroutine(ShowShotMissAfterFlight(feedbackShotId));
    }

    private void SetShotFeedbackReason(Vector3 view, Transform rim,
        Vector3 shotAim, Vector3 referenceAim, Vector3 sightRight,
        Vector3 sightUp, float tolerance,
        float power, float center, float greenHalf, float yellow)
    {
        if (feedbackBall == null || feedbackScored) return;
        float distance = PlanarDistance(view, HoopOpening(rim));
        if (!IsValidPosition(view, rim) || distance >= deepThreeRange)
        {
            feedbackAimReason = "Poor shooting position.";
            feedbackAimColor = FeedbackRed;
            feedbackClearlyOff = !IsValidPosition(view, rim);
        }
        else
        {
            float angle = Vector3.Angle(shotAim, referenceAim);
            if (angle >= 100f)
            {
                feedbackAimReason = "Wrong shooting direction.";
                feedbackAimColor = FeedbackRed;
                feedbackClearlyOff = true;
            }
            else if (angle > 25f)
            {
                feedbackAimReason = "Shooting angle is unsuitable.";
                feedbackAimColor = FeedbackRed;
                feedbackClearlyOff = true;
            }
            else if (angle > tolerance)
            {
                Vector3 difference = shotAim.normalized - referenceAim.normalized;
                float side = Vector3.Dot(difference, sightRight);
                float height = Vector3.Dot(difference, sightUp);
                string direction = Mathf.Abs(side) > Mathf.Abs(height)
                    ? (side > 0f ? "right" : "left")
                    : (height > 0f ? "high" : "low");
                bool far = angle > tolerance * 2f;
                feedbackAimReason = far ? "Aim much too " + direction + "." :
                    "Aim slightly " + direction + ".";
                feedbackAimColor = far ? FeedbackRed : FeedbackYellow;
                feedbackClearlyOff = far;
            }
        }
        float differencePower = power - center;
        if (Mathf.Abs(differencePower) > greenHalf)
        {
            bool far = Mathf.Abs(differencePower) > greenHalf + yellow;
            feedbackPowerReason = (far ? "Power much too " : "Power slightly too ") +
                (differencePower > 0f ? "high." : "low.");
            feedbackPowerColor = far ? FeedbackRed : FeedbackYellow;
        }
    }

    private void OnShotSurfaceContact(Holdable ball, Collider surface)
    {
        if (ball != feedbackBall || feedbackScored || feedbackMissDisplayed ||
            Time.time - feedbackShotTime > 4.5f) return;
        feedbackHitSurface = true;
        if (Time.time - feedbackShotTime >= feedbackResultDelay)
            ShowShotMiss("The ball hit the rim or backboard.");
    }

    private void OnShotFeedbackGoal(InteractableTrigger sensor)
    {
        if (feedbackBall == null || feedbackScored || sensor.subject == null ||
            Time.time - feedbackShotTime > 4.5f) return;
        Holdable scored = sensor.subject.GetComponentInParent<Holdable>();
        Rigidbody body = scored != null ? scored.GetComponent<Rigidbody>() : null;
        if (scored != feedbackBall || body == null ||
            body.linearVelocity.y >= -0.05f ||
            (totalMade != null && totalMade.value <= feedbackMadeAtShot)) return;
        feedbackScored = true;
        PulseAllVR(0.78f, 0.10f);
        ShowShotFeedback("Great shot! You made this basket.", FeedbackGreen);
    }

    private IEnumerator ShowShotMissAfterFlight(int shotId)
    {
        yield return new WaitForSeconds(feedbackResultDelay);
        while (shotId == feedbackShotId && !feedbackScored &&
               (finishingShot || finishingDunk) &&
               Time.time - feedbackShotTime < 5f)
            yield return null;
        if (shotId == feedbackShotId && !feedbackScored && !feedbackMissDisplayed)
            ShowShotMiss("The shot missed. Try again.");
    }

    private void ShowShotMiss(string fallback)
    {
        if (feedbackMissDisplayed || feedbackScored ||
            Time.time - feedbackShotTime < feedbackResultDelay) return;
        feedbackMissDisplayed = true;
        string message = feedbackAimReason != null
            ? ColorLine(feedbackAimReason, feedbackAimColor) : "";
        if (feedbackPowerReason != null)
            message += (message.Length > 0 ? "\n" : "") +
                ColorLine(feedbackPowerReason, feedbackPowerColor);
        if (message.Length == 0) message = ColorLine(fallback, FeedbackYellow);
        if (ShouldSuggestTrainerRequest)
            message += "\n" + GetTrainerRequestHint();
        ShowShotFeedback(message, Color.white);
    }

    private static string ColorLine(string line, Color color)
    {
        return "<color=#" + ColorUtility.ToHtmlStringRGB(color) + ">" +
            line + "</color>";
    }

    private void ShowShotFeedback(string message, Color color)
    {
        if (shotFeedbackPanel == null || shotFeedbackMessage == null) return;
        shotFeedbackMessage.text = message;
        shotFeedbackMessage.color = color;
        shotFeedbackPanel.SetActive(true);
        feedbackHideTime = Time.time + 3.4f;
    }

    private void UpdateShotFeedback()
    {
        bool resultDelayPassed = Time.time - feedbackShotTime >= feedbackResultDelay;
        if (resultDelayPassed && feedbackHitSurface && !feedbackScored &&
            !feedbackMissDisplayed)
            ShowShotMiss("The ball hit the rim or backboard.");
        if (resultDelayPassed && feedbackClearlyOff && !feedbackScored &&
            !feedbackMissDisplayed)
            ShowShotMiss("The shot missed. Try again.");
        if (feedbackBall != null && feedbackRim != null &&
            !feedbackScored && !feedbackMissDisplayed &&
            resultDelayPassed &&
            !finishingShot && !finishingDunk && !feedbackBall.moving)
        {
            Rigidbody body = feedbackBall.GetComponent<Rigidbody>();
            if (body != null && !body.isKinematic)
            {
                Vector3 target = HoopOpening(feedbackRim);
                Vector3 toward = Vector3.ProjectOnPlane(
                    target - feedbackBall.transform.position, Vector3.up);
                Vector3 travel = Vector3.ProjectOnPlane(body.linearVelocity,
                    Vector3.up);
                bool passingBasket = toward.magnitude > 0.8f &&
                    Vector3.Dot(toward, travel) < -0.5f;
                bool fallingShort = feedbackBall.transform.position.y <
                    target.y - 0.35f && body.linearVelocity.y < -0.2f &&
                    toward.magnitude > 0.5f;
                if (passingBasket || fallingShort)
                    ShowShotMiss("The shot missed. Try again.");
            }
        }
        if (shotFeedbackPanel != null && shotFeedbackPanel.activeSelf &&
            Time.time >= feedbackHideTime)
            shotFeedbackPanel.SetActive(false);
    }

    private void CleanupShotFeedback()
    {
        foreach (BasketballBallAudio audio in shotFeedbackAudio)
            if (audio != null) audio.ShotSurfaceContact -= OnShotSurfaceContact;
        shotFeedbackAudio.Clear();
        foreach (KeyValuePair<InteractableTrigger, UnityAction> pair in shotFeedbackSensors)
            if (pair.Key != null) pair.Key.onTriggerEnter.RemoveListener(pair.Value);
        shotFeedbackSensors.Clear();
        if (shotFeedbackPanel != null) Destroy(shotFeedbackPanel);
    }
}
