# PROGRESS — SpatialTheater

（按时间顺序，每行一个里程碑；时间 = NAS 本地时间 Asia/Shanghai）

- 11:20 读取 SPEC.md 追加需求（前墙视频屏幕 / VideoSurface / 音画同步 / 视频扩展名）与 PLAN/SCHEMA，确认 ffmpeg/ffprobe、testaudio 素材就位。
- 11:24 在 NAS 生成 `testaudio/test_video_5.1.mp4`（1280×720 30fps 10s testsrc2 + 红顶条/绿左条 + 5.1 AAC），并同步到 PC `StreamingAssets/Audio/`。
- 11:26 调大房间（9×7.6×3.6m）以容纳 5.6×3.15m 屏幕；新增 `VideoSurface.cs`（VideoPlayer 封装 + RenderTexture + 静音）与 `ScreenSurface.cs`（屏幕 Quad + 占位文字）；TheaterBootstrap 增加 `-rt=WxH` 与 1–2s 周期 A/V 校正。
- 11:30 首次 `BuildWindows`：修掉 `ScreenSurface` 编译竞态、OpenXR Interaction Profile 校验失败（启用 6 个 feature），构建成功（0 error）。
- 11:32 首次运行：Player.log 出现两个 NullReferenceException —
  ① `SteamAudioManager.AutoInitialize`（缺 `SteamAudioSettings.asset`，SOFAFiles 为 null）
  ② `TheaterUI.BuildBrowser`（`UiKit.Button` 空文本时不创建 Label 子物体）
  两者均已修复（SceneBuilder 生成 SteamAudioSettings 资产；Button 始终建 Label）。
- 11:36 截图链路排障：桌面被锁屏（LockApp 运行，副屏截图是锁屏画面），改用 `PrintWindow(PW_RENDERFULLCONTENT)` 抓窗口位图（`tools/st_capture.ps1`），可在锁屏状态下继续验证画面。
- 11:42 发现 `AudioSettings.GetSpatializerPluginName()` 返回空：确认本机 Unity 2022.3.22f1c1 安装里没有 `AudioPluginMSHRTF.dll`（Editor\Data 与 UnityPlayer.dll 均无此插件）。改用工程自带 Steam Audio：`m_SpatializerPlugin = "Steam Audio Spatializer"` + 每声道 `SteamAudioSource`（directBinaural、Bilinear HRTF、曲线距离衰减、实时反射）+ 相机 `SteamAudioListener` + 房间六面 `SteamAudioGeometry`（Carpet/Plaster）。
- 11:46 构建通过；Player.log: `spatializer=Steam Audio Spatializer`，无异常，无 Steam Audio 警告。
- 11:47 视频链路验证：`test_video_5.1.mp4` → probe aac 5.1、channelsplit 6 声道、VideoPlayer 3840×2160 RenderTexture、`[ST][Sync] diff=-0.03…+0.04s`；截图为彩条测试画面。
- 11:48 UI 调整：混音台/浏览器移到视野右下（不再挡屏幕中心），屏幕占位字号缩小，灯光/环境光提亮，窗口改 1920×1080 FullScreenWindow。
- 11:50 `-rt=4096x2048 -sttest` 全流程自测（7.1）：静音/音量/seek/pause/resume/restart/主静音/模式切换/文件浏览器全部有日志且数值正确。
- 11:52 发现桌面模式移动无效：`DesktopRig.Build` 未把相机设为 rig 子物体（rig 移动了但相机没跟）。已修复 `cam.transform.SetParent(transform,false)`。
- 11:54 `-stdemo`（与 WASD 共用 MoveStep/TurnStep）验证：pos (0,0)→(3.79,-1.01)，yaw 30°，截图确认视角变化；另用 `-cam=x,z,yaw,pitch` 抓了中心/侧移两张视角图。
- 11:56 Build（448MB）与源码（Assets/ProjectSettings/Packages）同步回工作区；日志与截图归档到 `logs/`。

## v2 批次 A（音频核心升级，12:15–13:10）
- 12:20 读 ROADMAP_V2 / v1 报告 / 全部脚本；新增 `Settings.cs`、`StreamingPcm.cs`、`AudioFilters.cs`，重写 `Decoder.cs`（v3-pcm：ffmpeg channelsplit → chN.pcm 裸 s16le + `cache.txt=channels|layout|totalSamples`，`-progress pipe:1` 进度、可取消）与 `AudioEngine.cs`（流式 `AudioClip.Create(stream=true)`、-12~+6dB 通道增益、-40~0dB 主音量、距离延迟+trim、低音管理、RMS 电平）；`MediaProbe.Run` 加可取消重载；`TheaterUI` 加 dB/延迟/电平条/低音管理面板；`TheaterBootstrap` 接入设置加载/保存、自动续播 lastFile、`-stsettest`/`-stbasstest`。
- 12:24 生成测试素材：`testaudio/test_bass.flac`（5.1，非 LFE 五声道 50/55/60/65/70Hz 正弦，LFE 静音）与 `testaudio/longpack_30min_5.1.flac`（30 分钟 5.1，34MB，-stream_loop）。
- 12:30–12:50 Unity 批处理构建 3 次修编译错误（Row.meterFill 类型、meterImg 颜色、移除未用变量），最终 0 error / 4 warnings。
- 12:51 运行排查：SSH（session 0）直接起 exe 在锁屏桌面不能切分辨率（日志停在 `Screen: DX11 could not switch resolution`）；改为通过 session-1 的 oc agent 启动；且发现 exe 实际以控制台用户 **z1817** 运行，Player.log / settings.json 在 `C:\Users\z1817\AppData\LocalLow\...`（v1 同样）。另外用 bat 启动会在 cmd 退出时连带杀死 exe，改用 `.lnk` 启动即稳定。
- 12:52 修复 `TheaterBootstrap.Awake` 里 `Screen.SetResolution` 导致启动崩溃：仅在 settings.screenMode=="window" 时延迟 0.5s 应用；默认 FullScreenWindow 不再调用。
- 12:53 `-stsettest` 通过：dB/延迟/低音/主音量修改并写入 settings.json；重启（无参数）日志 `[ST][Settings] loaded ...` + `auto-resume lastFile`，`[ST][Mix]` 数值与保存一致。
- 12:57 修正低音管理：原用 `AudioSettings.dspTime` 帧号跨 AudioSource 对齐会产生部分失配（LFE 仅取到部分声道）；改为每声道累计处理帧计数（`bassEpoch` 在 Seek/Restart/BuildVoices 时重置），LFE 取自己上一块帧；复测 80/120/60Hz 单调（120 > 80 > 60），BassStats 各声道 frames/blocks 完全一致。
- 13:00 电平测量加 400ms 指数平滑（UI 20Hz 刷新更稳，测试可复现）；`-sttest` 修正 `ToggleMute` 会切换选中通道导致 FL 改到 FR 的问题（测试里 mute 后重新 Select(0)），全套自测（mute/dB/seek/pause/play/restart/browser）通过；混音面板整体左移 0.10m 避免右缘贴边。
- 13:04 30 分钟长文件流式测试（`longpack_30min_5.1.flac`，1799.68s，86,384,640 samples/ch）：解码 1GB PCM 缓存 + 流式播放，`streaming=1`，seek 3.597→8.597s / pause 9.672s / resume / restart 全部正常；WorkingSet 峰值 353.7 MB（<500MB，采样 46s 覆盖解码+播放+自测）。
- 13:07 最终 `-stbasstest`：OFF LFE=-60.0dB → ON 80Hz -37.6dB → 120Hz -36.6dB → 60Hz -39.6dB → OFF -60.0dB；BassStats hit/miss 正常。
- 13:08 截图（PrintWindow）：`logs/v2_ui_playback.png`、`logs/v2_ui_settings.png`，面板完整（dB/延迟/电平条/低音管理/说明行可见），无异常。
- 13:10 源码/变更后的 Build 文件/日志同步回工作区；更新本文件与 BUILD_REPORT.md（「v2 批次 A」章节）。

## v3 批次（UI 重设计 + 混响 + 面板交互，13:25–13:55）
- 13:25 `Settings.cs` v2：新增 `reverbMix`（默认 0.45，0..1），旧 settings.json 迁移；`AudioEngine` 增加 `reverbMix`/`SetReverbMix`/`ApplyReverb`，所有非 LFE 声道 `SteamAudioSource.reflectionsMixLevel` 生效；CLI `-reverb=`；`TheaterUI` 增加 REVERB 滑杆（0–100%）与 RANGE 滑杆（0.4–1.6x）、ALL CH 胶囊开关。
- 13:27 新增 UI 规范 `UI_SPEC.md`（Apple 深色玻璃风格）；重写 `UiKit.cs`（SDF 生成 9-slice 圆角/胶囊/圆形 Sprite、`UiSlider`、`UiToggle` 胶囊开关、pill 按钮）与 `TheaterUI.cs`（1000×940 画布，卡片/分割线/发丝电平条/圆点滑块；面板高度随声道数自适应：6ch≈660px、12ch≈910px 全部可见）。
- 13:30 `TheaterBootstrap` 增加 `-reverb=`、`-summon`，自测加入 reverb 往返（0.90→0.75→0.90）与面板召回/恢复。
- 13:35 新增需求：① 面板顶部拖拽把手（`PanelDrag`，仅桌面解锁光标时，世界空间移动并保持深度），位置存入 `Settings.panelPosX/Y/Z`（v3）并恢复；② Tab 键（或 `-summon`）`SummonPanel()` 召回到相机前 1.75m、下移 0.50m、面朝相机，日志 `[ST][UI] panel summon pos=(0.00,1.10,1.75) yaw=0.0 dist=1.75 lvl=-0.50`，再按一次 Tab 回到原位（可反复切换）；③ `RoomBuilder` 所有音箱视觉挂到 `Visual` 子物体（`SpeakerVisual.SetVisible`），UI 增加「音箱显示 SPK VIS」开关（默认开，快捷键 C），日志 `[ST][UI] speaker visuals -> ON/OFF (N objects)`，持久化 `speakerVisible`。
- 13:40 发现 12 声道（7.1.4）时面板底部超出屏幕，默认面板位置上移 y 0.86→1.00 后 `logs/v3_ui_12ch.png` 全部 12 行 + SPATIAL/BASS + 底部提示行完整可见；`build.log` 构建 `Succeeded errors=0 warnings=4 size=465.8MB`。
- 13:45 验证：`test_5.1.flac -allch -range=1.2 -reverb=0.7 -sttest` → `[ST][AllCh] forced full bed: 6ch -> 8ch`、`[ST][Reverb] mix=0.45/0.70/0.55 reflections=true channels=7 [FL=...]`、`[ST][Range] scale=1.20x`、`[ST][SelfTest] reverb=0.55 (was 0.70)`、`speakerVisible=OFF/ON`、`panel summoned=True pos=(0.00,1.10,1.75)`、`panel restored pos=(1.46,1.00,1.85)`（`logs/v3_selftest_5.1.log`）。
- 13:47 `-stsettest`：保存 `reverbMix=0.80, speakerVisible=false, panel=(1.31,1.08,1.85), rangeScale, forceAllChannels`（`logs/v3_settings_saved.json`、`logs/v3_settest.log`）；重启无参数自动恢复一致（`logs/v3_settings_restore.log`、`logs/v3_ui_restored.png`：音箱隐藏、面板移位、REVERB 80%）。
- 13:50 截图归档：`v3_ui_12ch.png`（12 声道）、`v3_ui_7_1_allch.png`（8 声道）、`v3_ui_summoned.png`（Tab 召回）、`v3_ui_browser.png`（文件浏览器）、`v3_ui_settings_saved.png`。
- 13:53 源码、Build（467MB，含 test_7.1.4.wav）与日志同步回工作区；`logs/v3_settings_final.json` 为最终 settings.json（含 reverbMix/rangeScale/forceAllChannels/speakerVisible/panelPos）。
- 13:47 owner 反馈：全声道开启时缺少 4 个天空声道。修正 `AllChannelUpmix.cs`：全声道一律展开到完整 7.1.4（12 声道，含 TFL/TFR/TBL/TBR 四天空），源已达 12 声道或更宽（9.1.6）时保持原样；重新构建 Build OK（465.8MB）。

## v4 迭代（2026-12-21，owner 验收通过）
- 低音管理修复：LFE 汇总增益按参与声道数缩放（`1.5/N`）+ tanh 软限幅，解决全声道+低音管理低频叠加爆音。
- 全声道自动低音路由：`forceAllChannels` 开启时非 LFE 声道加 2 阶高通（跟随分频点），低频统一低通汇入 LFE（`AudioFilters.BiquadHighpass` / `AudioEngine.allChBassRouting`）。
- 播放进度条支持点击/拖动跳转（`UiSeekArea` → `engine.SeekTo`，`[ST][UI] seek bar -> ...`）。
- 文件浏览器：新增「用户」「磁盘」入口及磁盘列表（可用/总容量），根目录「上一级」回到磁盘列表。
- 每声道 dB 重置按钮（行内「重置」，归 0.0 dB 并持久化）。
- 音箱「跟随相机 FOLLOW」开关（`AudioEngine.followCamera` + `LateUpdate` 刚体跟随，关闭自动回世界坐标并持久化 `speakerFollowCamera`）。
- 音频管线升级为 **48 kHz / f32le（32-bit 浮点）** 中间缓存（Decoder/StreamingPcm/AllChannelUpmix 同步改为 4 字节浮点，缓存版本 `v4-pcmf32`）。
- 文件浏览器「网络/浏览…」改为后台线程调用 Windows 系统文件对话框（网络共享/任意文件夹，PowerShell + WinForms OpenFileDialog，UTF-8 输出修复中文路径乱码）；网络列表枚举改为后台线程（`NetShares`，含 SMB 445 端口兜底扫描）。
- 构建：`Build result=Succeeded errors=0 warnings=4 size=465.8MB`；最终安装包 `SpatialTheater_v4_win64.zip`（183MB，Build 467MB）。
- 工作区 `Build/` 已更新为 v4（旧版备份 `Build_prev_v3/`）。
- 追加：SPATIAL 卡片新增「窗口化 / 切到全屏」按钮（`Screen.SetResolution` + `screenMode` 持久化，`[ST][UI] screen mode -> ...`），重新构建并刷新 zip 与 NAS 副本。

## v5 海洋场景（2026-12-21 深夜）
- 移植 IanCadle/Ultra-Water（MIT）FFT 海洋到 Unity：`Assets/Resources/OceanFFT.compute`（InitH0/Evolve/FFT/Assemble，4 cascade × 256²，JONSWAP 谱、Stockham IFFT、jacobian 泡沫）、`Ocean.shader`（位移/斜率混合、Fresnel 天空反射、太阳高光、泡沫、雾）、`OceanSky.shader`。
- 新增 `OceanScene.cs`：海上露天平台（木甲板+栏杆+屏幕背板）、太阳光、FFT 每帧更新（16 次 IFFT dispatch）；`SetOcean(false)` 完整还原室内场景；音频/音箱坐标不动。
- `Settings.sceneMode`（theater|ocean）持久化；CLI `-scene=ocean|theater`；面板 SPATIAL 卡片新增「场景: 影院/海洋」按钮（并修正窗口化按钮与标题重叠，移到 x=206/310）。
- 验证：session1 启动 `-scene=ocean -noautoplay`，无异常，截图 `logs/ocean_01.png`（海面/白浪/蓝天/太阳/木平台正常，屏幕黑因未播）。

## v6 第三场景模式 window（2026-12-21 深夜）
- 新增场景模式 `window`：室内影院 + 落地玻璃幕墙 + 窗外 FFT 海景（保留房间声学）。
  - `OceanScene.cs` 重构为三态 `SetScene("theater"|"window"|"ocean")`（保留 `SetOcean(bool)` 兼容与 `isOcean`/`isWindow` 属性）；`sceneMode` 字段 + 日志 `[ST][Scene] <mode> mode=... room=... walls=... glass=... oceanMesh=...`。
  - window 模式下 Room 保持 active（所有 SteamAudioGeometry/音箱/听位坐标零改动），仅把 `WallLeft/WallRight/WallBack` 的 **MeshRenderer.enabled=false**（GameObject 不 SetActive），并用 `WindowFacade`（左右+后墙三面玻璃 + 金属竖框/横框/窗台）替代；海面网格复用现有 Ocean（window 时 y=-0.12 避免与地板 z-fight）、OceanSky 天空盒、OceanSun 方向光；室内 KeyLight 关闭、ScreenGlow/RoomLight 保留为 35% 补光；摄像机 clearFlags=Skybox、farClip=3000。
  - 新增 `Assets/Resources/WindowGlass.shader`（自定义透明玻璃：Blend SrcAlpha OneMinusSrcAlpha、ZWrite Off、Cull Off、Fresnel 天空反射/太阳高光）。⚠️ 初始用 Standard transparent（SetFloat("_Mode",3) 等）在打包版实际渲染为不透明，挡住海面；换自定义 shader 后正常。
  - 切回 theater 完整还原：墙体 renderer、KeyLight/补光强度、玻璃与海面隐藏、RenderSettings.skybox/ambient(Light)/fog、相机 clearFlags/backgroundColor/farClipPlane。
- `Settings.cs`：`sceneMode` 允许 `theater|window|ocean`，Sanitize 兼容旧值（非法回落 theater），Describe 已有 `scene=`。
- `TheaterBootstrap.cs`：CLI 增加 `-scene=window`；启动按 `sceneMode` 调 `SetScene` 并日志 `[ST][Scene] start scene=...`。
- `TheaterUI.cs`：SPATIAL 卡片「场景」按钮改为三态循环 影院→海景→海洋→影院，文字 `场景: 影院 / 场景: 海景 / 场景: 海洋`，按钮宽 108→112（x=306）；点击日志 `[ST][UI] scene -> <mode>`。
- 构建：`Build result=Succeeded errors=0 warnings=20(仅 XRRig CS0618) size=449.4MB`。
- 验证（session1 启动，PrintWindow 截图）：
  - `-scene=window` 日志 `[ST][Scene] window mode=window room=True walls=hidden glass=True oceanMesh=True`、`oceanRenderer=True/True/SpatialTheater/Ocean glassMat=SpatialTheater/WindowGlass`，无异常；截图 `logs/v6_window.png`（左落地玻璃+海面+蓝天+竖横框，室内地板/天花板/屏幕(播放视频)/面板可见）、`logs/v6_window_ui.png`（默认视角面板，按钮显示「场景: 海景」）。
  - 回归 `-scene=theater` → `logs/v6_theater.png`（左右后墙实体、无玻璃无海）；`-scene=ocean` → `logs/v6_ocean.png`（海面/天空/木平台正常）。
  - 持久化：theater 保存后无参数重启 `start scene=theater`；ocean 保存后无参数重启 `start scene=ocean`；`settings.json` sceneMode 正确。
- 打包：`SpatialTheater_v6_win64.zip`（182,532,160 B）；工作区 `Build/` 更新为 v6（旧版移入 `Build_prev_v5/`）；副本已放 `/vol2/1000/open ai 临时文件/SpatialTheater_v6_win64.zip`（644）。
- 遗留：UI 三态循环点击未做自动点击验证（桌面锁屏，oc agent 无法点），逻辑简单已评审；窗玻璃为简化菲涅尔玻璃无真实折射。

## v7 海面平静化 + 浪高滑杆（2026-12-22 00:30）
- 默认海况调低：windSpeed 9→6、windSwell 0.25→0.12、swellScale 0.7→0.35、swellSwell 1→0.6；choppiness 按浪高缩放；`Ocean.shader` 新增 `_WaveAmp`（位移/斜率统一缩放）。
- 新增 `Settings.waveHeight`（0.15–1.5，默认 0.55，持久化）；SPATIAL 卡片新行「浪高 WAVE」滑杆（SpatialH 160→198）；`OceanScene.SetWaveAmp`，日志 `[ST][Ocean] wave amp -> x.xx`。
- 构建 0 error；截图 `logs/v7_wave.png` 海面平稳无白浪（可拉滑杆调高）。

## v8 海面不越平台 + 沙滩（2026-12-22 00:50）
- 海水面整体下移到 y=-0.5（甲板/地板顶面 y=0），`Ocean.shader` 顶点阶段硬限制波峰 `wp.y <= -0.06`，任何浪高下都不会漫到平台/室内地面。
- 海洋场景平台后方新增沙滩（`BuildBeach`：沙色 Box 阶梯 44m 宽，向海面下沉，岸边两道泡沫线）；截图 `logs/v8_beach.png`。
- 打包 `SpatialTheater_v8_win64.zip`（确认 Build 后刷新 Build/ 与 /vol2/1000/open ai 临时文件/）。

## v9 真实沙滩（地形 + 可走动，2026-12-22 01:05）
- 去掉方块沙滩：新增 `Assets/Resources/Sand.shader`（程序化沙粒/风纹、湿沙带、动态岸线泡沫、Lambert+阴影+雾）。
- `OceanScene.BuildBeach`：200×180 网格地形（152m×84m），弧形海湾岸线（shoreZ(x) = -2 + 2.5*(0.5-0.5cos(0.06x)) + 0.6 sin(0.19x+0.5)），岸线向海侧缓坡 -0.55→0，内陆 3m 后缓丘沙丘，向两侧下弯；海面仍 -0.5，波峰上限 -0.06。
- 甲板后侧与沙滩平接：移除后背板 TrimBack 与后排栏杆柱；甲板前部伸入海面（栈桥）。
- 可走动：`OceanScene.Instance/GroundHeight(x,z)`（甲板 0，其余用 BeachHeight）；`DesktopRig` 在 ocean 模式放开边界 x±44 z-48..22，每帧贴地（eye 1.6），水深处(< -0.95)阻挡（约 0.45m 可涉水），切回室内恢复房间范围。
- 构建 0 error；截图 `logs/v9_beach.png`（甲板+沙滩+海岸线）、`logs/v9_front.png`（默认前视仍是海）。打包 `SpatialTheater_v9_win64.zip`。

## v10 浪高权重按离岸距离衰减（2026-12-22 01:10）
- `Ocean.shader` 新增 `ShoreAtten(xz)`：按与岸线（与 OceanScene.BeachShoreZ 相同公式）的离岸距离 offshore 做 smoothstep(0, 32m)，浪高系数从岸边 0.18 渐变到外海 1.0；顶点位移/水平位移/斜率法线都乘以 `_WaveAmp * ShoreAtten`。岸边基本平静、远处保持原默认浪况。
- 构建 0 error，截图 `logs/v10_beach.png` / `logs/v10_front.png`；打包 `SpatialTheater_v10_win64.zip`。

## v11 默认浪高 0.31 + 岸边水下陡降（2026-12-22 01:15）
- 默认 waveHeight 0.55→0.31（Settings/OceanScene/UI），owner 反馈 0.31 时海况正常。
- `BeachHeight` 水下段改为陡降：`h = -0.55 + d*0.9`（原 -0.9+d*0.06 太平），浪谷下探不再露出平滑海底沙滩；水线处保持 -0.55。
- 构建 0 error；打包 `SpatialTheater_v11_win64.zip`。

## v12 光遇风草地 + 树木（2026-12-22 01:25）
- `Sand.shader`：内陆离岸 >8.5m 起渐变为草地（_GrassA/_GrassB 双色 patch + fbm 斑块 + 细草纹理 + 随机小花点）；注意 GLSL 里变量名不能叫 `dot`（会遮蔽内建函数导致整片黑）。
- `OceanScene.BuildTrees`：26 棵程序化风格树（圆柱树干+3 个叠球树冠四色系）、90 个低矮草丛球，只分布在草地内陆（d 11–48m），材质 Standard 亮绿低光泽。
- 截图 `logs/v12_meadow.png`（沙滩→绿地过渡+树丛）；打包 `SpatialTheater_v12_win64.zip`。

## v13 光遇风立体草（2026-12-22 01:35）
- 新增 `Assets/Resources/Grass.shader`：逐片草叶网格（单 Mesh 45000 片，3 段折叶，每片 5 顶点/3 三角形），顶点阶段风摆（行进波 gust + 抖动 flutter，随 uv.y² 弯曲、压低保持叶长）、双面渲染、根深梢浅双色渐变、逐片色差 vertex color、wrap 光照 + 暖色背光透射，带雾。
- `OceanScene.BuildGrass`：草叶分布内陆地 d 8.2–46m，边缘概率/高度羽化（渐细渐矮融入沙面）；原有 90 个草丛球减到 50 并移远到 d≥13。
- 构建 0 error；截图 `logs/v13_grass.png`；打包 `SpatialTheater_v13_win64.zip`。

## v14 光遇草地 Mask 效果（2026-12-22 01:45）
- owner 发来 B 站《仿光遇草地中的Mask效果制作》(BV1xz421i78j)：用 3 张 Noise 图（可压成一张）合成 Mask，控制草的分布/稀疏。
- `Grass.shader` 实现程序化 Mask：`GrassMask(xz) = saturate(fbm3(p*0.075)*0.72 + fbm3(p*0.23)*0.28)`；用 `_MaskThreshold`(0.47) 做 smoothstep 密度裁切（稀疏处草沉入地下 3m 成秃斑），密度也控制草高与色偏（稀处偏黄干、密处深绿）。
- 构建 0 error；截图 `logs/v14_mask.png`；打包 `SpatialTheater_v14_win64.zip`。

## v15 草地装饰（花/石头）减少单调（2026-12-22 01:35）
- owner：不是草地质量问题，是场景太单调；可参考本地 Skyforge（D:\Skyforge / Steam 国际服 assets）。
- `OceanScene.BuildDecor`：1400 朵野花（单个合并 Mesh，5 色：白/黄/粉/薰衣草/浅蓝，十字花头，复用 Grass.shader 带风摆与 vertex color，忽略 mask 裁切）+ 26 块灰色圆石（压扁球体随机朝向，埋入草地）。
- 构建 0 error；截图 `logs/v15_decor.png`；打包 `SpatialTheater_v15_win64.zip`。

## v16 花改为萤火虫光点（2026-12-22 01:55）
- 移除十字花头，新增 `Assets/Resources/Firefly.shader`：相机朝向 billboard + 加色混合（Blend SrcAlpha One, ZWrite Off）、柔和径向衰减 core/halo、闪烁 twinkle（按粒子随机相位）。
- 顶点动画：与草同一套行进风浪公式（gust）叠加缓慢游走 + 上下浮动，随草地一起起伏漂移；420 个光点（暖黄/白/粉/薰衣草/浅青五色），单个合并 Mesh；石头保留。
- 构建 0 error；截图 `logs/v16_firefly.png`；打包 `SpatialTheater_v16_win64.zip`。

## v17 Apple 毛玻璃面板（2026-12-22 01:40）
- 新增 `Assets/Resources/GlassUI.shader`（UGUI 材质）：GrabPass 抓屏 + 8 向双环高斯模糊（_Blur=26）+ 边缘透镜折射（圆角 SDF，_Refraction=0.030/_Edge=40 加噪声扰动）+ 饱和度提升 1.35/亮度 1.04（vibrancy）+ 深色 tint（用 Image vertex color）+ 顶部亮边 rim（sdf 细带）。
- `UiKit.ApplyGlass(img,w,h,radius)`：给 `Rounded()` 中 PanelBg/CardBg 的 Image 挂玻璃材质，置空 sprite（普通 quad，shader 自己按 SDF 做圆角/裁切）。
- 踩坑：① 玻璃 tint 必须用顶点色（Image.color 是 vertex color，不是 material _Color）；② UGUI 顶点坐标是 Canvas 空间，圆角 SDF 要用 TEXCOORD0（sprite=null 时 0..1）。
- 构建 0 error；截图 `logs/v17_glass.png`；打包 `SpatialTheater_v17_win64.zip`。

## v18 毛玻璃精修（2026-12-22 01:55）
- 去掉硬白线 rim：改为宽渐变边缘 sheen（topLight）+ 外侧轻微压暗；折射区扩大到 80px，bevel² 平滑，八向 3 环 25 采样高斯（_Blur=18，最远 2.9×）、边缘 RGB 色散（红光/蓝光反向偏移）、磨砂颗粒噪声、更强折射 0.05。
- 构建 0 error；截图 `logs/v18_glass.png`；打包 `SpatialTheater_v18_win64.zip`。

## v19 只让面板底板用毛玻璃（2026-12-22 02:05）
- 修复：卡片/行/按钮也用 GlassUI 导致互相 GrabPass 混在一起；`UiKit.Rounded` 现在只在 `c == PanelBg` 时 ApplyGlass，CardBg 卡片、行、按钮全部走普通 UI 材质叠在玻璃底板上。
- 构建 0 error；截图 `logs/v19_glass.png`；打包 `SpatialTheater_v19_win64.zip`。

## v20 LFE 低音管理修复（2026-12-22 08:45）
- 问题：强制全声道 ON、只留 LFE 时 LFE 几乎无声（Player-prev.log 显示 LFE rms 比其它声道低 ~10 dB）。
- 原因：LFE 的 bass-management 汇总量只按 `sumGain=1.5/tapped`（12 声 → 0.136，-17 dB），再经 120 Hz 低通，能量更小；缺少影院标准的 LFE +10 dB 回放增益。
- 修复：`AudioEngine.bassLfeTrim = 3.1623f`（+10 dB，按电影 LFE 混录规范的回放增益），`AudioFilters.cs` LFE 分支里 `add = b * sumGain * trim`；自身上混内容不额外加增益；tanh 软限幅保留。构建 0 error（size 449.4MB），打包待做（当时 app 正在运行占用 globalgamemanagers）。
- 08:45 修正：+10 dB 回放增益改为作用在**整个 LFE 输出**（自身 LFE 轨 + 汇总低音），与影院规范一致——解决 5.1 多声道音乐里 LFE 轨本身偏小（电平表跳但听不到）的问题。重构建 0 error（449.4MB）；打包 `SpatialTheater_v20_win64.zip`（182.6MB）已归档工作区 + `/vol2/1000/open ai 临时文件/`。
- 08:50 v22：LFE 声道独立上限放宽到 **+30 dB**（其它声道仍 -12..+6），`AudioEngine.MaxDbFor(isLfe)`；Settings 载入 clamp 同步放宽。- 修正：`bassLfeTrim` 提到 +16 dB（v21）；LFE 整路乘 trim。构建 0 error，`SpatialTheater_v22_win64.zip` 已归档。

## v24 屏幕歌词（2026-12-22 09:00）
- 新增 `Assets/Scripts/LyricsView.cs`：大屏前 WorldSpace Canvas（5600x3150 @0.001，z=ScreenZ-0.05）模仿网易云半全屏歌词（深色底、当前句大字高亮居中、上下句缩小变暗、平滑滚动、左上标题、右上来源、底部进度条+时间）。
- 歌词来源：同目录 `.lrc`（UTF-8/UTF-16/GBK 自动识别）→ ffprobe 内嵌 tag（LYRICS/UNSYNCEDLYRICS）→ 在线 music.163.com 搜索+歌词（HttpWebRequest/TLS1.2，后台线程，结果内存缓存）。
- 同步：`AudioEngine.CurrentTime` 二分查找当前句；暂停/拖动跟随；当前句通过 `AudioEngine.SetLyricLine` 记录到日志 `[ST][Lyrics] line: ...`。
- 开关：设置 `showLyrics`（默认 true）；面板 低音管理卡片 右侧 "歌词 LYRICS" 开关；快捷键 `L`。视频文件自动隐藏。
- 构建 0 error（449.5MB）。
- v25：歌词页改用系统 CJK 字体（`Font.CreateDynamicFontFromOSFont`：微软雅黑优先）修大字方块。
- v26/v27：修 GBK `.lrc` 乱码——`Encoding.GetEncoding(936)` 在 Unity .NET 不可用，改 P/Invoke `MultiByteToWideChar(936)`；v27 补上 `CharSet=CharSet.Unicode`（否则 char[] 按 ANSI 封送仍是乱码）。实测日志 `[ST][Lyrics] line:` 正常中文，owner 确认 OK。
