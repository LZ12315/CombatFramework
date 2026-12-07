# Changelog

All notable changes to this package will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.2.0] - 2026-12-08

### Added
- Data-driven `CombatReactionSet` and custom Inspector/Drawer (`CombatReactionSetInspector`) replacing hardcoded parry/reaction rules.
- `ActorVitals` component (replacing `ActorCombater`) focused strictly on receiving hits, health/death tracking, and dispatching `HitEventTag` to `CombatReactionSet`.
- `PlayerActorController` (replacing `PlayerActionController`).

### Removed
- Removed `ActionTriggerSet`, `ActionEventTransition`, and `ActorActionController`'s `ActorMotor.OnLanded` coupling; landing transitions are handled via `ActionSequence` + `GroundStateCondition` or `Locomotion`.
- Removed built-in `SuperArmor` and `Invincibility` tag checks from `ActorVitals` and `HitResolveOutcome` (all reaction conditions belong in `CombatReactionSet`).
- Removed unused defender-side `HitFeedbackReceiver`, `HitFeedbackProfile`, and `HitFeedbackProfileInspector` (attack-side `ImpactSystem` effects remain intact).
- Removed `CombatParryRules`.

## [0.1.0] - 2026-12-06

### Added
- Initial standalone UPM package extraction (`com.lz12315.combat-framework`).
- Runtime and Editor assemblies (`CombatFramework.Runtime`, `CombatFramework.Editor`).
- Core modules: `Action`, `Actor` (with self-built kinematic capsule motor and `Locomotion`), `Animation`, `Camera`, `Combat`, `Event`, `Impact`, `Input`, `Serialization`, `Tags`, `Utils`.
- Isolated Animancer v8 dependency to `Runtime/Actor/ActorAnimation.cs`.
- MIT license and third-party notices.
