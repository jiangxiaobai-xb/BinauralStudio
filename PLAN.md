# 空间音频家庭影院（Unity 工程计划）

日期：2026-12-21　状态：已确认（v2：独立应用 + 内置解析 + 分通道独立音量）

## 目标
1. 一个 3D 房间：可自由移动/转向（桌面 WASD+鼠标；VR 头显 + 手柄摇杆）。
2. **完全解析立体空间音频**：多声道/沉浸式格式按真实布局拆成独立声道，每个声道从对应音箱位置发声，用 HRTF 双耳渲染 + 房间反射；听者转身时声像跟着真实变化。
3. **完全支持切换 VR**：桌面模式 ↔ VR 模式可在运行中切换，HMD 追踪实时生效。（owner 头显：Pico 4，暂不在身边 → VR 部分按 OpenXR/Pico Link 就绪，最终实测延后）
4. **完全独立的应用（v2 新要求）**：单个 exe 自带解析能力，可直接打开任意音频/视频文件（mkv/mp4/ac3/dts/flac/wav/m4a…），不依赖 NAS 预拆或外部工具；内置 ffmpeg.exe + ffprobe.exe（放 StreamingAssets，随包分发），运行时自行探测声道布局并拆轨。
5. **每个播放口独立控制音量（v2 新要求）**：像真实功放/音响系统一样，每个音箱通道（FL/FR/FC/LFE/SL/SR/…）各有独立音量滑块 + 静音，另有总音量；场景内世界空间 UI 面板 + 桌面键盘快捷键。通道状态实时写入 HRTF/AudioSource 增益，不重启播放。


## 已探明的环境
- owner PC：192.168.31.90（Windows，user nas_ddns / z1817），SSH 可用，有 GUI 自动化 agent。
- Unity：`D:\Unity\2022.3.22f1\Editor\Unity.exe`（含安装模块）。GPU RTX 3050 Laptop，C/D/E 盘空间充足。
- Steam 已装；**未装 SteamVR / Oculus / Pico / 任何 OpenXR runtime**（`HKLM\SOFTWARE\Khronos\OpenXR\1` 为空）→ VR 要跑起来需先装对应 headset 的运行时。
- NAS：ffmpeg 8.1 + ffprobe 可用（用于拆声道、生成 manifest）。

## 技术选型
- 引擎：Unity 2022.3.22f1，Built-in Render Pipeline（少依赖、离线友好）。
- XR：OpenXR（Unity XR Plug-in Management + OpenXR Plugin）。桌面相机与 XR Origin 两套 rig 并存。
- 空间音频：**Steam Audio**（Valve，免费开源）——HRTF、房间反射、混响、Ambisonics 解码（1~3 阶）。备选：Unity 内置 MS HRTF Spatializer（无反射，但零下载依赖）。
- 音频拆解：NAS 上 ffmpeg `channelsplit` → 每声道独立 FLAC/WAV + `manifest.json`。

## 音频格式支持范围
| 输入 | 处理方式 |
|---|---|
| mono / stereo | 1/2 个声源 |
| 5.1 / 7.1 / 5.1.2 / 7.1.4 | ffprobe 读 channel_layout → 按标准喇叭方位摆声源 |
| Ambisonics (AmbiX 1~3 阶, 4~16ch) | 不做拆分，直接送 Steam Audio AmbiX 解码器（支持头部旋转） |
| Atmos (TrueHD / E-AC3) | bed 声道正常拆；**object 声道为后续扩展**（ffmpeg 对象解码能力有限，需另做） |
| 其他编码 (AC3/DTS/FLAC/ALAC…) | ffmpeg 统一解码 |

LFE：不参与方位定位，单独 2D 低通通道（按 LFE 电平衰减叠加）。

## Unity 工程结构（D:\Projects\SpatialTheater）
- `Assets/Scripts/AudioManifest.cs` — manifest 数据结构
- `Assets/Scripts/SpatialTrackLoader.cs` — 加载每条声道的 AudioClip（Streaming）、生成 AudioSource（Steam Audio 组件）
- `Assets/Scripts/SyncPlayer.cs` — 多轨同步：全部 `PlayScheduled(AudioSettings.dspTime + lead)`，统一 seek/pause/stop，漂移监测
- `Assets/Scripts/SpeakerLayout.cs` — 按 layout 摆放音箱点（可配置：room size / speaker radius）
- `Assets/Scripts/DesktopRig.cs` — WASD + 鼠标视角
- `Assets/Scripts/XRRig.cs` — OpenXR Origin、摇杆移动 + 转头、Listener 跟随
- `Assets/Scripts/ModeSwitcher.cs` — 桌面 ↔ VR 切换
- `Assets/Editor/BuildScript.cs` — `-batchmode` 自动打包 Windows exe
- `Assets/Scenes/Theater.unity` — 房间 + 屏幕（全景图/视频贴球）+ 声源

## 实施阶段与子代理分工
- **S0 环境准备（我做）**：建工程、装包（OpenXR、XR Management、Steam Audio .unitypackage 从 NAS 中转）、确认 PC 能联网/能 batchmode 打开工程。
- **S1 音频管线（子代理 A，NAS 本地，独立）**：ffprobe→manifest→channelsplit 脚本 `data/projects/spatial-theater/prepare_audio.sh`；产出测试素材（自造 5.1 定位测试音 + 一段示例）。
- **S2 Unity 播放核心（子代理 B，主战场，等 S1 契约）**：上面的 Scripts；用 batchmode 编译验证。
- **S3 场景 & 桌面交互（子代理 B 续）**：房间建模（脚本生成或用 ProBuilder-free 简单几何）、屏幕、桌面 rig。
- **S4 VR 接入（子代理 C）**：OpenXR 配置、XR Origin、摇杆、模式切换；无 HMD 时自动降级桌面模式。
- **S5 构建 & 验收（子代理 D）**：batchmode 出 exe → scp 回 NAS → owner 上机测。

串并行原则：S1 与 S0 并行；S2 等 S1 的 manifest 契约（先定 JSON schema 即可解锁）；S3/S4 串行改同一工程；任意时刻只有 1 个子代理操作 PC。

## VR 切换设计（如实说明）
- 单 exe，启动时 OpenXR 自动初始化：
  - 检测到 HMD → 默认可切 VR（按 V / 手柄菜单切换 DesktopRig ↔ XRRig，无缝实时）。
  - 未检测到 HMD → 桌面模式可用，"VR" 按钮灰掉；提供「以 VR 重启」按钮（带 `-vr` 参数重启 exe）。
- 原因：Unity OpenXR 的 XR session 只能在启动时初始化，运行中「从零开启」不可靠；HMD 已连接时两套 rig 切换是可靠的。
- 需要 headset 运行时：SteamVR（Quest Link / Index / 任何 PCVR）或 Oculus/Meta Link、Pico Link 等。**需 owner 说明用哪个头显。**

## 验收标准
1. 5.1 测试素材：左前/右前/中置/后环绕方向可听辨；转头 90° 声像正确偏移。
2. 房间移动时近场/远场与反射可感知（Steam Audio 开启时）。
3. 桌面模式可 WASD+鼠标漫游；VR 模式 HMD 追踪 + 摇杆移动正常；两模式切换无需重启。
4. 多轨同步无错位（长播 5 分钟无漂移可听）。

## 风险
- Steam Audio 插件需从 GitHub 下载（PC 或 NAS 任一能联网即可）。
- batchmode 里导入 .unitypackage 的自动化细节可能踩坑 → 备选 Unity 内置 HRTF（放弃反射）。
- Atmos 对象音频不在首版范围。
- 无 HMD 运行时的情况下 VR 只能做到「代码+配置就绪」，最终验证要等装上运行时/插上头显。

## 待 owner 确认
1. VR 头显型号 + 连接方式（Quest Link / SteamVR / Pico？）→ 决定装哪个 runtime。
2. 是否允许在 PC 上安装 SteamVR / OpenXR runtime（如需要）。
3. 音频源：先用自造 5.1 测试素材，还是给一部电影？
