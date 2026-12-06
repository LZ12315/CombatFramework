using System;
using UnityEngine;

/// <summary>
/// Original world-up capsule collision solver. Own one instance per motor; queries reuse fixed buffers.
/// Dimensions are world-space, with an unrotated center offset. The supplied self collider must be an
/// upright CapsuleCollider on a unit-scale transform for penetration recovery. No plugin is required.
/// The caller owns gravity, velocity integration and transform synchronization before world queries.
/// </summary>
public sealed class KinematicCapsuleSolver
{
    /// <summary>Default separation between the capsule and blocking geometry, in metres.</summary>
    public const float DefaultCollisionOffset = 0.015f;

    private const float Epsilon = 0.0001f;
    private readonly Collider[] _overlaps = new Collider[32];
    private readonly RaycastHit[] _hits = new RaycastHit[32];

    /// <summary>Builds the two hemisphere centers of a world-up capsule, clamping invalid dimensions.</summary>
    public static void GetCapsuleWorldPoints(Vector3 rootPosition, float radius, float height,
        Vector3 localCenter, out Vector3 bottomPoint, out Vector3 topPoint, out float clampedRadius)
    {
        SanitizeDimensions(ref radius, ref height);
        clampedRadius = radius;
        Vector3 center = rootPosition + localCenter;
        Vector3 halfSegment = Vector3.up * (height * 0.5f - radius);
        bottomPoint = center - halfSegment;
        topPoint = center + halfSegment;
    }

    /// <summary>Returns a unit surface tangent preserving horizontal heading, or zero when undefined.</summary>
    public static Vector3 GetDirectionTangentToSurface(Vector3 direction, Vector3 surfaceNormal)
    {
        Vector3 normal = surfaceNormal.normalized;
        Vector3 horizontal = Vector3.ProjectOnPlane(direction, Vector3.up);
        if (normal.sqrMagnitude < Epsilon)
            return direction.normalized;

        if (horizontal.sqrMagnitude > Epsilon * Epsilon && Mathf.Abs(normal.y) > Epsilon)
        {
            horizontal.y = -Vector3.Dot(horizontal, normal) / normal.y;
            return horizontal.normalized;
        }

        return Vector3.ProjectOnPlane(direction, normal).normalized;
    }

    /// <summary>Finds the nearest blocking hit, ignoring triggers, self, and rejected colliders.</summary>
    public bool Sweep(Vector3 position, float radius, float height, Vector3 localCenter,
        Vector3 direction, float distance, int layerMask, Collider selfCollider,
        Func<Collider, bool> isColliderValid, out RaycastHit closestHit)
    {
        return SweepInternal(position, radius, height, localCenter, direction, distance,
            layerMask, selfCollider, isColliderValid, null, out closestHit);
    }

    /// <summary>Resolves overlaps using minimum translation vectors without moving the actual transform.</summary>
    public Vector3 Depenetrate(Vector3 position, float radius, float height, Vector3 localCenter,
        int layerMask, Collider selfCollider, Func<Collider, bool> isColliderValid,
        int maxIterations, float skinWidth)
    {
        return DepenetrateInternal(position, radius, height, localCenter, layerMask,
            selfCollider, isColliderValid, maxIterations, SafeSkin(skinWidth), null);
    }

    /// <summary>Probes below the capsule and returns the downward correction needed to retain skin clearance.</summary>
    public KinematicGroundState ProbeGround(Vector3 position, float radius, float height,
        Vector3 localCenter, float probeDistance, float maxSlopeAngle, float skinWidth,
        int layerMask, Collider selfCollider, Func<Collider, bool> isColliderValid, out float snapDistance)
    {
        snapDistance = 0f;
        float skin = SafeSkin(skinWidth);
        float lift = skin + Epsilon;
        float distance = Mathf.Max(0f, KinematicMotorSettings.FiniteOr(probeDistance, 0f));
        if (!Sweep(position + Vector3.up * lift, radius, height, localCenter, Vector3.down,
                distance + lift + skin, layerMask, selfCollider, isColliderValid, out RaycastHit hit)
            || hit.normal.y <= Epsilon)
            return KinematicGroundState.Airborne;

        snapDistance = Mathf.Max(0f, hit.distance - lift - skin);
        return new KinematicGroundState
        {
            FoundAnyGround = true,
            IsStableOnGround = IsStable(hit.normal, maxSlopeAngle),
            GroundNormal = hit.normal,
            GroundPoint = hit.point,
            GroundCollider = hit.collider,
        };
    }

    /// <summary>
    /// Solves one fixed tick: overlap recovery, platform carry, sliding/stepping, then ground snapping.
    /// The filter must be allocation-free and must not recursively call this solver.
    /// Forced ungrounding suppresses stepping, snapping and carry, but retains ceiling contacts.
    /// </summary>
    public void SolveStep(ref Vector3 position, Vector3 desiredVelocity, float deltaTime,
        float radius, float height, Vector3 localCenter, in KinematicMotorSettings settings,
        int layerMask, Collider selfCollider, Func<Collider, bool> isColliderValid,
        bool wasGrounded, Collider lastGroundCollider, bool isForcedUngrounded,
        out KinematicGroundState groundState)
    {
        KinematicMotorSettings config = settings;
        config.Sanitize();
        SanitizeDimensions(ref radius, ref height);
        float duration = Mathf.Max(0f, KinematicMotorSettings.FiniteOr(deltaTime, 0f));
        bool hitCeiling = false;
        bool hadCarry = false;
        bool steppedUpThisTick = false;
        RaycastHit verifiedStep = default;
        SimpleMovingPlatform platform = null;
        if (config.enableMovingPlatforms && wasGrounded && !isForcedUngrounded && lastGroundCollider != null)
            platform = lastGroundCollider.GetComponentInParent<SimpleMovingPlatform>();

        bool movingSupport = platform != null && platform.isActiveAndEnabled
            && platform.FrameDelta.sqrMagnitude > Epsilon * Epsilon;
        Transform supportRoot = movingSupport ? platform.transform : null;

        // The support has already moved. Exclude it until carry finishes so an upward delta is not
        // applied twice (once by overlap recovery and again by carry). Other obstacles still block.
        position = DepenetrateInternal(position, radius, height, localCenter, layerMask, selfCollider,
            isColliderValid, config.maxDepenetrationIterations, config.skinWidth, supportRoot);
        if (movingSupport)
        {
            MoveAndSlide(ref position, platform.FrameDelta, radius, height, localCenter, in config,
                layerMask, selfCollider, isColliderValid, false, supportRoot, false,
                ref hitCeiling, ref steppedUpThisTick, ref verifiedStep);
            position = Depenetrate(position, radius, height, localCenter, layerMask, selfCollider,
                isColliderValid, config.maxDepenetrationIterations, config.skinWidth);
            hadCarry = true;
        }

        MoveAndSlide(ref position, desiredVelocity * duration, radius, height, localCenter, in config,
            layerMask, selfCollider, isColliderValid, wasGrounded && !isForcedUngrounded,
            null, true, ref hitCeiling, ref steppedUpThisTick, ref verifiedStep);

        groundState = KinematicGroundState.Airborne;
        if (!isForcedUngrounded)
        {
            float probeDistance = wasGrounded && desiredVelocity.y <= 0.001f
                ? config.groundSnapDistance : config.airGroundProbeDistance;
            groundState = ProbeGround(position, radius, height, localCenter, probeDistance,
                config.maxSlopeAngle, config.skinWidth, layerMask, selfCollider, isColliderValid,
                out float snapDistance);
            RetainVerifiedStepContact(ref groundState, steppedUpThisTick, in verifiedStep, in config);
            if (groundState.IsStableOnGround && snapDistance > 0f)
                position.y -= snapDistance;
        }

        Vector3 beforeRecovery = position;
        position = Depenetrate(position, radius, height, localCenter, layerMask, selfCollider,
            isColliderValid, config.maxDepenetrationIterations, config.skinWidth);
        // Recovery can separate the actor from its support; do not publish stale contact facts.
        if (!isForcedUngrounded && (position - beforeRecovery).sqrMagnitude > Epsilon * Epsilon)
        {
            groundState = ProbeGround(position, radius, height, localCenter, config.airGroundProbeDistance,
                config.maxSlopeAngle, config.skinWidth, layerMask, selfCollider, isColliderValid, out _);
        }
        RetainVerifiedStepContact(ref groundState, steppedUpThisTick, in verifiedStep, in config);
        groundState.HitCeiling = hitCeiling;
        groundState.HadPlatformCarry = hadCarry;
    }

    private static void RetainVerifiedStepContact(ref KinematicGroundState state, bool steppedUpThisTick,
        in RaycastHit verifiedStep, in KinematicMotorSettings settings)
    {
        // Only this tick's verified lip qualifies. A stationary actor on an unstable edge must fall.
        float tolerance = settings.minStepDepth + settings.skinWidth * 2f + 0.01f;
        if (steppedUpThisTick && state.FoundAnyGround && !state.IsStableOnGround
            && state.GroundCollider == verifiedStep.collider
            && (state.GroundPoint - verifiedStep.point).sqrMagnitude <= tolerance * tolerance)
        {
            state.IsStableOnGround = true;
            state.GroundNormal = verifiedStep.normal;
        }
    }

    /// <summary>Changes capsule dimensions atomically, rejecting expansion into valid solid geometry.</summary>
    public bool TrySetCapsuleDimensions(CapsuleCollider capsule, Vector3 currentPosition,
        float height, float radius, float yOffset, int layerMask,
        Func<Collider, bool> isColliderValid, float skinWidth)
    {
        return TrySetCapsuleDimensions(capsule, currentPosition, height, radius,
            new Vector3(0f, yOffset, 0f), layerMask, isColliderValid, skinWidth);
    }

    /// <summary>Restores or changes the full collider center with the same atomic clearance check.</summary>
    public bool TrySetCapsuleDimensions(CapsuleCollider capsule, Vector3 currentPosition,
        float height, float radius, Vector3 center, int layerMask,
        Func<Collider, bool> isColliderValid, float skinWidth)
    {
        if (capsule == null)
            return false;

        SanitizeDimensions(ref radius, ref height);
        center.x = KinematicMotorSettings.FiniteOr(center.x, capsule.center.x);
        center.y = KinematicMotorSettings.FiniteOr(center.y, capsule.center.y);
        center.z = KinematicMotorSettings.FiniteOr(center.z, capsule.center.z);
        float oldHeight = Mathf.Max(capsule.height, capsule.radius * 2f);
        bool expanding = radius > capsule.radius
            || center.y + height * 0.5f > capsule.center.y + oldHeight * 0.5f
            || center.y - height * 0.5f < capsule.center.y - oldHeight * 0.5f
            || capsule.center.x != center.x || capsule.center.z != center.z;
        if (expanding && HasOverlap(currentPosition, radius, height, center, layerMask,
                capsule, isColliderValid, SafeSkin(skinWidth) * 0.5f))
            return false;

        capsule.radius = radius;
        capsule.height = height;
        capsule.center = center;
        return true;
    }

    private bool SweepInternal(Vector3 position, float radius, float height, Vector3 localCenter,
        Vector3 direction, float distance, int layerMask, Collider selfCollider,
        Func<Collider, bool> isColliderValid, Transform ignoredRoot, out RaycastHit closestHit)
    {
        closestHit = default;
        if (distance <= 0f || direction.sqrMagnitude < Epsilon * Epsilon)
            return false;

        direction.Normalize();
        GetCapsuleWorldPoints(position, radius, height, localCenter, out Vector3 bottom,
            out Vector3 top, out radius);
        int count = Physics.CapsuleCastNonAlloc(bottom, top, radius, direction, _hits,
            distance, layerMask, QueryTriggerInteraction.Ignore);
        bool found = false;
        float closestDistance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = _hits[i];
            if (!IsValid(hit.collider, selfCollider, isColliderValid, ignoredRoot))
                continue;

            if (hit.distance == 0f && hit.point == Vector3.zero)
            {
                // PhysX's initial-overlap normal is just -castDirection, not a surface normal.
                // Recover the actual separation plane; separating/tangent movement must remain free.
                bool penetrating = ComputePenetration(position, radius, height, localCenter, selfCollider,
                    hit.collider, out Vector3 separation, out float depth) && depth > Epsilon;
                // Exact contact can have zero penetration and the same sentinel (including a real
                // hit at world origin). Sample just inside the intended motion to recover its plane.
                if (!penetrating && (!ComputePenetration(position + direction * (Epsilon * 4f),
                        radius, height, localCenter, selfCollider, hit.collider, out separation, out depth)
                    || depth <= Epsilon))
                    continue;
                hit.normal = separation;
                hit.point = (separation.y >= 0f ? bottom : top) - separation * radius;
            }

            if (Vector3.Dot(direction, hit.normal) >= -Epsilon || hit.distance >= closestDistance)
                continue;

            closestDistance = hit.distance;
            closestHit = hit;
            found = true;
        }
        return found;
    }

    private Vector3 DepenetrateInternal(Vector3 position, float radius, float height, Vector3 localCenter,
        int layerMask, Collider selfCollider, Func<Collider, bool> isColliderValid,
        int maxIterations, float skinWidth, Transform ignoredRoot)
    {
        if (!(selfCollider is CapsuleCollider))
            return position;

        for (int iteration = 0; iteration < Mathf.Clamp(maxIterations, 0, 32); iteration++)
        {
            GetCapsuleWorldPoints(position, radius, height, localCenter, out Vector3 bottom,
                out Vector3 top, out float queryRadius);
            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, queryRadius, _overlaps,
                layerMask, QueryTriggerInteraction.Ignore);
            bool moved = false;
            for (int i = 0; i < count; i++)
            {
                Collider other = _overlaps[i];
                if (!IsValid(other, selfCollider, isColliderValid, ignoredRoot))
                    continue;
                if (ComputePenetration(position, radius, height, localCenter, selfCollider, other,
                        out Vector3 direction, out float depth) && depth > Epsilon)
                {
                    position += direction * (depth + skinWidth);
                    moved = true;
                }
            }
            if (!moved)
                break;
        }
        return position;
    }

    private void MoveAndSlide(ref Vector3 position, Vector3 displacement, float radius, float height,
        Vector3 localCenter, in KinematicMotorSettings settings, int layerMask, Collider selfCollider,
        Func<Collider, bool> isColliderValid, bool grounded, Transform ignoredRoot,
        bool allowPush, ref bool hitCeiling, ref bool steppedUpThisTick, ref RaycastHit verifiedStep)
    {
        Vector3 remaining = displacement;
        Vector3 firstPlane = Vector3.zero;
        Vector3 secondPlane = Vector3.zero;
        int planeCount = 0;
        for (int iteration = 0; iteration < settings.maxMoveIterations; iteration++)
        {
            float length = remaining.magnitude;
            if (length <= Epsilon)
                break;
            Vector3 direction = remaining / length;
            if (!SweepInternal(position, radius, height, localCenter, direction, length + settings.skinWidth,
                    layerMask, selfCollider, isColliderValid, ignoredRoot, out RaycastHit hit))
            {
                position += remaining;
                break;
            }

            float advance = Mathf.Min(length, Mathf.Max(0f, hit.distance - settings.skinWidth));
            position += direction * advance;
            remaining -= direction * advance;
            if (hit.normal.y < settings.ceilingNormalDotThreshold)
                hitCeiling = true;

            if (allowPush && settings.pushRigidbodies)
                PushBody(hit, direction, settings.rigidbodyPushSpeed);

            bool stable = IsStable(hit.normal, settings.maxSlopeAngle);
            if (grounded && !stable && settings.maxStepHeight > 0f
                && TryStepUp(ref position, ref remaining, radius, height, localCenter, in settings,
                    layerMask, selfCollider, isColliderValid, out RaycastHit stepGround))
            {
                steppedUpThisTick = true;
                verifiedStep = stepGround;
                planeCount = 0;
                continue;
            }

            Vector3 normal = hit.normal;
            if (grounded && !stable && normal.y > 0f)
                normal = Vector3.ProjectOnPlane(normal, Vector3.up).normalized;

            // Do not add a parallel plane again: repeated contact with the same wall is not a corner.
            bool samePlane = planeCount > 0 && Vector3.Dot(firstPlane, normal) > 0.999f;
            samePlane |= planeCount > 1 && Vector3.Dot(secondPlane, normal) > 0.999f;
            if (!samePlane)
            {
                if (planeCount == 0)
                    firstPlane = normal;
                else if (planeCount == 1)
                    secondPlane = normal;
                else
                    break;
                planeCount++;
            }

            if (planeCount == 1)
            {
                remaining = Vector3.ProjectOnPlane(remaining, firstPlane);
            }
            else
            {
                Vector3 crease = Vector3.Cross(firstPlane, secondPlane).normalized;
                remaining = crease * Vector3.Dot(remaining, crease);
            }
            if (Vector3.Dot(remaining, displacement) <= 0f)
                break;
        }
    }

    private bool TryStepUp(ref Vector3 position, ref Vector3 remaining, float radius, float height,
        Vector3 localCenter, in KinematicMotorSettings settings, int layerMask, Collider selfCollider,
        Func<Collider, bool> isColliderValid, out RaycastHit verifiedGround)
    {
        verifiedGround = default;
        Vector3 horizontal = Vector3.ProjectOnPlane(remaining, Vector3.up);
        float horizontalLength = horizontal.magnitude;
        if (horizontalLength <= Epsilon)
            return false;

        float lift = settings.maxStepHeight;
        if (Sweep(position, radius, height, localCenter, Vector3.up, lift + settings.skinWidth,
                layerMask, selfCollider, isColliderValid, out RaycastHit ceiling))
            lift = Mathf.Min(lift, Mathf.Max(0f, ceiling.distance - settings.skinWidth));
        if (lift <= 0.001f)
            return false;

        Vector3 raised = position + Vector3.up * lift;
        Vector3 forward = horizontal / horizontalLength;
        // Advance only the requested distance (or the minimum tread depth), never a capsule radius.
        float actualTravel = Mathf.Max(horizontalLength, settings.minStepDepth);
        if (Sweep(raised, radius, height, localCenter, forward, actualTravel + settings.skinWidth,
                layerMask, selfCollider, isColliderValid, out RaycastHit obstacle))
            actualTravel = Mathf.Min(actualTravel, Mathf.Max(0f, obstacle.distance - settings.skinWidth));
        if (actualTravel < Mathf.Max(Epsilon, settings.minStepDepth))
            return false;

        raised += forward * actualTravel;
        if (!Sweep(raised, radius, height, localCenter, Vector3.down, lift + settings.skinWidth,
                layerMask, selfCollider, isColliderValid, out RaycastHit ground))
            return false;

        Vector3 supportNormal = ground.normal;
        if (!IsStable(ground.normal, settings.maxSlopeAngle))
        {
            // The hemisphere can touch a sharp lip with a steep normal even above a flat tread.
            // Verify that tread locally, without moving the character forward to find it.
            Vector3 lipOrigin = ground.point + forward * settings.minStepDepth + Vector3.up * 0.05f;
            if (!Physics.Raycast(lipOrigin, Vector3.down, out RaycastHit lipHit, 0.15f,
                    layerMask, QueryTriggerInteraction.Ignore)
                || !IsValid(lipHit.collider, selfCollider, isColliderValid, null)
                || !IsStable(lipHit.normal, settings.maxSlopeAngle)
                || Mathf.Abs(lipHit.point.y - ground.point.y) > 0.05f)
                return false;
            supportNormal = lipHit.normal;
        }

        Vector3 candidate = raised - Vector3.up * Mathf.Max(0f, ground.distance - settings.skinWidth);
        float rise = candidate.y - position.y;
        if (rise <= 0.001f || rise > settings.maxStepHeight + 0.01f
            || HasOverlap(candidate, radius, height, localCenter, layerMask, selfCollider,
                isColliderValid, settings.skinWidth * 0.5f))
            return false;

        verifiedGround = ground;
        verifiedGround.normal = supportNormal;
        position = candidate;
        remaining = forward * Mathf.Max(0f, horizontalLength - actualTravel)
            + Vector3.up * Mathf.Max(0f, remaining.y);
        return true;
    }

    private bool HasOverlap(Vector3 position, float radius, float height, Vector3 localCenter,
        int layerMask, Collider selfCollider, Func<Collider, bool> isColliderValid, float inset)
    {
        GetCapsuleWorldPoints(position, radius, height, localCenter, out Vector3 bottom,
            out Vector3 top, out radius);
        int count = Physics.OverlapCapsuleNonAlloc(bottom, top, Mathf.Max(Epsilon, radius - inset),
            _overlaps, layerMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (IsValid(_overlaps[i], selfCollider, isColliderValid, null))
                return true;
        }
        // NonAlloc does not promise which colliders survive truncation. Never approve expansion
        // in an ambiguous full buffer, even if all returned colliders were filtered out.
        return count == _overlaps.Length;
    }

    private static bool ComputePenetration(Vector3 position, float radius, float height, Vector3 center,
        Collider selfCollider, Collider other, out Vector3 direction, out float distance)
    {
        direction = Vector3.zero;
        distance = 0f;
        if (!(selfCollider is CapsuleCollider capsule))
            return false;

        SanitizeDimensions(ref radius, ref height);
        // Usually the shape already matches. Temporarily borrowing its geometry also supports a
        // dimension query before the caller commits the collider, without allocating a proxy object.
        float oldRadius = capsule.radius;
        float oldHeight = capsule.height;
        Vector3 oldCenter = capsule.center;
        int oldDirection = capsule.direction;
        bool changeShape = oldRadius != radius || oldHeight != height || oldCenter != center || oldDirection != 1;
        try
        {
            if (changeShape)
            {
                capsule.radius = radius;
                capsule.height = height;
                capsule.center = center;
                capsule.direction = 1;
            }
            return Physics.ComputePenetration(capsule, position, Quaternion.identity,
                other, other.transform.position, other.transform.rotation, out direction, out distance);
        }
        finally
        {
            if (changeShape)
            {
                capsule.radius = oldRadius;
                capsule.height = oldHeight;
                capsule.center = oldCenter;
                capsule.direction = oldDirection;
            }
        }
    }

    private static bool IsValid(Collider collider, Collider selfCollider,
        Func<Collider, bool> isColliderValid, Transform ignoredRoot)
    {
        return collider != null && collider != selfCollider && !collider.isTrigger
            && (ignoredRoot == null || !collider.transform.IsChildOf(ignoredRoot))
            && (isColliderValid == null || isColliderValid(collider));
    }

    private static bool IsStable(Vector3 normal, float maxSlopeAngle)
    {
        float angle = Mathf.Clamp(KinematicMotorSettings.FiniteOr(maxSlopeAngle, 60f), 0f, 89f);
        return normal.y > 0f && normal.y + Epsilon >= Mathf.Cos(angle * Mathf.Deg2Rad);
    }

    private static void PushBody(RaycastHit hit, Vector3 direction, float speed)
    {
        Rigidbody body = hit.rigidbody;
        if (body == null || body.isKinematic || speed <= 0f)
            return;
        Vector3 pushDirection = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
        if (Vector3.Dot(pushDirection, hit.normal) >= -Epsilon)
            return;
        float change = Mathf.Max(0f, speed - Vector3.Dot(body.velocity, pushDirection));
        // Apply immediately so repeated solver contacts cannot queue the same impulse several
        // times before Physics.Simulate. Preserve vertical and transverse body velocity.
        body.velocity += pushDirection * change;
    }

    private static float SafeSkin(float skinWidth)
    {
        return Mathf.Clamp(KinematicMotorSettings.FiniteOr(skinWidth, DefaultCollisionOffset), Epsilon, 0.25f);
    }

    private static void SanitizeDimensions(ref float radius, ref float height)
    {
        radius = Mathf.Max(0.05f, KinematicMotorSettings.FiniteOr(radius, 0.05f));
        height = Mathf.Max(radius * 2f, KinematicMotorSettings.FiniteOr(height, radius * 2f));
    }
}
