# Combat Framework (`com.lz12315.combat-framework`)

面向 Unity 2022.3+ 的数据驱动动作与角色框架，提供角色控制、Action 编排与时间轴编辑、Locomotion 运动、自研运动学胶囊体求解器、HitBox 判定、打击反馈、层级 Gameplay Tag 与多态序列化能力。

本仓库**只包含通用框架代码与配套编辑器工具**，不包含示例场景、美术/音频素材、特定游戏的结算 UI 或 AI 行为树插件。

## 核心模块

| 模块 | 职责 |
|---|---|
| `Action` | 数据驱动动作资产（`ActionAsset` / `ActionSequence`）、取消窗口、条件系统、自定义时间轴与片段编辑器 |
| `Actor` | `Actor` 核心协调器、`ActorMotor`（运动学胶囊体求解器）、`ActorLocomotion`、`ActorAnimation`、`CombatSimulationDriver` |
| `Animation` | `AnimationAsset`、Root Motion 烘焙与轨迹采样 |
| `Camera` | 基于 Cinemachine 的第三人称与软锁定镜头协调 |
| `Combat` | `ActorVitals`、`CombatReactionSet`（数据驱动受击/弹反反应规则表）、骨骼/空间 HitBox 运行时 |
| `Impact` | 打击反馈路由（音效、特效、震屏、顿帧/变速） |
| `Input` | 基于 Unity Input System 的输入缓冲与玩家控制权管理（附默认 `PlayerInputControl.inputactions`） |
| `Tags` | 层级 Gameplay Tag 目录、容器、查询与管理窗口（运行时读取工程 `Assets/Resources/Tags/`） |
| `Serialization` | `[SerializeReference]` 多态子类选择器与菜单特性 |
| `Event` / `Utils` | 轻量事件与公共工具 |

## 环境与依赖

- **Unity**：`2022.3.62f3` 或同大版本（2022.3 LTS）
- **Unity 官方包**（由 `package.json` 自动拉取）：
  - `com.unity.cinemachine` (`2.10.7`)
  - `com.unity.inputsystem` (`1.14.2`)
- **外部必需依赖（需自行安装）**：
  - **Animancer v8**（Unity Asset Store）：框架已将对 Animancer 的全部耦合收口至 `Runtime/Actor/ActorAnimation.cs` 单一文件。在 Unity 编辑器中试用、学习与开发可使用免费的 **Animancer Lite v8**；如需打包独立可执行程序（Build），因使用了多 Layer 功能需安装 **Animancer Pro v8**。

## 安装方式（UPM）

1. 先在 Unity 工程中安装 **Animancer v8**。
2. 打开 `Window > Package Manager`，点击左上角 `+` → `Add package from git URL...`，输入仓库地址（推荐锁定版本标签）：

```text
https://github.com/LZ12315/CombatFramework.git#v0.2.0
```

或直接在工程的 `Packages/manifest.json` 中添加：

```json
{
  "dependencies": {
    "com.lz12315.combat-framework": "https://github.com/LZ12315/CombatFramework.git#v0.2.0"
  }
}
```

## 接入外部 AI / 行为树

框架不绑定任何特定 AI 插件。如需接入行为树、状态机或自定义 AI，可直接通过 `Actor` 的公开入口交互：

- **动作播放与状态查询**：`actor.actionController.RequestAction(...)`、`CurrentAction`、`CurrentActionAsset`
- **持续移动意图**：`IContinuousLocomotionIntent`（`SetContinuousLocomotionIntent` / `ReleaseContinuousLocomotionIntent`）
- **标签读写与查询**：`actor.persistentTags` / `actor.transientTags`
- **战斗目标与软锁定**：`CombatTarget` 与镜头软锁接口

## 开发说明

- 本项目在开发过程中使用了 **AI 辅助编码**，整体架构、模块边界、编辑器工作流与迭代验收由作者主导完成。
- 欢迎通过 Issue 反馈问题或提交 Pull Request。主分支受保护，所有改动需经审核合并。

## 许可与致谢

- 本项目基于 **MIT License** 开源，详见 [LICENSE](LICENSE)。
- 第三方设计参考与外部依赖声明详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
