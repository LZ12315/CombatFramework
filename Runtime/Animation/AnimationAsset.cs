using UnityEngine;

/// <summary>
/// Reusable Action/Locomotion resource. Runtime reads clips and baked Root Motion;
/// bake inputs exist only in the Unity Editor.
/// </summary>
[CreateAssetMenu(fileName = "AnimationAsset", menuName = "CombatSample/Animation/Animation", order = 110)]
public sealed class AnimationAsset : ScriptableObject
{
    [SerializeField] private AnimationClip _clip;
    [SerializeField, HideInInspector] private bool _hasRootMotionData;
    [SerializeField, HideInInspector] private RootMotionTrajectory _rootMotionData = new RootMotionTrajectory();

    public AnimationClip Clip => _clip;
    public RootMotionTrajectory RootMotionData => _hasRootMotionData ? _rootMotionData : null;

#if UNITY_EDITOR
    [Header("Root Motion Bake Context")]
    [SerializeField] private AnimationRigAsset _animationRigAsset;

    public AnimationRigAsset AnimationRigAsset => _animationRigAsset;
    public RootMotionBakeSettings RootMotionBakeSettings => _animationRigAsset != null
        ? _animationRigAsset.CreateEffectiveBakeSettings()
        : null;

    public void EditorSetClip(AnimationClip clip)
    {
        _clip = clip;
    }

    public void EditorSetAnimationRigAsset(AnimationRigAsset animationRigAsset)
    {
        _animationRigAsset = animationRigAsset;
    }

    public void EditorSetRootMotionData(RootMotionTrajectory rootMotionData)
    {
        _hasRootMotionData = rootMotionData != null;
        _rootMotionData = rootMotionData ?? new RootMotionTrajectory();
    }
#endif
}
