# Changelog

All notable changes to this package will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0] - 2026-12-06

### Added
- Initial standalone UPM package extraction (`com.lz12315.combat-framework`).
- Runtime and Editor assemblies (`CombatFramework.Runtime`, `CombatFramework.Editor`).
- Core modules: `Action`, `Actor` (with self-built kinematic capsule motor and `Locomotion`), `Animation`, `Camera`, `Combat`, `Event`, `Impact`, `Input`, `Serialization`, `Tags`, `Utils`.
- Isolated Animancer v8 dependency to `Runtime/Actor/ActorAnimation.cs`.
- MIT license and third-party notices.
