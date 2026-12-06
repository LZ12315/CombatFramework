using UnityEngine;

/// <summary>Immutable parameters for the Layer 0 Animator Controller, captured once per motion tick.</summary>
public readonly struct LocomotionAnimatorParameters
{
    public readonly float InputMagnitude;
    public readonly float TurnRate;
    public readonly float LocalInputX;
    public readonly float LocalInputZ;
    public readonly float HorizontalSpeed;
    public readonly float VerticalSpeed;
    public readonly bool IsGrounded;
    public readonly bool IsStrafe;

    public LocomotionAnimatorParameters(float inputMagnitude, float turnRate, float localInputX, float localInputZ, float horizontalSpeed, float verticalSpeed, bool isGrounded, bool isStrafe)
    {
        InputMagnitude = inputMagnitude;
        TurnRate = turnRate;
        LocalInputX = localInputX;
        LocalInputZ = localInputZ;
        HorizontalSpeed = horizontalSpeed;
        VerticalSpeed = verticalSpeed;
        IsGrounded = isGrounded;
        IsStrafe = isStrafe;
    }
}

public static class LocomotionAnimatorParameterNames
{
    public const string InputMagnitude = "InputMagnitude";
    public const string TurnRate = "TurnRate";
    public const string LocalInputX = "LocalInputX";
    public const string LocalInputZ = "LocalInputZ";
    public const string HorizontalSpeed = "HorizontalSpeed";
    public const string VerticalSpeed = "VerticalSpeed";
    public const string IsGrounded = "IsGrounded";
    public const string IsStrafe = "IsStrafe";

    public static readonly int InputMagnitudeHash = Animator.StringToHash(InputMagnitude);
    public static readonly int TurnRateHash = Animator.StringToHash(TurnRate);
    public static readonly int LocalInputXHash = Animator.StringToHash(LocalInputX);
    public static readonly int LocalInputZHash = Animator.StringToHash(LocalInputZ);
    public static readonly int HorizontalSpeedHash = Animator.StringToHash(HorizontalSpeed);
    public static readonly int VerticalSpeedHash = Animator.StringToHash(VerticalSpeed);
    public static readonly int IsGroundedHash = Animator.StringToHash(IsGrounded);
    public static readonly int IsStrafeHash = Animator.StringToHash(IsStrafe);
}
