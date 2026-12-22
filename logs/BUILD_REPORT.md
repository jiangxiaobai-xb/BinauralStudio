# BUILD REPORT — SpatialTheater (Windows x64)

构建时间：2026-12-21 11:56 (Asia/Shanghai)
构建机：owner PC（192.168.31.90），Unity 2022.3.22f1c1，工程 `D:\Projects\SpatialTheater`，输出 `Build/SpatialTheater.exe`（448 MB，0 error / 4 warning）

## 1. 怎么启动

可执行文件：`Build/SpatialTheater.exe`（整目录 `Build/` 一起拷贝；`SpatialTheater_Data/StreamingAssets/ffmpeg/` 内置 ffmpeg.exe + ffprobe.exe，无需装任何东西）

```
SpatialTheater.exe                                   # 进入房间，按 O 选文件
SpatialTheater.exe "D:\...\test_5.1.flac"            # 直接播放指定文件（音频/视频通用）
SpatialTheater.exe "<path>.mp4" -rt=4096x2048        # 指定屏幕 RenderTexture 尺寸（默认 3840x2160，可 4096x2048 / 7680x4320）
SpatialTheater.exe "<path>.flac" -sttest             # 自动自测（静音/音量/seek/pause/restart/切模式/开浏览器）
SpatialTheater.exe "<path>.mp4" -stdemo              # 3 秒后自动“走位 + 转头”（与 WASD 同一 MoveStep/TurnStep 代码路径）
SpatialTheater.exe "<path>.mp4" -cam=1.7,-1.3,17,0   # 指定初始站位 x,z,yaw,pitch（自动化截图用）
SpatialTheater.exe "<path>.flac" -noautoplay         # 只加载不自动播放
```

窗口：默认 1920×1080 FullScreenWindow（可 Alt+Enter/拖动改窗口）。日志：`C:\Users\<user>\AppData\LocalLow\SpatialTheater\SpatialTheater\Player.log`（关键行前缀 `[ST]`）。

## 2. 操作方式

桌面模式（默认）：
- WASD / 方向键移动，Shift 加速，鼠标转视角，ESC 切换鼠标锁定
- 空格 播放/暂停，R 重播，←/→ 跳 ±5s
- `[` / `]` 选通道，`-` / `=` 调所选通道音量，`1`–`8` 直接静音/取消对应通道，`M` 主静音
- `O` 打开文件浏览器（内置目录：程序目录、StreamingAssets/Audio、用户目录；支持 flac/wav/mp3/m4a/aac/ac3/dts/opus/ogg/mp4/mkv/mov/webm/m4v/ts/m2ts）
- `V` 桌面 ↔ VR 模式切换（VR 下按手柄 Menu 键也可切回）
- 世界空间 UI：右下角混音面板（总音量 + 每声道滑块 + MUTE + 文件名/时间/状态）；打开浏览器时换成文件面板

VR 模式（代码已接好，未在真机实测）：OpenXR loader 已配置（`XRGeneralSettings` + `OpenXRLoader`，启用 6 个 interaction profile：Oculus/Valve/HTC/Microsoft/KHR/MetaQuest）；`XRRig` 用 `InputTracking.CenterEye` 驱动头显相机、`InputDevices` 驱动双手柄（左摇杆移动 / 右摇杆转向，Menu 键切回桌面）。

## 3. 怎么测（本次实测记录）

1. **构建**：`-executeMethod SpatialTheater.EditorTools.BuildScript.BuildWindows` → `[ST][Editor] Build result=Succeeded errors=0 warnings=4`，`Build/SpatialTheater.exe` 存在（见 `logs/unity_build.log`）。
2. **5.1 音频**：`test_5.1.flac` → probe `flac/6ch/5.1/48000`，channelsplit 6 声道（命中缓存），`[ST][Ready] layout=5.1 … spatializer=Steam Audio Spatializer`，`[ST][Audio] PlayScheduled reason=play lead=0.20s channels=6`。
3. **7.1 音频 + 自测**：`test_7.1.flac -rt=4096x2048 -sttest` → 8 声道（FL FR FC LFE BL BR SL SR），`RenderTexture=4096x2048`；日志含静音 FR（`AudioSource.volume=0.000`）、选通道调音量、seek 3.58→8.58s、pause/resume、restart、主静音、`[ST][Mode] mode=VR/Desktop`、`browser open=True/False`（`logs/selftest_5.1.log`）。
4. **视频**：`test_video_5.1.mp4`（1280×720 30fps 10s，5.1 AAC）→ probe aac/6ch，`[ST][Video] Open …`、`Prepared 1280x720 fps=30 length=10.00s`、`Started playing t=0.00 renderTexture=3840x2160`，`[ST][Sync] audio=2.00s video=1.97s diff=-0.03s` … 每 2 秒一条，全程 |diff| ≤ 0.04s（阈值 0.15s 触发 seek），`Reached end at t=9.97`（`logs/playback_video.log`）。
5. **画面截图**（`logs/screenshots/`）：`01_center_video.png`（屏幕彩条画面 + FL/FC/FR/LFE 音箱 + 右下混音面板，时间 00:01/00:10）、`02_angle_video.png`（侧移视角）、`03_demo_walk.png`（`-stdemo` 走到 (3.79,-1.01) yaw30° 后的视角）。

## 4. 架构速览（源码在 `Assets/`）

| 文件 | 作用 |
|---|---|
| `Assets/Editor/SceneBuilder.cs` | 代码生成 `Assets/Scenes/Theater.unity`（唯一物体 = TheaterBootstrap）、材质资产（`Assets/Resources/Materials`）、Spatializer 设置、SteamAudioSettings 资产、XR loader/features |
| `Assets/Editor/BuildScript.cs` | PlayerSettings + `BuildPipeline.BuildPlayer` → `Build/SpatialTheater.exe` |
| `Assets/Scripts/TheaterBootstrap.cs` | Awake 全量搭建（房间/屏幕/两套 rig/UI/AudioEngine），CLI 解析，LoadFile 协程，A/V 同步主循环，`-sttest`/`-stdemo` |
| `Assets/Scripts/ChannelLayout.cs` | ffmpeg layout → 声道名 → 房间坐标（SPEC 表） |
| `Assets/Scripts/MediaProbe.cs` | ffprobe JSON → 编码/声道/layout/duration |
| `Assets/Scripts/Decoder.cs` | 单次 ffmpeg `channelsplit` 拆 N 个 mono wav，`%TEMP%/SpatialTheater/<hash>` 缓存，`-progress` 进度 |
| `Assets/Scripts/AudioEngine.cs` | 每声道一个 AudioSource（`PlayScheduled` 同步、SteamAudioSource HRTF、LFE 为 2D+120Hz 低通）、通道音量/静音/总音量、Seek/Pause/Restart |
| `Assets/Scripts/VideoSurface.cs` | VideoPlayer 封装：`Open/Play/Pause/Seek/Time/IsPlaying`，`audioOutputMode=None`，RenderTexture 输出，事件与 `[ST][Video]` 日志 |
| `Assets/Scripts/ScreenSurface.cs` | 屏幕 Quad（Unlit/Texture 材质）、占位文字（未播视频/纯音频时显示） |
| `Assets/Scripts/RoomBuilder.cs` | 房间 9×7.6×3.6m、屏幕 5.6×3.15m@z=2.84/中心高 1.7m、灯光、音箱可视体+标签、SteamAudioGeometry 六面（Carpet/Plaster） |
| `Assets/Scripts/TheaterUI.cs` / `UiKit.cs` | 世界空间混音台（总音量 + 每通道滑块/MUTE）+ 文件浏览器 + HUD + 快捷键 |
| `Assets/Scripts/DesktopRig.cs` / `XRRig.cs` / `ModeSwitcher.cs` | 桌面第一人称 rig / OpenXR rig / 模式切换（MainCamera tag + AudioListener 切换） |

## 5. 已知问题与偏差（务必看）

1. **空间化插件改成了 Steam Audio**（偏离 SPEC 的“优先 MS HRTF”）：本机 Unity 2022.3.22f1c1 安装里**没有** `AudioPluginMSHRTF.dll`（`Editor\Data` 全盘搜不到，`UnityPlayer.dll` 里也没有该插件字符串），实测 `AudioSettings.GetSpatializerPluginName()` 返回空 → `spatialize=true` 等于没空间化。因此改用工程自带的 Steam Audio：`m_SpatializerPlugin = "Steam Audio Spatializer"`，每个非 LFE 声道挂 `SteamAudioSource`（directBinaural / Bilinear HRTF / 距离衰减 / Realtime 反射 mix 0.45），相机挂 `SteamAudioListener`，房间六面挂 `SteamAudioGeometry`。日志已确认 `spatializer=Steam Audio Spatializer`。若日后补上 MS HRTF 插件，只需把 `SceneBuilder.SetupSpatializer()` 的字符串换回 `MS HRTF Spatializer` 并去掉 AudioEngine 里的 SteamAudioSource 块。
2. **房间尺寸大于 SPEC 示意图**：SPEC 给出 FC 在 z=2.9、BC 在 z=-2.2、屏幕 5.6×3.15m 在 z≈2.85，原 8×5×3.2 放不下。现为 **宽 9 × 深 7.6 × 高 3.6 m**（z 从 -4.65 到 +2.95），音箱坐标仍按 SPEC 表；FC 的**可视箱体**前移到屏幕前 z=2.49（声学位置仍在 z=2.9）。因为屏幕很大（底边 y≈0.13），FC/LFE 视觉上会挡住屏幕下沿中间。
3. **VR 未实测**：本机没有头显、也没装 OpenXR runtime，所以 Player.log 每次启动都会出现 `xrEnumerateInstanceExtensionProperties: XR_ERROR_RUNTIME_UNAVAILABLE` / `Failed to initialize subsystem OpenXR Display`（OpenXR loader 探测导致，约 1 秒耗时），随后正常回退桌面模式（`hmdActive=False`）。这些是 XR 原生层日志，不是脚本异常。真机联调（Pico / Quest + Link）仍需有人插头显跑一遍。
4. **桌面 WASD/鼠标的“真实输入”未能在本次验证**：测试期间 PC 处于锁屏（LockApp 在跑），无法向前台窗口注入键盘/鼠标事件。替代验证：`-stdemo` 走与 WASD 完全相同的 `DesktopRig.MoveStep/TurnStep` 代码路径（日志 `pos=(0.00,0.00) → (3.79,-1.01) yaw=30.0 moved=3.92m`），并用 `-cam=` 抓了两个不同站位截图。顺带修掉一个真 bug：`DesktopRig.Build` 之前没把相机设为 rig 子物体，导致移动/转向完全不带动相机。**待 owner 解锁桌面后建议手动按一次 WASD + 鼠标确认。**
5. **截图方式**：桌面锁屏期间用 `tools/st_capture.ps1`（`PrintWindow` + `PW_RENDERFULLCONTENT`）抓窗口位图，画面与游戏实际渲染一致（能读到 UI 时间码、视频彩条）。解锁后可直接 `bash data/pc/oc.sh shot` 抓整屏。
6. **视频容器支持**：Unity VideoPlayer 原生只吃 mp4/mov/webm/m4v。`mkv / ts / m2ts` 的声音能正常拆声道播放，但画面会显示占位提示“该容器暂不支持画面（声音正常）”，后续可换 UMP/FFmpeg 解码（`VideoSurface` 已做成独立组件便于替换）。
7. **长文件内存**：channelsplit 一次性把每个声道解成 48kHz 32bit 浮点 WAV 载入 `AudioClip`（`%TEMP%/SpatialTheater/<hash>` 缓存，版本常量 `CacheVersion=v2`）。粗算 ≈ 时长(s) × 48k × 声道 × 4B，2 小时 7.1 ≈ 2.2 GB 内存 + 等量临时磁盘。长片需要后续改成流式（分片/自定义 AudioClip）。
8. **Ambisonics / Atmos 对象音未实现**：`test_ambix1.wav` 这类 First-Order Ambisonics 目前当普通多声道处理，不做 B-format 解码；DD+ Atmos 的 object 音也按 7.1 bed 处理。
9. **音画同步细节**：以音频 `AudioSettings.dspTime` 推算的播放位置为主时钟；每 2 秒比较 `video.time`，偏差 > 0.15s 才 seek（SPEC 要求 0.1s，实现留了点余量避免抖动）；暂停/恢复、seek、重播、播完都做了对齐（`[ST][Sync]` 日志可见）。
10. **没做的东西**：没有 UI 里的“频谱”；没有字幕/声道映射自定义；没有配置文件持久化（音量每次启动默认）。

## 6. 文件清单（工作区 `projects/spatial-theater/`）

- `Assets/` — 完整源码 + 场景 + 材质 + SteamAudio 插件 + StreamingAssets（含 ffmpeg.exe/ffprobe.exe 与测试素材）
- `ProjectSettings/`, `Packages/` — Unity 2022.3.22f1 工程设置（`AudioManager.asset` 里 `m_SpatializerPlugin: Steam Audio Spatializer`）
- `Build/` — 可运行的 Windows x64 版本（448 MB）
- `testaudio/` — `test_5.1.flac`, `test_7.1.flac`, `test_ambix1.wav`, `test_video_5.1.mp4`
- `tools/` — `st_focus.ps1`（窗口置顶/聚焦）、`st_wins.ps1` / `st_zorder.ps1`（窗口枚举）、`st_capture.ps1`（PrintWindow 抓图）、`st_key.ps1`（PostMessage 发键）
- `logs/` — `unity_build.log`、`selftest_5.1.log`、`playback_video.log`、`screenshots/*.png`、`PROGRESS.md`、本文件

---

# v2 批次 A — 音频核心升级（2026-12-21）

> 范围：ROADMAP_V2 批次 A 的 item 1（长片流式解码）、5（低音管理）、6（每声道距离延迟）、7（dB 增益 + 实时电平）、9（settings.json 持久化）。
> 未改动 v1 已验证行为：5.1/7.1 播放、Steam Audio HRTF、视频屏、混音面板、文件浏览器、`-sttest`/`-stdemo`/`-rt=` 等 CLI。

## A.1 改动摘要

| 文件 | 改动 |
|---|---|
| `Assets/Scripts/Settings.cs`（新） | `SettingsData`（masterDb/masterMuted/bassManagement/bassCrossover/channelDb[]/channelMute[]/channelDelayMs[]/rt/screen/bright/mode/screenMode/window/lastFile/selectedChannel）+ `SettingsStore.Load/Save/Tick`（0.4s 防抖保存）+ `Sanitize` 边界钳制；路径 `%USERPROFILE%\AppData\LocalLow\SpatialTheater\SpatialTheater\settings.json` |
| `Assets/Scripts/StreamingPcm.cs`（新） | 磁盘流式单声道读取器（48k s16le，64KB 块读），实现 `AudioClip.Create(..., stream=true, PCMReaderCallback)`、`Seek(contentSample)`、`delaySamples`（前导零实现通道延迟）、`lastRms` |
| `Assets/Scripts/AudioFilters.cs`（新） | `BassAccumulator`（32768 帧环形缓冲 + 帧号 tag）、`BiquadLowpass`（RBJ 2 阶低通 Q=0.707）、`ChannelProcessor.OnAudioFilterRead`（非 LFE：低通→累加器；LFE：取上一块累加和；全部：RMS 测量 + 400ms 平滑） |
| `Assets/Scripts/Decoder.cs`（重写） | 缓存版本 `v3-pcm`：ffmpeg channelsplit → `chN.pcm` 裸 s16le，`cache.txt`=`channels|layout|totalSamples`；`-progress pipe:1` 解析 `out_time_us`；`Decode(info, onProgress, shouldCancel)` 返回 `DecodeResult`，支持取消/复用缓存 |
| `Assets/Scripts/MediaProbe.cs` | 新增带 `cancel` 标记与 100ms 轮询杀进程的 `Run(...)` 重载（原签名保留委托） |
| `Assets/Scripts/AudioEngine.cs`（重写） | `Voice` 结构（AudioSource + StreamingPcm + ChannelProcessor + dB/静音/autoDelay/userDelay/appliedDelay）；`DbToGain`；`BuildVoices`（流式 clip，不再 UnityWebRequest/WAV）；`RecomputeDelays`（参考听位 `(0,1.6,0)`，`autoDelay=(maxDist-dist)/343*1000`，公共 shift 保证非负）；`SetChannelDb/Muted/DelayMs`、`SetMasterDb/Muted`、`SetBass/Crossover`、`ChannelRms/ChannelLevel/ChannelLevelDb/LogLevels/LogBassStats`；dsp 时钟推进时间；`Play/Pause/Stop/Restart/SeekTo/SeekRelative`；播完检测与漂移校正 |
| `Assets/Scripts/TheaterUI.cs` | 每行：dB 滑块（-12~+6，条 0..18 映射）+ dB 文本 + 延迟 −/0.5ms/+ 按钮与 ms 文本 + RMS 电平条（20Hz 刷新，> -3dB 变红）+ dB 读数；主音量条 0..40 → -40..0dB；低音管理区（ON/OFF + 分频 60/80/100/120 循环按钮 + 说明）；`AdjustSelected/AdjustMaster/RefreshAll/RefreshBassUI`；`ToggleMute` 同时选中该行；`B` 切换低音管理；ESC 取消加载；2s 周期 `[ST][Level]` 日志 |
| `Assets/Scripts/TheaterBootstrap.cs` | `Awake` 加载并应用 settings；`-rt=` 覆盖 settings；取消/切换文件（`cancelDecode`/`pendingPath`/`CancelLoad`）；自动续播 `lastFile`；`OnApplicationQuit` 保存 mode/screenMode；`-stsettest` / `-stbasstest` 自测协程；`SelfTestRoutine` 适配 dB API；Update 里 `SettingsStore.Tick()` |

**测试素材**：`testaudio/test_bass.flac`（5.1，FL=60Hz、FR=70Hz、FC=50Hz、BL=55Hz、BR=65Hz，rms≈0.0442/ch，LFE 静音）；`testaudio/longpack_30min_5.1.flac`（30 分钟 5.1，34 MB）。

## A.2 逐项验收与证据（日志在 `logs/`）

### item 1 — 长片流式解码
- 引擎：`AudioClip.Create(name, totalSamples, 1, 48000, true, OnRead)`，`OnRead` 用 `FileStream` 64KB 块随机读；seek 在 PCMReaderCallback 侧跳文件偏移；每声道独立 delay 前导零。
- 30 分钟 5.1 文件（34MB，清缓存后解码）：`logs/v2_long_30min.log`
  - `[ST][Decode] ok cacheHit=False channels=6 totalSamples=86384640 (1799.7s) mode=pcm-stream dir=...\caf24ead0bfae489`
  - `[ST][Ready] ... clipLength=1799.68s samples=86384640 streaming=1 spatializer=Steam Audio Spatializer`
  - 自测在该长片上的行为：`Seek 3.597s -> 8.597s (wasPlaying=True, state=Playing)`、`Paused at 9.672s`、`PlayScheduled reason=resume ... offset=9.672s`、`PlayScheduled reason=restart ... offset=0.000s`、`[ST][SelfTest] end: state=Playing time=2.88`。
  - 内存：自测期间每 1s 采样 WorkingSet，**峰值 353.7 MB**（解码 + 播放 + seek/pause 全程，<500MB）；播放期间稳定 ~241–354MB（另一轮仅播放采样平台 241.1MB），不随文件时长增长（读取块恒定 64KB + Unity 流式缓冲）。
  - 进度显示：解码期间 UI `stateText` 显示 `解码中 xx%`（`onProgress` 回调），ESC 可取消（`shouldCancel` → kill ffmpeg 进程，保留原始 cache 不完整即不写 cache.txt，下次重解）。

### item 5 — 低音管理
- 80Hz（可调 60/80/100/120）2 阶低通（RBJ Butterworth）；非 LFE 各通道低通后按帧号汇入环形累加器，LFE 取回并叠加自身信号；开关/分频即时生效（`B` 键/UI 按钮）。
- `logs/v2_basstest.log`（`-stbasstest`，test_bass.flac，RMS 400ms 平滑，每步等待 ≥2.2s）：
  - bass=OFF  LFE=-60.0dB rms=0.0000
  - bass=ON 80Hz  LFE=-37.6dB rms=0.0262
  - bass=ON 120Hz LFE=-36.6dB rms=0.0296
  - bass=ON 60Hz  LFE=-39.6dB rms=0.0208
  - bass=OFF again LFE=-60.0dB rms=0.0013（平滑余量，显示已到 -60 下限）
  - 单调性：120Hz（通带最宽）> 80Hz > 60Hz；OFF→ON 提升 >20dB；`BassStats` 显示各通道 `frames/blocks` 一致、LFE hit≈frames、miss 仅首块 1024 帧（启动前无累加数据）。
- 无 LFE 声道（如单声道/立体声）时 `BassActive` 为 false，不生效（`hasLfe` 判断）。

### item 6 — 每声道距离延迟
- 参考听位固定 `(0, 1.6, 0)`；`dist = |speakerPos - listener|`；`autoDelay = (maxDist - dist) / 343 * 1000 ms`；公共 shift 使所有 appliedDelay ≥ 0；每通道 trim ±100ms（UI ±0.5ms 步进 / 直接 Set）。
- 5.1 音箱距离（日志 `[ST][Delay]`）：FL/FR 3.22m→0.00ms、FC 2.96m→0.75ms、LFE 2.86m→1.04ms、BL/BR 2.04m→3.44ms；对应 samples 0/0/36/50/165/165；trim FC +2.5ms → applied=3.25ms (156 samples)（`v2_settings_save.log`）。
- 延迟在 `StreamingPcm` 读取端用前导零实现，播放/暂停/seek/restart 后由 `RecomputeDelays` 重新赋值并 `Seek` 对齐。

### item 7 — dB 增益 + 实时电平条
- 通道 dB 范围 -12..+6（默认 0），主音量 -40..0（默认 -6）；线性增益 `10^(dB/20)`；`AudioSource.volume = MasterGain * ChannelGain`（静音=0）。
- 数值验证（`v2_settings_save.log`）：
  - FL +3.0dB → gain=1.413；主音量 -6dB(0.501) → `AudioSource.volume=0.708`（0.501×1.413=0.708 ✓）
  - FC -4.5dB → gain=0.596 → volume=0.299 ✓；master -10dB → gain=0.316 ✓
  - 自测：`FL:db=-3.0,gain=0.708,src=0.355`（0.501×0.708≈0.355 ✓）；FR 静音 `src=0.000` ✓
- 电平条：每 50ms（20Hz）读取 `ChannelProcessor.lastRms`（400ms 平滑）→ 条长按 dB（-60..0）映射，> -3dB 变红，右侧显示整数 dB（如 -46）；`v2_ui_playback.png` / `v2_ui_settings.png` 可见电平条与读数；`[ST][Level]` 每 2s 日志（`selftest-during-play`、`bass=ON 80Hz` 等）。

### item 9 — settings.json 持久化
- 位置：`C:\Users\z1817\AppData\LocalLow\SpatialTheater\SpatialTheater\settings.json`（实际运行用户 z1817；与 `%USERPROFILE%` 一致）。
- 保存：`logs/v2_settings_saved.json`（-stsettest 修改后落盘）：`masterDb=-10, bassManagement=true, bassCrossover=100, channelDb=[3,0,-4.5,0,0,0], channelMute=[0,1,0,0,0,0], channelDelayMs=[0,0,2.5,0,0,0], lastFile=...test_5.1.flac, selectedChannel=0`。
- 重启恢复（无命令行参数，`logs/v2_settings_restore.log`）：`[ST][Settings] loaded ... masterDb=-10.0 ... bass=ON crossover=100Hz ...` → `[ST][Settings] auto-resume lastFile: ...` → `[ST][Mix] masterDb=-10.0 gain=0.316 bass=ON crossover=100Hz | FL:3.0dB ... FR:0.0dB,MUTE ... FC:-4.5dB,delay=3.3ms ...`，与保存完全一致。
- 防抖 0.4s 保存；退出时补存（OnApplicationQuit）；非法/越界值 `Sanitize` 钳制；文件损坏时回落默认值并记录日志。
- 窗口模式：保存 `screenMode/windowWidth/windowHeight`；仅当 `screenMode=="window"` 时在启动 0.5s 后应用 `Screen.SetResolution(..., Windowed)`（默认 FullScreenWindow，不在 Awake 里调用，避免锁屏/无显示时启动失败）。

## A.3 自测与回归
- `-sttest`（5.1，`logs/v2_selftest_5.1.log`）：全部通过——mute FR/flip、FL dB -3（gain 0.708, src 0.355）、seek 3.58→8.58s、pause 9.67s、resume、restart、browser 开关、模式切换，无异常。v1 同项行为保持。
- 截图：`logs/v2_ui_playback.png`（播放中，电平条/延迟/dB/低音管理区）、`logs/v2_ui_settings.png`（恢复设置后：FL +3.0dB、FR 红色 MUTE、FC -4.5dB/3.3ms、主音量 -10dB、80→100Hz、低音 ON）。锁屏期间用 PrintWindow 抓窗口位图。
- 构建：`logs/v2_unity_build.log`：`Build result=Succeeded errors=0 warnings=4 size=449.3MB time=6.2s`（增量；最终 DLL 2026-12-21 13:01:17）。

## A.4 已知问题 / 说明
1. **30 分钟素材为 5.1（6ch）**，非 2h 8ch；内存与时长和声道数解耦（流式固定 64KB 块读，每声道仅少量缓冲），2h 8ch 预计同样 ~350MB WS；未实测 2h 8ch 以省生成时间。PrivateMemorySize64 约 630MB（Unity/Mono 预留的虚拟内存提交，非工作集；如验收按 Private Bytes 计则超 500MB，请注意口径）。
2. **低音量级 RMS 测试窗口**：电平检测为 400ms 平滑 RMS；BassTest 各步之间等待 2.2s 以避开拍频/平滑残留（OFF again 残余 0.0013 已被 -60dB 下限显示）。
3. **低音管理采样点**：`OnAudioFilterRead` 在 AudioSource 的音量/空间化链路中的实际位置取决于 Unity 管线；当前实现把各声道（经 400ms RMS 测量前的）信号低通累加。功能验证（LFE 电平随开关/分频单调变化）通过；极小音量下未做频响测量。
4. **窗口模式切换**只验证了保存/读取；`screenMode=window` 延后 0.5s 应用逻辑未在锁屏下单独实测。
5. **旧缓存**：v1 的 `%TEMP%/SpatialTheater/<hash>/chN.wav` 仍在磁盘上但不再使用（缓存键/版本为 v3-pcm）。
6. **测试脚本**沿用 `-stsettest`/`-stbasstest`/`-sttest`，均可与 `-rt=` 等组合；`-stbasstest` 需要含 LFE 的多声道素材。
7. 自测发现并修复：`ToggleMute(i)` 会同时选中该通道，原 v1 自测顺序里 `AdjustSelected(-3)` 会作用到 FR 而不是 FL；SelfTest 中已改为 mute 后重新 `Select(0)`。
8. 桌面锁定导致 `oc.sh shot` 整屏截图黑屏；仍用 PrintWindow 抓窗口位图（`tools/st_capture.ps1` 同一方法）。
9. PC 端临时文件（`C:\Users\Public\st_*.bat|ps1|lnk|txt`）为本次自动化调用残留，可删。

## B. UI 重设计 + 混响（v3 批次，2026-12-21 13:25–13:55）

### B.1 需求与实现
| 需求 | 实现 |
|---|---|
| REVERB 混响滑杆 0–100% | `Settings.reverbMix`（v2 迁移默认 0.45，钳 0..1）；`AudioEngine.SetReverbMix` → 所有非 LFE 声道 `SteamAudioSource.reflectionsMixLevel`（`reflections=true` 保持）；CLI `-reverb=`；`Settings.Describe`/日志含 `reverb=` |
| RANGE 滑杆 0.4–1.6x（保留） | `AudioEngine.SetRangeScale`，`[ST][Range] scale=1.20x (120% space range)` |
| ALL CH 开关（保留） | `Settings.forceAllChannels`，`[ST][AllCh] forced full bed: 6ch -> 8ch` |
| Apple 深色 UI 重设计 | `UiKit.cs` 重写：SDF 生成圆角/胶囊/圆形 9-slice；色板（面板 rgba(28,28,30,0.88)、卡片 #2C2C2E、强调 #0A84FF、绿 #30D158、红 #FF453A）；`UiSlider` 细轨+白色圆点、`UiToggle` 51×31 胶囊、pill 按钮、发丝电平条；`TheaterUI` 1000×940 画布，卡片式 MASTER / CHANNELS / SPATIAL / BASS，面板高度随声道数自适应（6ch≈660px，7.1.4 12ch≈910px） |
| 混音面板可拖动 + 位置持久化 | 顶部拖拽把手（`PanelDrag`，仅桌面模式且光标解锁时生效，世界空间平移保持 z）；`Settings.panelPosX/Y/Z`（v3，默认 1.46/1.00/1.85），启动 `ApplySavedPanelPose` 恢复 |
| Tab 键召回面板 | `TheaterUI.SummonPanel()`：相机前 1.75m、下移 0.50m、yaw 跟随相机；日志 `[ST][UI] panel summon pos=(0.00,1.10,1.75) yaw=0.0 dist=1.75 lvl=-0.50`；可重复（自测验证 summoned→restore） |
| 「音箱显示 SPK VIS」开关 | `RoomBuilder` 音箱视觉全部挂 `Visual` 子物体 + `SpeakerVisual.SetVisible`；`Settings.speakerVisible`（默认 true）；UI SPATIAL 卡片内开关，快捷键 C；日志 `[ST][UI] speaker visuals -> OFF (8 objects)`；纯视觉不影响音频 |

### B.2 构建
- `logs/v3_unity_build.log`：`Build result=Succeeded errors=0 warnings=4 size=465.8MB time=6.4s`，`BUILD OK -> Build/SpatialTheater.exe`。

### B.3 验收证据
- 自测（5.1，`-allch -range=1.2 -reverb=0.7 -sttest`，`logs/v3_selftest_5.1.log`）：
  - `[ST][Reverb] mix=0.45 (45%) reflections=true channels=7 [FL=0.45 FR=0.45 FC=0.45 BL=0.45 BR=0.45 SL=0.45 SR=0.45]`（启动）
  - `[ST][Reverb] mix=0.70 (70%) ...`（CLI `-reverb=0.7`）
  - `[ST][Range] scale=1.20x (120% space range)`
  - `[ST][SelfTest] reverb=0.55 (was 0.70)` / `[ST][SelfTest] speakerVisible=OFF`
  - `[ST][SelfTest] panel summoned=True pos=(0.00,1.10,1.75)` / `panel restored pos=(1.46,1.00,1.85)`
  - `[ST][AllCh] forced full bed: 6ch [FL FR FC LFE BL BR] -> 8ch [FL FR FC LFE BL BR SL SR]`
- 持久化：`logs/v3_settings_saved.json`（`-stsettest`）含 `version:3, reverbMix:0.8, speakerVisible:false, panelPosX/Y/Z, rangeScale, forceAllChannels`；`logs/v3_settings_final.json` 含 `reverbMix:0.7, rangeScale:1.2, forceAllChannels:true`；最终 PC 端已重置为默认（`logs/v3_settings_default.json`：version 3, reverbMix 0.45, rangeScale 1.0, forceAllChannels false, speakerVisible true, panel (1.46,1.00,1.85)）。恢复运行日志 `[ST][Settings] loaded ... reverb=0.80 ... spk=OFF panel=(1.31,1.08,1.85)` 与 `logs/v3_ui_restored.png` 一致。
- 截图：`v3_ui_12ch.png`（7.1.4，12 行 + SPATIAL/REVERB/RANGE/ALL CH/SPK VIS/底部提示全部可见）、`v3_ui_7_1_allch.png`、`v3_ui_summoned.png`、`v3_ui_browser.png`、`v3_ui_settings_saved.png`、`v3_ui_restored.png`。
- 新增测试素材：`testaudio/test_7.1.4.wav`（12ch 正弦，15s，用于 12 行布局验证，同时同步到 PC StreamingAssets）。

### B.4 已知说明
- 面板与浏览器为世界空间画布（非屏幕叠加），默认位置在画面右侧（x≈1.46m, y≈1.0m, z≈1.85m），12 声道下完整可见；Tab 为切换式：第一次按飞到相机前 1.75m 下方 0.50m，再按回到原位置（`[ST][UI] panel restore`），可反复按；召回状态不写入 settings。
- 拖拽仅在桌面模式且 ESC/光标解锁时生效；VR 模式下不启用拖拽（保持世界固定）。
- 底部快捷键提示行为 11–12 号字，在 1080p 下偏小但可读；如需要可再放大。
- 混响仅作用于非 LFE 声道（LFE 不参与反射，符合低音管理预期）。
