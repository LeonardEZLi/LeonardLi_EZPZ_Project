using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using InputDevice = UnityEngine.XR.InputDevice;
using CommonUsages = UnityEngine.XR.CommonUsages;

public sealed class CourtBallAssistant : MonoBehaviour
{
    private const float PickupReach = 0.62f;
    private const float LooseBallBoundaryMargin = 2f;
    private enum State { Waiting, Chasing, Bending, Returning, Holding, Passing }

    private static readonly HashSet<Holdable> claimedBalls = new HashSet<Holdable>();
    private static readonly List<InputDevice> requestDevices = new List<InputDevice>();
    private static int requestInputFrame = -1;
    private static bool requestInputWasPressed;
    private static bool requestInputTriggered;
    private static bool requestInputConsumed;
    private readonly List<Collider> ballColliders = new List<Collider>();
    private readonly List<Material> runtimeMaterials = new List<Material>();
    private Holdable carriedBall;
    private Holdable targetBall;
    private Rigidbody carriedBody;
    private Transform ballAnchor;
    private Animation runAnimation;
    private CharacterController movementCollider;
    private Transform leftShoulder;
    private Transform rightShoulder;
    private Transform leftElbow;
    private Transform rightElbow;
    private Transform leftWrist;
    private Transform rightWrist;
    private Transform leftPalm;
    private Transform rightPalm;
    private Transform leftKnee;
    private Transform rightKnee;
    private Transform spine;
    private Transform[] poseTransforms;
    private Vector3[] restLocalPositions;
    private Quaternion[] restLocalRotations;
    private Quaternion leftShoulderRest;
    private Quaternion rightShoulderRest;
    private Quaternion leftElbowRest;
    private Quaternion rightElbowRest;
    private Quaternion leftPalmRest;
    private Quaternion rightPalmRest;
    private Quaternion leftKneeRest;
    private Quaternion rightKneeRest;
    private Quaternion spineRest;
    private Vector3 homePosition;
    private Vector3 halfDirection;
    private Vector3 returnPosition;
    private Vector3 pickPosition;
    private Color teamColor;
    private float floorY;
    private float stateTimer;
    private Transform passTarget;
    private bool pendingPassRequest;
    private float nextBallScanTime;
    private Shader colorMaskShader;
    private State state;

    public void Initialize(Color jersey, float courtFloor, Shader compatibleColorMaskShader,
        Vector3 home, Vector3 halfAxis, Vector3 side, Vector3 courtCenter,
        float halfLength, float halfWidth)
    {
        floorY = courtFloor;
        homePosition = home;
        halfDirection = halfAxis.normalized;
        teamColor = jersey;
        colorMaskShader = compatibleColorMaskShader;
        transform.position = homePosition;
        runAnimation = GetComponent<Animation>();
        if (runAnimation != null)
        {
            runAnimation.Stop();
            runAnimation.playAutomatically = false;
            runAnimation.enabled = false;
            if (runAnimation.clip != null)
            {
                AnimationState animationState = runAnimation[runAnimation.clip.name];
                animationState.speed = 1f;
                animationState.wrapMode = WrapMode.Loop;
                foreach (Transform child in transform)
                    animationState.AddMixingTransform(child, true);
                runAnimation.cullingType = AnimationCullingType.AlwaysAnimate;
            }
        }
        FitCharacterToCourt();
        ConfigureMovementCollider();
        ConvertMaterials();
        CacheRig();
        returnPosition = homePosition;
        returnPosition.y = floorY;
        FaceCourt();

        GameObject anchor = new GameObject("Ball hand anchor");
        ballAnchor = anchor.transform;
        ballAnchor.SetParent(transform, false);
        Vector3 worldBallOffset = transform.rotation * new Vector3(0f, 1.22f, 0.24f);
        ballAnchor.localPosition = transform.InverseTransformPoint(
            transform.position + worldBallOffset);
        ballAnchor.localRotation = Quaternion.identity;
        ApplyCarryPose();
        transform.position = returnPosition;
        carriedBall = FindBallForHalf(courtCenter, halfLength, halfWidth);
        if (carriedBall != null)
        {
            claimedBalls.Add(carriedBall);
            AttachBall();
            state = State.Holding;
            ApplyCarryPose();
        }
        else state = State.Waiting;
    }

    private void ConvertMaterials()
    {
        Shader fallbackShader = Shader.Find("Universal Render Pipeline/Lit");
        if (fallbackShader == null)
            fallbackShader = Shader.Find("Universal Render Pipeline/Simple Lit");
        foreach (Renderer childRenderer in GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = childRenderer.sharedMaterials;
            bool replaced = false;
            for (int i = 0; i < materials.Length; i++)
            {
                Material source = materials[i];
                if (source == null || source.shader == null) continue;
                if (source.shader.name.StartsWith("Universal Render Pipeline/") &&
                    source.shader == fallbackShader) continue;
                bool maskMaterial = source.HasProperty("_ColorMaskTex") &&
                    source.HasProperty("_RedColor") && colorMaskShader != null;
                Shader targetShader = maskMaterial ? colorMaskShader : fallbackShader;
                if (targetShader == null) continue;

                Material compatible = new Material(source) { shader = targetShader };
                Texture mainTexture = source.HasProperty("_MainTex")
                    ? source.GetTexture("_MainTex") : null;
                Color baseColor = source.HasProperty("_Color")
                    ? source.GetColor("_Color") : Color.white;
                if (mainTexture != null)
                {
                    compatible.SetTexture("_BaseMap", mainTexture);
                    compatible.SetTextureScale("_BaseMap", source.GetTextureScale("_MainTex"));
                    compatible.SetTextureOffset("_BaseMap", source.GetTextureOffset("_MainTex"));
                }
                if (maskMaterial)
                {
                    Texture mask = source.GetTexture("_ColorMaskTex");
                    if (mask != null) compatible.SetTexture("_ColorMaskTex", mask);
                    compatible.SetTextureScale("_ColorMaskTex",
                        source.GetTextureScale("_ColorMaskTex"));
                    compatible.SetTextureOffset("_ColorMaskTex",
                        source.GetTextureOffset("_ColorMaskTex"));
                    Texture normal = source.HasProperty("_Bump") ? source.GetTexture("_Bump") : null;
                    if (normal != null && compatible.HasProperty("_BumpMap"))
                    {
                        compatible.SetTexture("_BumpMap", normal);
                        compatible.SetTextureScale("_BumpMap", source.GetTextureScale("_Bump"));
                        compatible.SetTextureOffset("_BumpMap", source.GetTextureOffset("_Bump"));
                        compatible.EnableKeyword("_NORMALMAP");
                    }
                    compatible.SetColor("_BaseColor", Color.white);
                    Color red = source.GetColor("_RedColor");
                    Color green = source.GetColor("_GreenColor");
                    Color blue = source.HasProperty("_BlueColor")
                        ? source.GetColor("_BlueColor") : Color.black;
                    string childName = childRenderer.transform.name.ToLowerInvariant();
                    if (childName == "shirt")
                    {
                        red = teamColor;
                        green = Color.Lerp(teamColor, Color.white, 0.22f);
                    }
                    compatible.SetColor("_RedColor", red);
                    compatible.SetColor("_GreenColor", green);
                    compatible.SetColor("_BlueColor", blue);
                }
                else compatible.SetColor("_BaseColor", baseColor);

                SetFloatIfPresent(compatible, "_Surface", 0f);
                SetFloatIfPresent(compatible, "_AlphaClip", 0f);
                SetFloatIfPresent(compatible, "_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                SetFloatIfPresent(compatible, "_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
                SetFloatIfPresent(compatible, "_ZWrite", 1f);
                SetFloatIfPresent(compatible, "_Cull", (float)UnityEngine.Rendering.CullMode.Off);
                compatible.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                compatible.DisableKeyword("_ALPHATEST_ON");
                compatible.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                runtimeMaterials.Add(compatible);
                materials[i] = compatible;
                replaced = true;
            }
            if (replaced) childRenderer.materials = materials;
        }
    }

    private void CacheRig()
    {
        poseTransforms = GetComponentsInChildren<Transform>(true);
        restLocalPositions = new Vector3[poseTransforms.Length];
        restLocalRotations = new Quaternion[poseTransforms.Length];
        for (int i = 0; i < poseTransforms.Length; i++)
        {
            Transform child = poseTransforms[i];
            restLocalPositions[i] = child.localPosition;
            restLocalRotations[i] = child.localRotation;
            switch (child.name)
            {
                case "bp_SH_lShoulderJ": leftShoulder = child; break;
                case "bp_SH_rShoulderJ": rightShoulder = child; break;
                case "bp_SH_lElbowJ": leftElbow = child; break;
                case "bp_SH_rElbowJ": rightElbow = child; break;
                case "bp_SH_lWristJ": leftWrist = child; break;
                case "bp_SH_rWristJ": rightWrist = child; break;
                case "bp_SH_lPalmJ": leftPalm = child; break;
                case "bp_SH_rPalmJ": rightPalm = child; break;
                case "bp_SH_lKneeJ": leftKnee = child; break;
                case "bp_SH_rKneeJ": rightKnee = child; break;
                case "bp_SH_Spine01J": spine = child; break;
            }
        }
        if (leftShoulder != null) leftShoulderRest = leftShoulder.localRotation;
        if (rightShoulder != null) rightShoulderRest = rightShoulder.localRotation;
        if (leftElbow != null) leftElbowRest = leftElbow.localRotation;
        if (rightElbow != null) rightElbowRest = rightElbow.localRotation;
        if (leftPalm != null) leftPalmRest = leftPalm.localRotation;
        if (rightPalm != null) rightPalmRest = rightPalm.localRotation;
        if (leftKnee != null) leftKneeRest = leftKnee.localRotation;
        if (rightKnee != null) rightKneeRest = rightKnee.localRotation;
        if (spine != null) spineRest = spine.localRotation;
    }

    private static void SetFloatIfPresent(Material material, string property, float value)
    {
        if (material.HasProperty(property)) material.SetFloat(property, value);
    }

    private void FitCharacterToCourt()
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        Bounds bounds = default;
        bool hasBounds = false;
        foreach (Renderer childRenderer in renderers)
        {
            if (childRenderer == null) continue;
            if (!hasBounds) { bounds = childRenderer.bounds; hasBounds = true; }
            else bounds.Encapsulate(childRenderer.bounds);
        }
        if (!hasBounds || bounds.size.y <= 0.01f) return;
        float scale = 2.06f / bounds.size.y;
        Vector3 rootPosition = transform.position;
        transform.localScale *= scale;
        float scaledMinY = rootPosition.y + (bounds.min.y - rootPosition.y) * scale;
        transform.position = new Vector3(rootPosition.x,
            rootPosition.y + floorY - scaledMinY, rootPosition.z);
        homePosition = transform.position;
    }

    private void ConfigureMovementCollider()
    {
        movementCollider = GetComponent<CharacterController>();
        if (movementCollider == null)
        {
            // Unity creates the native capsule immediately. Default dimensions are
            // invalid on this imported model's very small root scale.
            Vector3 modelScale = transform.localScale;
            transform.localScale = Vector3.one;
            movementCollider = gameObject.AddComponent<CharacterController>();
            movementCollider.enabled = false;
            transform.localScale = modelScale;
        }
        movementCollider.enabled = false;
        movementCollider.stepOffset = 0f;
        float scaleY = Mathf.Max(0.001f, transform.lossyScale.y);
        float scaleXZ = Mathf.Max(0.001f, (transform.lossyScale.x + transform.lossyScale.z) * 0.5f);
        movementCollider.height = 1.96f / scaleY;
        movementCollider.radius = 0.31f / scaleXZ;
        movementCollider.center = Vector3.up * (movementCollider.height * 0.5f);
        // These controller settings use world distances, unlike height and radius.
        movementCollider.skinWidth = 0.025f;
        movementCollider.stepOffset = 0.22f;
        movementCollider.slopeLimit = 45f;
        movementCollider.minMoveDistance = 0f;
        movementCollider.detectCollisions = true;
        movementCollider.enabled = true;
        // Floor balls must not stop the capsule before the hands can reach them.
        foreach (Holdable ball in FindObjectsByType<Holdable>())
            if (ball != null && ball.name.StartsWith("Ball "))
                foreach (Collider ballCollider in ball.GetComponentsInChildren<Collider>())
                    Physics.IgnoreCollision(movementCollider, ballCollider);
    }

    private void FaceCourt()
    {
        Vector3 toCourt = -halfDirection;
        toCourt.y = 0f;
        if (toCourt.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(toCourt);
    }

    private void SetRunning(bool running)
    {
        if (runAnimation == null || runAnimation.clip == null) return;
        if (running)
        {
            runAnimation.enabled = true;
            if (!runAnimation.isPlaying) runAnimation.Play(runAnimation.clip.name);
        }
        else if (runAnimation.enabled)
        {
            runAnimation.Stop();
            runAnimation.enabled = false;
            ApplyRelaxedPose();
        }
    }

    private void ResetRigPose()
    {
        // Legacy run clips also animate hips, ankles and the rig root. Reset
        // every model transform so stopping cannot leave a raised leg behind.
        if (poseTransforms != null)
            for (int i = 0; i < poseTransforms.Length; i++)
            {
                Transform bone = poseTransforms[i];
                if (bone == null || bone == transform) continue;
                bone.localPosition = restLocalPositions[i];
                bone.localRotation = restLocalRotations[i];
            }
        if (leftShoulder != null) leftShoulder.localRotation = leftShoulderRest;
        if (rightShoulder != null) rightShoulder.localRotation = rightShoulderRest;
        if (leftElbow != null) leftElbow.localRotation = leftElbowRest;
        if (rightElbow != null) rightElbow.localRotation = rightElbowRest;
        if (leftPalm != null) leftPalm.localRotation = leftPalmRest;
        if (rightPalm != null) rightPalm.localRotation = rightPalmRest;
        if (leftKnee != null) leftKnee.localRotation = leftKneeRest;
        if (rightKnee != null) rightKnee.localRotation = rightKneeRest;
        if (spine != null) spine.localRotation = spineRest;
    }

    private void ApplyBendingPose()
    {
        ResetRigPose();
        if (spine != null) spine.localRotation = spineRest * Quaternion.Euler(24f, 0f, 0f);
        if (leftKnee != null) leftKnee.localRotation = leftKneeRest * Quaternion.Euler(18f, 0f, 0f);
        if (rightKnee != null) rightKnee.localRotation = rightKneeRest * Quaternion.Euler(18f, 0f, 0f);
        Vector3 leftGoal = pickPosition + transform.right * -0.19f + Vector3.up * 0.08f;
        Vector3 rightGoal = pickPosition + transform.right * 0.19f + Vector3.up * 0.08f;
        SolveArm(leftShoulder, leftElbow, leftWrist, leftGoal,
            transform.forward * 0.35f - transform.right);
        SolveArm(rightShoulder, rightElbow, rightWrist, rightGoal,
            transform.forward * 0.35f + transform.right);
    }

    private void ApplyCarryPose()
    {
        ResetRigPose();
        Vector3 ballCenter = ballAnchor != null
            ? ballAnchor.position
            : transform.position + transform.rotation * new Vector3(0f, 1.22f, 0.24f);
        Vector3 leftGoal = ballCenter - transform.right * 0.16f + transform.forward * 0.08f +
            Vector3.up * 0.10f;
        Vector3 rightGoal = ballCenter + transform.right * 0.16f + transform.forward * 0.08f +
            Vector3.up * 0.10f;
        SolveArm(leftShoulder, leftElbow, leftWrist, leftGoal,
            transform.forward * 0.65f - transform.right);
        SolveArm(rightShoulder, rightElbow, rightWrist, rightGoal,
            transform.forward * 0.65f + transform.right);
    }

    private void ApplyPassPose()
    {
        ResetRigPose();
        Vector3 center = ballAnchor.position + transform.forward * 0.16f + Vector3.up * 0.05f;
        SolveArm(leftShoulder, leftElbow, leftWrist, center - transform.right * 0.14f,
            transform.forward * 0.8f - transform.right * 0.8f);
        SolveArm(rightShoulder, rightElbow, rightWrist, center + transform.right * 0.14f,
            transform.forward * 0.8f + transform.right * 0.8f);
    }

    private void ApplyRelaxedPose()
    {
        ResetRigPose();
        Vector3 leftGoal = transform.position + Vector3.up * 0.98f - transform.right * 0.28f +
            transform.forward * 0.04f;
        Vector3 rightGoal = transform.position + Vector3.up * 0.98f + transform.right * 0.28f +
            transform.forward * 0.04f;
        SolveArm(leftShoulder, leftElbow, leftWrist, leftGoal,
            transform.forward * 0.15f - transform.right);
        SolveArm(rightShoulder, rightElbow, rightWrist, rightGoal,
            transform.forward * 0.15f + transform.right);
    }

    private Holdable FindBallForHalf(Vector3 courtCenter, float halfLength, float halfWidth)
    {
        Holdable closest = null;
        float bestDistance = float.PositiveInfinity;
        Holdable[] balls = FindObjectsByType<Holdable>();
        foreach (Holdable ball in balls)
        {
            if (ball == null || !ball.name.StartsWith("Ball ") || IsHeldByPlayer(ball) ||
                claimedBalls.Contains(ball) || Mathf.Abs(ball.transform.position.y - floorY) > 0.8f ||
                !InsideAssignedHalf(ball.transform.position, courtCenter, halfLength, halfWidth,
                    LooseBallBoundaryMargin)) continue;
            Rigidbody body = ball.GetComponent<Rigidbody>();
            if (body != null && body.linearVelocity.sqrMagnitude > 1.4f) continue;
            float distance = FlatDistance(homePosition, ball.transform.position);
            if (distance >= bestDistance) continue;
            closest = ball;
            bestDistance = distance;
        }
        if (closest != null) return closest;

        foreach (Holdable ball in balls)
        {
            if (ball == null || !ball.name.StartsWith("Ball ") || IsHeldByPlayer(ball) ||
                claimedBalls.Contains(ball) || Mathf.Abs(ball.transform.position.y - floorY) > 0.8f)
                continue;
            Rigidbody body = ball.GetComponent<Rigidbody>();
            if (body != null && body.linearVelocity.sqrMagnitude > 1.4f) continue;
            float distance = FlatDistance(homePosition, ball.transform.position);
            if (distance >= bestDistance) continue;
            closest = ball;
            bestDistance = distance;
        }
        return closest;
    }

    private static void SolveArm(Transform shoulder, Transform elbow, Transform wrist,
        Vector3 target, Vector3 pole)
    {
        if (shoulder == null || elbow == null || wrist == null) return;
        Vector3 shoulderPosition = shoulder.position;
        float upperLength = Vector3.Distance(shoulderPosition, elbow.position);
        float lowerLength = Vector3.Distance(elbow.position, wrist.position);
        Vector3 toTarget = target - shoulderPosition;
        float distance = Mathf.Clamp(toTarget.magnitude, 0.02f,
            Mathf.Max(0.02f, upperLength + lowerLength - 0.015f));
        Vector3 direction = toTarget.normalized;
        pole = Vector3.ProjectOnPlane(pole, direction).normalized;
        if (pole.sqrMagnitude < 0.001f) pole = Vector3.up;
        float along = (upperLength * upperLength - lowerLength * lowerLength +
            distance * distance) / (2f * distance);
        float perpendicular = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
        Vector3 desiredElbow = shoulderPosition + direction * along + pole * perpendicular;
        shoulder.rotation = Quaternion.FromToRotation(elbow.position - shoulderPosition,
            desiredElbow - shoulderPosition) * shoulder.rotation;
        elbow.rotation = Quaternion.FromToRotation(wrist.position - elbow.position,
            target - elbow.position) * elbow.rotation;
    }

    private void BeginReturn()
    {
        state = State.Returning;
        SetRunning(false);
    }

    public void Tick(Transform player, Vector3 courtCenter, float halfLength, float halfWidth)
    {
        UpdateRequestInput();
        bool validRequest = player != null &&
            PlayerIsInsideCourt(player.position, courtCenter, halfLength, halfWidth) &&
            OwnsPlayerRequest(player, courtCenter) && FindPlayerReceiver(player) != null;
        if (pendingPassRequest && (!validRequest || player != passTarget ||
            FlatDistance(player.position, homePosition) > 6.25f))
        {
            pendingPassRequest = false;
            passTarget = null;
        }
        if (validRequest && RequestPressed())
        {
            pendingPassRequest = true;
            passTarget = player;
        }
        if (state == State.Waiting)
        {
            SetRunning(false);
            ApplyRelaxedPose();
            FindBallInHalf(courtCenter, halfLength, halfWidth);
            return;
        }

        if (state == State.Chasing)
        {
            if (targetBall == null || IsHeldByPlayer(targetBall))
            {
                if (targetBall != null) claimedBalls.Remove(targetBall);
                targetBall = null;
                BeginReturn();
                return;
            }
            pickPosition = targetBall.transform.position;
            Vector3 destination = pickPosition;
            Vector3 approach = transform.position - pickPosition;
            approach.y = 0f;
            destination += approach.normalized * 0.48f;
            MoveToward(destination, 3.0f);
            Rigidbody targetBody = targetBall.GetComponent<Rigidbody>();
            if (FlatDistance(transform.position, pickPosition) <= PickupReach &&
                pickPosition.y <= floorY + 0.5f &&
                (targetBody == null || targetBody.linearVelocity.sqrMagnitude < 1.4f))
            {
                SetRunning(false);
                state = State.Bending;
                stateTimer = 0f;
                ApplyBendingPose();
            }
            return;
        }

        if (state == State.Bending)
        {
            if (targetBall == null || IsHeldByPlayer(targetBall) ||
                FlatDistance(transform.position, targetBall.transform.position) > PickupReach + 0.2f)
            {
                state = State.Chasing;
                return;
            }
            pickPosition = targetBall.transform.position;
            stateTimer += Time.deltaTime;
            ApplyBendingPose();
            if (stateTimer >= 0.72f) PickUpTargetBall();
            return;
        }

        if (state == State.Passing)
        {
            if (carriedBall == null) { state = State.Waiting; return; }
            SetRunning(false);
            Vector3 toPlayer = passTarget != null ? passTarget.position - transform.position : -halfDirection;
            toPlayer.y = 0f;
            if (toPlayer.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(toPlayer);
            ApplyPassPose();
            stateTimer += Time.deltaTime;
            carriedBall.transform.SetPositionAndRotation(ballAnchor.position + transform.forward *
                (0.22f * Mathf.SmoothStep(0f, 1f, stateTimer / 0.45f)), ballAnchor.rotation);
            if (stateTimer >= 0.45f) PassTo(passTarget);
            return;
        }

        if (state == State.Returning)
        {
            MoveToward(returnPosition, 3.0f);
            if (FlatDistance(transform.position, returnPosition) <= 0.18f)
            {
                transform.position = returnPosition;
                FaceCourt();
                state = carriedBall != null ? State.Holding : State.Waiting;
                SetRunning(false);
                if (carriedBall != null) ApplyCarryPose();
                else ApplyRelaxedPose();
            }
            return;
        }

        if (state != State.Holding || carriedBall == null) return;
        SetRunning(false);
        FaceCourt();
        ApplyCarryPose();
        carriedBall.transform.SetPositionAndRotation(ballAnchor.position, ballAnchor.rotation);

        if (pendingPassRequest && player == passTarget && FindPlayerReceiver(player) != null)
        {
            pendingPassRequest = false;
            stateTimer = 0f;
            state = State.Passing;
            ApplyPassPose();
        }
    }

    private void FindBallInHalf(Vector3 courtCenter, float halfLength, float halfWidth)
    {
        if (targetBall != null && IsHeldByPlayer(targetBall))
        {
            claimedBalls.Remove(targetBall);
            targetBall = null;
        }
        if (targetBall != null || Time.time < nextBallScanTime) return;
        nextBallScanTime = Time.time + 0.25f;
        float bestDistance = float.PositiveInfinity;
        foreach (Holdable ball in FindObjectsByType<Holdable>())
        {
            if (ball == null || !ball.name.StartsWith("Ball ") || IsHeldByPlayer(ball) ||
                claimedBalls.Contains(ball) || Mathf.Abs(ball.transform.position.y - floorY) > 0.8f ||
                !InsideAssignedHalf(ball.transform.position, courtCenter, halfLength, halfWidth,
                    LooseBallBoundaryMargin)) continue;
            Rigidbody body = ball.GetComponent<Rigidbody>();
            if (body != null && body.linearVelocity.sqrMagnitude > 1.4f) continue;
            float distance = FlatDistance(transform.position, ball.transform.position);
            if (distance >= bestDistance) continue;
            targetBall = ball;
            bestDistance = distance;
        }
        if (targetBall == null) return;
        claimedBalls.Add(targetBall);
        pickPosition = targetBall.transform.position;
        Vector3 towardBall = pickPosition - transform.position;
        towardBall.y = 0f;
        if (towardBall.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.LookRotation(towardBall);
        state = State.Chasing;
    }

    private void MoveToward(Vector3 destination, float speed)
    {
        Vector3 flatDestination = destination;
        flatDestination.y = floorY;
        Vector3 previous = transform.position;
        Vector3 next = Vector3.MoveTowards(transform.position, flatDestination,
            speed * Time.deltaTime);
        Vector3 movement = next - transform.position;
        // Keep the capsule grounded while it crosses the edge of the court surface.
        movement.y = -2f * Time.deltaTime;
        if (movementCollider != null && movementCollider.enabled)
            movementCollider.Move(movement);
        else transform.position = next;
        Vector3 facing = flatDestination - transform.position;
        facing.y = 0f;
        if (facing.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.Slerp(transform.rotation,
                Quaternion.LookRotation(facing), 7f * Time.deltaTime);
        SetRunning((transform.position - previous).sqrMagnitude > 0.000001f);
    }

    private void PickUpTargetBall()
    {
        if (targetBall == null) { state = State.Waiting; return; }
        carriedBall = targetBall;
        targetBall = null;
        AttachBall();
        BeginReturn();
    }

    private static bool IsHeldByPlayer(Holdable ball)
    {
        RaycastInteractor holder = ball.myRayManipulator;
        if (holder == null) return false;
        if (holder.holdableSubject == ball) return true;
        ball.myRayManipulator = null;
        return false;
    }

    private bool OwnsPlayerRequest(Transform player, Vector3 courtCenter)
    {
        // A single key press belongs to the assistant in the player's half.
        if (Vector3.Dot(player.position - courtCenter, halfDirection) < -0.05f) return false;
        float distance = FlatDistance(player.position, homePosition);
        foreach (CourtBallAssistant assistant in FindObjectsByType<CourtBallAssistant>())
        {
            if (assistant == this || assistant.carriedBall == null ||
                assistant.state != State.Holding) continue;
            float otherDistance = FlatDistance(player.position, assistant.homePosition);
            if (otherDistance < distance) return false;
        }
        return true;
    }

    private void AttachBall()
    {
        if (carriedBall == null) return;
        carriedBody = carriedBall.GetComponent<Rigidbody>();
        ballColliders.Clear();
        ballColliders.AddRange(carriedBall.GetComponentsInChildren<Collider>());
        foreach (Collider collider in ballColliders) collider.enabled = false;
        if (carriedBody != null)
        {
            if (!carriedBody.isKinematic)
            {
                carriedBody.linearVelocity = Vector3.zero;
                carriedBody.angularVelocity = Vector3.zero;
            }
            carriedBody.isKinematic = true;
        }
        carriedBall.moving = false;
        carriedBall.transform.SetParent(ballAnchor, true);
        carriedBall.transform.SetPositionAndRotation(ballAnchor.position, ballAnchor.rotation);
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    private bool InsideAssignedHalf(Vector3 position, Vector3 center, float halfLength,
        float halfWidth, float boundaryMargin = 0f)
    {
        Vector3 relative = position - center;
        Vector3 across = Vector3.Cross(Vector3.up, halfDirection);
        return Vector3.Dot(relative, halfDirection) >= -0.15f &&
            Vector3.Dot(relative, halfDirection) <= halfLength + boundaryMargin &&
            Mathf.Abs(Vector3.Dot(relative, across)) <= halfWidth + boundaryMargin;
    }

    private static bool PlayerIsInsideCourt(Vector3 position, Vector3 center, float halfLength,
        float halfWidth)
    {
        Vector3 relative = position - center;
        return Mathf.Abs(relative.x) <= halfWidth && Mathf.Abs(relative.z) <= halfLength;
    }

    private static bool RequestPressed()
    {
        UpdateRequestInput();
        if (!requestInputTriggered || requestInputConsumed) return false;
        requestInputConsumed = true;
        return true;
    }

    private static void UpdateRequestInput()
    {
        if (requestInputFrame == Time.frameCount) return;
        requestInputFrame = Time.frameCount;
        bool pressed = Keyboard.current != null && Keyboard.current.eKey.isPressed;
        requestDevices.Clear();
        InputDevices.GetDevicesWithCharacteristics(
            InputDeviceCharacteristics.Right | InputDeviceCharacteristics.Controller,
            requestDevices);
        foreach (InputDevice device in requestDevices)
            if (device.TryGetFeatureValue(CommonUsages.primaryButton, out bool buttonPressed) &&
                buttonPressed) pressed = true;
        requestInputTriggered = pressed && !requestInputWasPressed;
        requestInputWasPressed = pressed;
        requestInputConsumed = false;
    }

    private void PassTo(Transform player)
    {
        RaycastInteractor receiver = FindPlayerReceiver(player);
        if (carriedBall == null) return;
        if (receiver == null)
        {
            state = State.Holding;
            ApplyCarryPose();
            return;
        }
        foreach (Collider collider in ballColliders)
            if (collider != null) collider.enabled = true;
        carriedBall.transform.SetParent(null, true);
        if (carriedBody != null) carriedBody.isKinematic = false;
        carriedBall.myRayManipulator = null;
        carriedBall.moving = false;
        receiver.holdableSubject = carriedBall;
        receiver.GrabHoldable();
        // An assisted catch has no primary-button release to finish the pickup.
        // Mark it ready just like a completed manual pickup so dribbling can start.
        receiver.primaryLiftFlag = true;
        receiver.primaryHoldTime = 0f;
        receiver.throwFlag = true;
        claimedBalls.Remove(carriedBall);
        carriedBall = null;
        carriedBody = null;
        ballColliders.Clear();
        state = State.Waiting;
        ApplyRelaxedPose();
    }

    private static RaycastInteractor FindPlayerReceiver(Transform player)
    {
        if (player == null) return null;
        RaycastInteractor[] interactors = FindObjectsByType<RaycastInteractor>();
        RaycastInteractor best = null;
        float bestDistance = float.PositiveInfinity;
        foreach (RaycastInteractor interactor in interactors)
        {
            if (interactor != null && interactor.isActiveAndEnabled &&
                interactor.pickupAttachPoint != null && interactor.holdableSubject != null &&
                interactor.holdableSubject.name.StartsWith("Ball ") &&
                (interactor.pickupAttachPoint.position - player.position).sqrMagnitude <= 6.25f)
                return null;
            if (interactor == null || !interactor.isActiveAndEnabled ||
                interactor.holdableSubject != null || interactor.pickupAttachPoint == null) continue;
            float distance = (interactor.pickupAttachPoint.position - player.position).sqrMagnitude;
            if (distance > 6.25f) continue;
            if (distance >= bestDistance) continue;
            best = interactor;
            bestDistance = distance;
        }
        return best;
    }

    public static void ReleaseClaims() => claimedBalls.Clear();

    private void OnDestroy()
    {
        if (carriedBall != null)
        {
            carriedBall.transform.SetParent(null, true);
            foreach (Collider collider in ballColliders)
                if (collider != null) collider.enabled = true;
            if (carriedBody != null) carriedBody.isKinematic = false;
        }
        if (carriedBall != null) claimedBalls.Remove(carriedBall);
        if (targetBall != null) claimedBalls.Remove(targetBall);
        foreach (Material material in runtimeMaterials)
            if (material != null) Destroy(material);
    }
}
