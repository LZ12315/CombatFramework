using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(ActorMotor))]
public class ActorMotorEditor : Editor
{
    private bool _showRuntime = true;

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        if (!Application.isPlaying)
            return;

        ActorMotor motor = (ActorMotor)target;
        if (motor == null)
            return;

        EditorGUILayout.Space(8);
        _showRuntime = EditorGUILayout.BeginFoldoutHeaderGroup(_showRuntime, "Runtime Debug");
        if (!_showRuntime)
        {
            EditorGUILayout.EndFoldoutHeaderGroup();
            return;
        }

        EditorGUI.indentLevel++;
        ActorLocomotion locomotion = motor.GetComponent<ActorLocomotion>();
        DrawVector("Current Velocity", motor.CurrentVelocity);
        DrawVector("Requested Velocity", motor.RequestedVelocity);
        if (locomotion != null)
            DrawVector("Locomotion Velocity", locomotion.DebugLocomotionVelocity);
        DrawVector("Horizontal Impulse", motor.Translation.DebugHorizontalImpulse);
        DrawVector("Horizontal Owner", motor.Translation.DebugOwnerHorizontalVelocity);
        EditorGUILayout.LabelField("Ground State", motor.GroundState.ToString());
        DrawVector("Ground Normal", motor.GroundContact.GroundNormal);
        EditorGUILayout.LabelField("Platform Carry", motor.GroundContact.HadPlatformCarry.ToString());
        EditorGUILayout.LabelField("Vertical Velocity", motor.CurrentVerticalSpeed.ToString("F2"));
        EditorGUILayout.LabelField("Ballistic Vertical", motor.Translation.BallisticVerticalVelocity.ToString("F2"));
        EditorGUILayout.LabelField("Vertical Owner", motor.Translation.DebugOwnerVerticalVelocity.ToString("F2"));
        var actionPolicy = motor.MotionPolicy.ActionValues;
        EditorGUILayout.LabelField("Action Move Scale", actionPolicy.LocomotionScale.ToString("P0"));
        EditorGUILayout.LabelField("Effective Movement", motor.MotionPolicy.LocomotionScale <= 0f ? "Locked"
            : motor.MotionPolicy.BrakeLocomotion ? "Brake" : "Allow");
        EditorGUILayout.LabelField("Effective Turning", motor.MotionPolicy.LockLocomotionRotation ? "Locked"
            : motor.MotionPolicy.LocomotionTurnSpeedLimit > 0f ? $"Limited {motor.MotionPolicy.LocomotionTurnSpeedLimit:F1} °/s" : "Normal");
        EditorGUILayout.LabelField("Move Scale", motor.MotionPolicy.LocomotionScale.ToString("F2"));
        EditorGUILayout.LabelField("Air Move Scale", motor.MotionPolicy.AirLocomotionScale.ToString("F2"));
        EditorGUILayout.LabelField("Gravity Scale", motor.MotionPolicy.GravityScale.ToString("F2"));
        EditorGUILayout.LabelField("Movement Time Scale", motor.MovementTimeScale.ToString("F2"));
        EditorGUILayout.LabelField("Root Rotation Owners", motor.Rotation.DebugRootRotationOwnerCount.ToString());
        EditorGUILayout.LabelField("Scripted Rotation Owners", motor.Rotation.DebugScriptedRotationOwnerCount.ToString());
        if (locomotion != null)
            EditorGUILayout.LabelField("Locomotion Target Yaw", locomotion.DebugLocomotionTargetYaw.ToString("F1"));
        EditorGUI.indentLevel--;
        EditorGUILayout.EndFoldoutHeaderGroup();

        Repaint();
    }

    private static void DrawVector(string label, Vector3 value)
    {
        EditorGUILayout.LabelField(label, $"({value.x:F2}, {value.y:F2}, {value.z:F2})");
    }
}
