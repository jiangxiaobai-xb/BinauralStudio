# Changelog

## v42.51 — 实时输入低延迟与空间化恢复（v42.34–v42.51 汇总）

**虚拟声卡实时输入（LINE IN）**
- 延迟大幅降低：采集插件改用设备最小周期（3 ms 缓冲、TIME_CRITICAL 线程）、Unity DSP 缓冲 512；再叠加「clip 供料」方案（主线程按播放头用 `AudioClip.SetData` 提前 120 ms 写 0.5 s 循环 clip，连续读指针 + 真实欠载才重对齐，卡顿 +30 ms 自适应、稳态每 2 s 回吐 5 ms，目标延迟 160 ms）→ 实时采集从 ~1.4 s 降到 ~0.2 s 级（实际听感还要加输出设备/蓝牙缓冲）
- 实时输入走 clip 数据而非 `OnAudioFilterRead`（后者在 Steam Audio spatializer 之后运行，会把双耳输出覆盖成干声）→ HRTF / 房间反射 / EQ / 电平 / 声场视图与本地文件播放完全一致
- 修复长时间运行 5 分钟自动「切歌/停采集」（实时输入不再被当作 300 s 文件结束）
- 欠载自适应写余量；虚拟声卡诊断日志节流（此前每帧写日志本身也是卡顿源）
- 多声道采集（v42.34）：设备原生 16 声道格式逐路进空间音频管线（「声道 立体声 / 多声道」按钮）

**电平与可视化**
- 电平条改压缩刻度（√((dB+60)/60)），有声时至少亮 1.5%（保留真实 dB 读数）
- 声线追踪：有声判定阈值 −66 dBFS（此前 −40 dBFS 导致只有两声道画蓝线）；新增沿反射路径传播的亮脉冲动画（头/尾渐隐），路径池 420
- 声场图（上帝视角）：修复「强度范围」滑块无效（下限 = 上限 − 范围）；直达/总能量中静音声道不再在音箱周围画亮斑（活动度只看真实 RMS，低于 −70 dBFS 记 0，停止播放整图全暗）

## v42.34 — 虚拟声卡多声道采集

- `staudioin.dll`：内部环形缓冲由 2 声道改为最多 16 声道（原生 mix format 解码 + 48 kHz 重采样），新增 `STAI_ReadAudioCh` / `STAI_CaptureChannels` / `STAI_ChannelMask`，原立体声接口保留兼容
- 虚拟声卡面板新增「声道 立体声 / 多声道」按钮（Settings `lineInputMulti`，默认关）：多声道模式按设备 `dwChannelMask` 映射声道名（无 mask 时按 FL FR FC LFE BL BR SL SR TFL TFR TBL TBR … 回退），每路独立 voice 进 HRTF/房间/EQ，替代原「立体声 + 强制 12 路上混」
- 状态行显示当前采集模式与通道数（如"多声道 16ch"），日志输出 `mode=multi/16ch mask=0x…`
- 已验证 CABLE Output 设备 16ch 采集链路（DLL 单独读取 16 路成功）；尚未实机听感测试

## v42.33 — 上帝视角 UI 修整

- 按键设置页底部两个上帝视角控件（灵敏度滑块 + 「上帝视角下快捷按键生效」开关）原来 x=260..1120 超出 1000 宽面板 → 重排到面板内（灵敏度 18–612，快捷开关 632–930）
- 上帝视角下标签栏（混音/实验/…）跟随实验面板块，贴在面板正上方（之前留在旧控制台位置，孤零零在场景里）

## v42.32 — 声场图：强度范围（热成像式动态范围）

- 声场图面板新增「强度范围」滑块（6–90 dB，默认 30）：像热成像仪的 span，色标上限取 98 分位 dB，下限 = 上限 − 范围；右侧实时显示当前范围（如 `-24 ~ +6 dB`，反射占比模式显示 `0 ~ 100 %`）
- 范围改变立即重算；Settings v25（`godFieldRange`）

## v42.31 — 声场图 SOUND FIELD MAP（阶段 B）

- 实验玩法新增独立面板「声场图 SOUND FIELD MAP」（上帝视角声线下方）：开关、模式循环按钮、切面高度滑块（默认 1.20 m）、大屏遮挡 / 虚拟挡板开关、分辨率按钮（32/48/64，默认 48）、底部听者处能量占比与耗时读数
- 声场图（`GodFieldMap.cs` + `FieldMap.shader`）：房间内水平切面热力图（蓝→青→黄→红→白），几何声学近似——直达 = Σ 1/r² × 可选指向性 + 遮挡；反射 = 1 阶 6 面 + 2 阶 30 组合镜像源，按房间材质反射率平方衰减；颜色按 3%–98% 分位归一化
- 四种模式：总能量 / 直达 / 反射 / 反射占比（直达被挡区域在总能量与直达模式下加点阵阴影）
- 遮挡：大屏（默认开）+ 可开关的可拖虚拟挡板（1.6×2.0×0.25 m，上帝视角下左键拖动，坐标存设置）；不做绕射
- 计算放到后台线程（纯 float 数学，约 18 ms/帧），主线程只上传 48×48 纹理；仅上帝视角 + 开关打开时显示，不动音频管线
- 上帝视角内实验面板（EXPERIMENTS / GOD-VIEW RAYS / SOUND FIELD MAP）改为跟随上帝视角相机排布并可直接点击（临时把上帝相机设为 Camera.main，退出时还原）
- Settings v24（`godField*`）；CLI `-godfield` / `-godfieldmode=0..3` / `-godfieldblocker`

## v42.30 — 修复上帝视角有几率鼠标消失

- 原因：上帝视角下若摆位模式被退出（ESC/P、follow-camera、重置等），`PlacementController.Exit()` 会把光标锁定并隐藏，而地面相机此时 inputDisabled，没有任何逻辑会恢复 → 光标「卡没」
- 修复：上帝视角激活期间每帧强制光标解锁且可见；若摆位模式意外退出自动重新进入（0.5s 节流）；进入上帝视角时也强制解锁

## v42.29 — 实验玩法：上帝视角声线独立面板

- 「声线追踪 / 常显 / 模式」从 EXPERIMENTS 面板挪到独立面板「上帝视角声线 GOD-VIEW RAYS」（实验玩法标签页，EXPERIMENTS 右侧并排）
- EXPERIMENTS 面板恢复原高度 800
- 新增 CLI `-tab=exp|mix|eq|trans|preset|tod|keys`（自动截图/测试用）

## v42.28 — 声线追踪：常显开关 + 按实际有声声道显示

- 实验玩法面板「上帝视角声线」行新增「常显」开关（`godRayAlways`，默认关）：开 = 忽略播放状态，所有非 LFE 音箱都显示 1 阶声线（选中/悬停仍橙色 1–2 阶）
- 修复 7.1.4 播放时「一有声音所有地面音箱都亮」：判定从「流在播放」改为**该声道实际有信号**（post-fader RMS > −40 dB），逐声道 0.75s 顺序测试音实测只亮当前发声的那一路（带约 0.5s 电平表衰减尾巴）
- Settings v23；新增 CLI `-godrayalways`

## v42.26 — 上帝视角声线追踪（阶段 A：反射追踪基础）

- 实验玩法面板新增「上帝视角声线 GOD-VIEW RAYS」开关（`godRayTrace`，默认关）+ 显示模式按钮（`godRayMode`：波纹扩散 / 箭头线性），Settings v22
- 几何声学近似（`GodRayTrace.cs`）：镜像源法解析房间 AABB（6 面）1 阶 + 2 阶镜面反射，路径 = 音箱 → 反射点 → 听者（地面相机眼位）；反射点画在墙面/地面/天花上，强度按当前房间材质反射率衰减
- 波纹扩散模式：波前圆环沿路径行进 + 反射点脉冲环；箭头线性模式：路径线 + 箭头 + 沿路径流动的光点
- 高亮规则：选中/悬停声道橙色 1–2 阶全显；其余**正在发声**的声道青色仅 1 阶（最多 6 个）；未选中且未悬停时不再默认高亮 FL，只显示正在发声的声道（v42.27 修正）
- 仅上帝视角开启时显示，不影响音频管线；调试参数 `-godray` / `-godrayoff` / `-godraymode=0|1` / `-godview`（自动进上帝视角）

## v42.25 — 上帝视角记住相机位置

- 退出/再次进入上帝视角时恢复上次的相机位置与朝向（本次运行内一直保留），只有重启应用才回到默认俯视机位

## v42.24 — 上帝视角下屏蔽快捷按键 + 开关

- 上帝视角（god view）激活时，所有全局快捷键不生效（含 P/Space/数字静音/文件浏览器等）
- 按键设置面板新增开关「上帝视角下快捷按键生效」（`hotkeysInGodView`，默认关）

## v42.23 — 海边平台取消移动限制

- 海边场景 `PlaceBounds` 实用上无限制（±10000），可拖到任意岛屿；室内仍按房间边界
- 设置读入钳制同步放宽

## v42.22 — 海边平台音箱可移动范围放大

- 新增 `PlaceBounds`：海边场景（ocean）范围 x ±26、y -0.55~8、z -8~14（可拖到沙滩和海里），室内仍按房间边界
- 拖动、手柄移动、`ApplyRangeScale`/ADM 位置钳制、设置读入全部改用它；设置读入上限同步放宽（不再把沙滩坐标夹回房间）

## v42.21 — 上帝视角 Shift 改为加速

- Shift+WASD/Space/Ctrl 现在是上帝视角相机 3× 加速，不再移动地面相机（地面相机改用左键拖标记）

## v42.20 — 上帝视角灵敏度放进按键设置

- 按键设置面板底部新增「上帝视角灵敏度 GOD-VIEW SENS」滑块（0.03–1.20，默认 0.16）
- 存 `godViewSens`（Settings），GodView 的右键视角灵敏度实时读取该值

## v42.19 — 俯仰轴改为跟随当前 YAW

- `SpeakerVisual.Compose` 的 pitch 轴用**偏航后**的水平朝向 `qy * fwdH` 计算（之前用了未偏航的原始自动居中方向，所以拖俯仰会沿自动对准的路径转）

## v42.18 — 天空/高度声道旋转轴修正

- 俯仰/水平旋转统一为：YAW 绕**世界 Y**（`Euler(0,yaw,0) * base`），PITCH 绕（偏航后的）**水平朝向右轴**（`cross(up, fwdH)`），不再在高度声道倾斜基座的本地下旋转
- 俯仰环平面改用音箱的水平朝向（overhead 也一样），不再依赖基座 forward（对其几乎朝下会退化）
- 高度声道进入摆位时冻结各自的水平朝向 `manualFwdH`；声源指向性（AudioEngine）同步使用同一组合函数 `SpeakerVisual.Compose`

## v42.17 — 俯仰环跟随水平旋转

- 蓝色俯仰环挂在一个按 YAW 旋转的支点上，每帧同步当前 yaw（含拖黄环时），拾取平面同步更新，不再与音箱朝向错位

## v42.16 — 摆位取消自动对准 + 增加俯仰旋转环

- 摆位模式进入时冻结各音箱的自动对准（面向听者/相机），仅按用户设定的 yaw/pitch 显示，退出后恢复自动对准
- 三轴手柄新增**蓝色竖直俯仰环（PITCH）**：拖蓝环上下调俯仰（±89°），黄环仍调水平 YAW；提示栏显示 `YAW= PITCH=`
- 俯仰值持久化（`channelRotX`，Settings），声源指向性（directivity）也按 pitch+yaw 生效

## v42.15 — 摆位拾取范围与旋转环点击修正

- 音箱碰撞盒缩小（1.5×1.3×2.4 → 1.05×1.08×1.15 倍盒体），不再点附近就拖走
- 三轴/旋转环改为解析式拾取（射线到线段距离 <7.5cm / 距环 <8.5cm），并在命中手柄时优先于音箱盒
- 旋转环命中盒 4→8 个、0.16→0.24（物理兜底）

## v42.14 — 选中音箱自动显示三轴手柄 + 坐标读数

- 摆位模式下点击/拖动选中音箱后自动显示三轴手柄与旋转环（之前必须再按 R）
- 手柄显示期间每帧刷新提示栏 `X= Y= Z= YAW=` 读数；锁定 ADM 对象不显示
- 仍可用 R 手动关闭/开启

## v42.13 — 去掉浪花高度滑块

- 移除 SPATIAL 卡片的「浪花高度 FOAM」滑块，卡片恢复原高度；偏移固定为已定标的 0.04（`foamOffset` 字段保留）

## v42.12.1 — 浪花滑块定标

- owner 实测满意值：`foamOffset = 0.0398`（浪高 0.404）→ 默认值改为 `0.04`（Settings 默认 / OceanScene 字段）

## v42.12 — 浪花水线公式修正（钳制在物体变换之后）

- 实测 Ocean 顶点：`wp = ObjToWorld(vertex)` 已含 oceanRoot 的 y=-0.5，之后才 `min(wp.y,-0.06)`
  → 真实水面 = `min(_WaterLevel + disp, -0.06)`（此前 v42.10/11 写成 `_WaterLevel + min(disp,-0.06)`，整体偏低 0.5m，所以浪到峰顶时泡沫还在下面）
- 浪花/湿地改回按真实波面计算；滑块默认归 0（Settings v21），仍可手动微调

## v42.11 — 浪花高度滑块

- Spatial 卡片新增「浪花高度 FOAM」滑块（-0.8 ~ +1.2 m，默认 +0.50），实时调整白浪/湿地水线的世界高度偏移 `_ST_SwashY`
- 偏移同时作用于 Swash 历史图与 Sand 着色器；写入 settings（`foamOffset`，Settings v20）重启保留

## v42.10 — 修正水面高度来源（漏了 oceanRoot 的 y=-0.5）

- 实测 disp 采样确认：Ocean 网格物体本身在 y=-0.5，顶点里钳制的 `-0.06` 是**相对位移**
  → 真实水面 = `_WaterLevel + min(disp, -0.06)`
- v42.9 误把 `min(disp,-0.06)` 当绝对高度，导致湿地/泡沫整体上移 0.5m、跑到平台上。
- `Swash.shader`/`Sand.shader` 改为 `_WaterLevel + min(disp, -0.06)`；调浪高时两边都受同一钳制。
- 新增 `-stdiagwave` 诊断参数（每秒输出岸线 disp 采样）。

## v42.9 — 湿地/浪花范围与真实海面完全一致

- `Swash.shader`/`Sand.shader` 的水面高度改为完全照搬 Ocean 顶点：`surfY = min(disp, -0.06)`（含波峰钳制），不再用 `_WaterLevel=-0.5` + 未钳制的波高
- 调浪高时湿地/泡沫范围会同步受 -0.06 上限约束，不再跑到水到不了的地方（之前多出约 2m）

## v42.8 — 湿沙调淡

- `_ColorWet` 干湿反差调小 (0.64,0.54,0.38)，湿沙计时 9s→5s、渐变更柔（不再像一块黑）

## v42.7 — 浪花退水后残留（swash 历史图）

- 新增 `Swash.shader` + `OceanScene` 里的 512×256 俯视历史纹理（R=泡沫计时，G=湿沙计时），每帧按真实波面更新
- 水退开后泡沫按 3s 计时渐隐（不再跟水位同步消失）；湿沙 9s 渐干
- `Sand.shader` 改为从历史图采样泡沫/湿沙，噪声侵蚀成蕾丝；原解析式退潮带保留为兜底

## v42.6 — 白浪只在浪退时出现

- `Sand.shader` 引入「高潮线」：用向海侧 2.5m 的波高近似上一刻水位，`waveRun = max(当前, 过去)`
- 泡沫只画在当前水线与高潮线之间（水位正在退的沙面），波峰上涨阶段不再有白带；水线处只留细边
- 湿沙范围也用高潮线，退潮后湿痕会短暂保留

## v42.5 — 浪花跟随真实海浪起伏

- `OceanScene` 每帧把两路长波位移纹理/波长/波高作为全局变量 `_ST_Disp0/_ST_Disp1/_ST_Lengths/_ST_WaveAmp` 暴露
- `Sand.shader` 用同一套 FFT 位移 + 岸边衰减算出该点真实水面高度 `waveY`，水线与浪花位置跟着波面升降（不再是自己独立的 sin 起伏）
- 原本的 sin 拍岸只留很小一点当细碎余波

## v42.4 — 岸边浪花重做（更柔和、有层次）

- `Sand.shader` 浪花从单条硬边白线改为：两层次（主浪带 + 远处退潮细线）+ 双频 fbm 侵蚀出蕾丝状空隙 + fwidth 抗锯齿羽化
- 泡沫不再纯白：带天际冷灰→白渐变、半透明（`foam*0.8`），干沙区渐隐
- 仍跟随场景光照（夜里自然变暗）

## v42.3 — 岸边浪花贴图跟着光照变暗

- `Sand.shader` 岸线泡沫原先把颜色硬编码成白色 `(0.97,0.99,1.0)`，夜里也发亮 → 改为乘场景光照（`_LightColor0` + `ShadeSH9`），黑天自然变暗
- v42.2 是海面泡沫（Ocean.shader）的同类修复

## v42.2 — 夜晚海面不再发白

- 海面 shader（Ocean.shader）：泡沫亮度改随太阳高度衰减（`foamLight = lerp(0.16, 1.0, saturate(sunDir.y * 3.0))`），夜里泡沫不再亮白
- TodMaterialAnimator 示例轨道：夜晚 `_FoamColor` 调暗（0.10,0.13,0.20）、`_FoamBias` 调到 0.52（夜里泡沫更少）
- v42.1：海边平台允许摆位/上帝视角拖音箱；上帝视角拖拽改用观察相机平面

## v42 — Lightweight time-of-day (sky / sun / ambient / fog / material interpolation)
- New built-in time-of-day system for the outdoor scenes (**海景窗 / 海上平台**; the indoor theater keeps its own lighting). A single hour value 0–24 h is interpolated between four keyframes (夜晚 / 黎明 / 正午 / 黄昏) with a smoothstep.
- New procedural sky shader `SpatialTheater/TodSky` (`Assets/Resources/TodSky.shader`, no third-party code): gradient sky, sun disc + glow, stars at night, procedural clouds, driven by shared global shader parameters so no per-material wiring is needed.
- New **「时间」tab** in the console: master switch 「TOD 天空与光照」, 时刻 slider (0–24 h, shows the HH:MM clock), quick presets 黎明 / 正午 / 黄昏 / 夜晚, 「时间流动」toggle with a 「一天时长」 slider (1–30 分钟 = one full day), plus a live status card (phase, sun elevation, intensity, star/cloud coverage).
- Time-of-day drives the directional sun (direction / colour / intensity), RenderSettings ambient + exponential fog, and the ocean surface sky reflection colours (`_Horizon` / `_Zenith` / `_SunColor` / `_SunDir`); turning the switch off restores the v41 static daytime defaults exactly.
- New `TimeOfDayController` (orchestration + persistence) and `TodMaterialAnimator` (lets any material property follow the same keyframes; built-in example tracks for the sea surface `_Deep` / `_Shallow` / `_FoamBias` / `_FoamColor` — the sea turns darker and colder at night and warms up at dawn/dusk).
- Settings version 19: `todEnabled` / `todHour` / `todFlow` / `todDayMinutes` (existing installs migrate to enabled, 12:30, static, 6 min/day).
- Command-line flags for testing: `-todoff`, `-tod=18.5`, `-todflow`.
- Docs: `使用说明.md` updated (new 「时间」tab section, command-line flags, version history).

## v41.25 — Virtual sound card input pipeline & long-run stability
- **Virtual sound card LINE IN (experimental)** upgrades: captures the device's native format through the WASAPI event-driven path (e.g. 24-bit / 96 kHz multichannel) and downmixes/resamples to 48 kHz inside the native plugin; new 「采集音量」 slider (-24 … +12 dB) with a soft limiter and live peak readout; new 「安装引导」 button (VB-Audio Virtual Cable download page + setup steps).
- Live input + 全声道 upmix: all 12 spatial voices are now supported for live input — each audio block is rendered once into L/R/C and copied to every voice, with a 200 ms jitter buffer, a 1.2 s capture prefill before playback starts, and underrun handling that pads silence without rewinding. The 12-voice live path runs stably over long sessions.
- Live input mode improvements: the big screen shows a background image (default starfield, or a user-selected picture via 「背景图」) while lyrics/subtitles/video are cleared; the on/off state is remembered across restarts (auto-resume when the device is available); a watchdog restarts the capture after device errors; switching output mode / audio track / loading local media cleanly stops live input and vice versa.
- Height / overhead speakers now aim at the listener (or the camera in follow mode) instead of facing forward.
- Docs: README screenshots section; known limitation noted for the brief pop when switching tracks on the source player in virtual sound card mode (declick experiments were reverted because they degraded normal audio quality).
- Removed temporary debug hotkeys (F6–F10) and diagnostic logging from release builds.
- **Project branding**: renamed to **BinauralStudio** (formerly SpatialTheater) to reflect its core role as a headphone multichannel renderer / spatial audio processor. Technical identifiers (exe name, settings/cache paths, archive names) remain unchanged for now; they will be migrated together with the next major rename.

## v41.24 — Virtual sound card input (experimental)
- EXPERIMENTS panel: new 「虚拟声卡 LINE IN（实验）」 row with 开启/关闭 and 换设备 buttons. Captures a Windows recording device (prefers `CABLE Output (VB-Audio Virtual Cable)`) through a bundled native WASAPI plugin (`staudioin.dll`, shared mode, float32 48 kHz stereo) and routes it into the normal AudioEngine as two live voices, so HRTF, room acoustics, EQ, bass management, master volume and A/B compare all apply. Route a music player to `CABLE Input` on the same virtual cable to listen through the theater pipeline.
- EXPERIMENTS panel: 「网页浏览器 BROWSER（实验）」 entry (CEF offscreen view, `stwebtool` plugin). Note: the bundled CEF build does not include proprietary H.264/AAC codecs — general web pages, Web Audio and VP8/VP9/AV1 content work, while H.264/AAC video sites may report an unsupported browser.

## v41.21 — Control panels stay above the lyrics/subtitle screen
- World-space canvases now have explicit sorting orders (control panels 100, lyrics page 0), so the control console no longer slips behind the lyrics/subtitle screen at certain viewing angles.


## v41.20 — Head micro-motion level is a multiplier
- The 「微动 轻 / 标准 / 明显」 button now works as a multiplier on top of the strength slider (×0.5 / ×1 / ×2) instead of overwriting the slider value; the slider setting is preserved. Stored as `headMotionLevel` (settings version 18; existing installs default to 标准 ×1).


## v41.19 — A/B compare + stronger head micro-motion
- EXPERIMENTS panel: new 「A/B 原声↔空间化」 toggle — bypasses spatialization (no HRTF, room reflections, EQ or bass management) and plays a raw stereo downmix (FL/FR 1.0, center/surround/height 0.707, LFE dropped) on the same clock; toggle back to return to the full spatial render. Available in binaural output mode only (no keyboard shortcut).
- Head micro-motion: amplitude upper bound raised 2.5x (up to ~±3° yaw / ±1.75° pitch / ±3.75 cm at strength 1.0) and a 「微动 轻 / 标准 / 明显」 cycle button added (×0.5 / ×1 / ×2 multiplier on the strength slider).


## v41.18 — Experiments panel notice
- EXPERIMENTS panel now includes a note: experimental features are tentative and may not take effect, or may not be clearly audible, depending on the source content, channel layout or playback device.


## v41.17 — Selectable bass level
- BASS card: new 「低音 轻 / 标准 / 重」 cycle button controlling the LFE playback trim (+4 / +10 / +16 dB). Default is now 标准 (+10 dB, cinema standard); before this the trim was fixed at +16 dB, which could sound boomy on headphones and small speakers. Stored in settings as `bassTrimDb` (settings version 16; existing installs migrate to +10 dB).


## v41.16 — DTS / DTS:X support
- DTS:X tracks (FFprobe profile `DTS-HD MA + DTS:X`) are detected and decoded through the open-source `harletty` CLI (bundled as a separate executable alongside FFmpeg/oadec): FFmpeg strips the DTS stream, harletty decodes it to DAMF (`.atmos` + CAF audio + metadata), and a new built-in converter projects the DAMF bed channels and object trajectories into ADM BWF so the existing ADM playback/export/UI pipeline handles 7.1.4 fixed heights and moving objects.
- DTS:X exports are cached under `%TEMP%/SpatialTheater/dtsx/<hash>/adm.wav`; plain DTS / DTS-HD MA (non-spatial) keep the normal FFmpeg decode path.
- Licensing: bundled `harletty.exe` v0.10.0 is GPL-3.0-or-later (with LGPL-2.1 dca); added LGPL-2.1 text, harletty notice files, `fetch-deps.ps1` download step, and updated source offer/third-party notices.
- Scope note (technical limits of the current decode pipeline): DTS:X playback reproduces what the bitstream contains — fixed 7.1.4 layouts play as four static height channels (no moving objects), object-based tracks play with their trajectories; non-standard `dtsx`-tagged files (custom codec tag, not standard DTS) are not supported.


## v41.14 — Unified console with tab bar
- All floating panels are merged into one console at the saved panel pose with an 8-tab bar on top: 混音 / 实验 / 均衡 / 分频 / 播放 / 队列 / 预设 / 按键. Switching tabs shows only that page; the console can still be dragged by any page header or the tab-bar strip, and Tab summon/restore moves the whole console.
- Mixer's 「按键设置…」 now jumps to the 按键 tab; transport's 队列/预设 buttons jump to those tabs; their close buttons become 「返回」 → 混音. H hides the whole console (including tab bar); file browser hides the console and restores the current tab on close. All pages share one saved position (panelPos); old separate panel positions are no longer used.

## v41.13 — First-run guide + built-in 5.1 channel diagnostic
- First launch now shows a 3-line welcome guide (headphones recommended, upcoming 6-channel location test, what to check if directions feel wrong) with "开始声道诊断" / "跳过" buttons (Enter starts, Esc skips). Dismissing marks the guide as done (`firstRunDone`, settings v14) so it only appears once; automated test flags suppress it.
- Built-in "声道诊断" (also a button in the EXPERIMENTS panel): generates a local 5.1 test WAV (FL/FR/FC/LFE/BL/BR each with a distinct tone in its own 2-second slot) and plays it through the normal spatial pipeline while a bottom-of-screen overlay shows "3 / 6 · 中置 FC" plus "应来自屏幕正前方、正中间" and a progress bar. ESC exits; the diagnostic does not overwrite the last-file resume setting or the playlist.

## v41.12c — Room material option popup
- Clicking wall/floor/ceiling material buttons now opens a 7-option popup list (each option labelled with its approximate reflection %) instead of cycling blindly; added a "恢复默认材质" button (Plaster wall / Carpet floor / Plaster ceiling).

## v41.12b — Live room acoustic mesh + reflection strength readout
- Room materials now take effect immediately: `RoomAcousticScene` builds the 6-surface Steam Audio static mesh (12 triangles, separate wall/floor/ceiling material indices) directly at runtime and swaps it on the live simulation scene + commits; no restart or scene reload needed. (Previously the runtime `SteamAudioGeometry` components were never part of the pre-exported scene, so the material choice had no audible effect.)
- UI: each material button shows an approximate reflection strength (1 − average absorption, e.g. 石膏墙 · 反射 95%), and the EXPERIMENTS panel shows the area-weighted overall room reflectivity plus the current reverb slider value.

## v41.12 — Experimental ADM object offsets, room materials, export progress, custom lyrics source
- **ADM object drag offsets (experimental, off by default)**: the EXPERIMENTS panel has a new "ADM 对象拖动偏移" switch. When enabled, placement mode (P) lets you drag the 15 ADM object channels; the drag is stored as a per-channel offset on top of the animated keyframe trajectory (sound follows live), persisted in `settings.json`; "restore defaults" clears all offsets. When off, objects stay locked as before.
- **Room acoustic materials**: wall / floor / ceiling can be switched between 7 presets (Plaster / Carpet / Wood / Tile / Glass / Curtain / Acoustic) in the EXPERIMENTS panel; each maps to Steam Audio absorption/scattering values. Saved and applied at scene load; the live room geometry is also updated and the simulation scene re-committed.
- **Atmos export progress UI**: while ffmpeg/oadec is exporting ADM, a persistent bottom-center overlay shows the current stage plus elapsed time and an indeterminate progress bar.
- **Lyrics sources (compliance)**: removed the built-in NetEase lookup and its `Referer` header entirely. Lyrics are now local same-name `.lrc` → embedded tags → optional user-supplied URL template (set in EXPERIMENTS; placeholders `{song}`, `{artist}`, `{query}`). Empty template = no network access at all.

# Changelog

## v41.11 — Docs consistency fix
- Fixed leftover wording in `README.md` and the Chinese manual that still described the whole archive as GPLv3; both now state FFmpeg/oadec are standalone GPLv3 executables aggregated with the BSD 3-Clause app.
- No code changes.

## v41.10 — License changed to BSD 3-Clause
- SpatialTheater's own code is now licensed under the BSD 3-Clause License (was MIT): keep the copyright/list/disclaimer in redistributions, and do not use the project or contributors' names to endorse derived products.
- Updated `LICENSE`, `README.md`, `THIRD_PARTY_NOTICES.md` and the Chinese manual; the prebuilt package ships the new license automatically.
- Third-party components keep their own licenses (see `THIRD_PARTY_NOTICES.md`); the Ultra-Water shader remains MIT.

## v41.9 — License compliance packaging
- The Windows build now ships license compliance files at the package root: `LICENSE`, `THIRD_PARTY_NOTICES.md`, `GPL_SOURCE_OFFER.md`, `MANUAL_zh.md/.txt` (Chinese manual; ASCII filename to avoid zip encoding issues) and `LICENSES/` (GPLv3, Apache-2.0, MIT-UltraWater).
- Added the full MIT license and copyright line for the ported Ultra-Water FFT ocean shader (header in `OceanFFT.compute` + `LICENSES/MIT-UltraWater.txt`).
- Corrected the GPL wording in `THIRD_PARTY_NOTICES.md`: FFmpeg and oadec are standalone executables aggregated with the MIT-licensed app (mere aggregation), not making the archive a whole GPL work; their GPLv3 obligations are met via license text, source archives in the same release and a written offer (`GPL_SOURCE_OFFER.md`).
- Release assets now include corresponding source archives for FFmpeg (`n8.1.4-43-gfc652537fd`) and oadec v0.18.0.

## v41.8 — ADM object channels are locked in placement mode
- In Atmos/ADM playback, the 15 object channels (Atmos_Obj_*) can no longer be dragged: hovering shows "ADM 对象声道由全景声元数据驱动，不可拖动" and clicking shows a toast. Only the 10 fixed BED channels are movable (and their sound follows via Steam Audio position + delay recalculation).
- Nearest box wins the pick: clicking a locked object box is blocked (shows the hint) and does not fall through to a BED speaker behind it.
- The locked-object notice is now a large screen-space toast at the lower center of the view (also shown while hovering), in addition to the panel footer hint.
- Fixed v41.8c startup exception in the toast overlay (a second Text component was added), which aborted UI/input setup and left the view controls broken.
- Planned for the next update (not in this build): allow dragging ADM objects as a manual offset on top of their keyframe trajectory (option 2).

## v41.7 — "Force all channels" disabled for Atmos/ADM (double-click override)
- While an Atmos/ADM (object audio) file is playing, the "全声道 ALL CH" toggle is greyed out and labelled `ADM暂禁`: the global force-all preference is temporarily ignored for object audio. Clicking once shows a toast: "全景声模式下全声道按钮临时失效，再点一次强制开启（不一定生效）"; a second click within 4 s sets a per-file override (`已强制`) that reloads the file. Switching files clears the override.
- Even when forced, ADM object audio is left untouched (upmixing 25 object/bed channels is not meaningful and may not take effect); the log records `[ST][AllCh] ADM/Atmos: force-all requested but ignored`.
- Fixed the "无法创建缓存目录: ... ch0.pcm is being used by another process" error when toggling force-all during progressive playback: a full decode now falls back to a separate `<hash>_full` cache directory when the progressive directory is still open, and the full-decode cache is also looked up there.

## v41.6 — Long-session stability (no unbounded accumulation)
- Progressive decoder: a failed 15 s segment is no longer retried in a tight loop (it used to respawn ffmpeg for every channel and spam the log forever). Failures now back off (2/4/8/16/30 s), give up after 6 attempts and remove the partial segment; an explicit seek/play resets the retry state.
- Decoded-PCM cache quota (16 GB) is now enforced during playback too: a background cleanup runs every 5 minutes, keeping the current file's cache, protecting directories written in the last 2 minutes, and counting each ADM export (`adm/<hash>`) as its own LRU entry.
- Fixed leaked streamed `AudioClip`s: switching tracks now destroys the per-channel clips (plus ambisonic and speaker-mixer clips) instead of only their GameObjects.
- Periodic diagnostics are opt-in: `[ST][Level]` (2 s level snapshot) and 2 s `[ST][Sync]` lines now only appear with the `-stverbose` command-line switch. `-stverbose` also logs a memory/handle snapshot every 30 minutes (`[ST][Mem]`). Default logs stay small.
- UI: per-frame `RefreshAll` only assigns master volume/mute text when the value actually changed (less GC churn).

## v41.5 — Grouped mixer rows for Atmos / ADM
- Mixer panel now groups channels when ADM objects are present: a static "BED" header, then a clickable "OBJECTS · N" header that is collapsed by default (toggle to expand/collapse). Collapsing keeps the panel compact; expanded shows all 25 channels as before.
- Channel count label shows `10 CH + 15 OBJ`; selection is preserved across the toggle.

## v41.4 — Speaker facing fix (default orientation + directivity)
- Fixed speaker boxes facing the wrong direction: the visual child inherited the speaker root's directivity rotation on top of its own orientation, doubling the yaw (e.g. FC ended up facing away from the listener). Speaker visuals now compute their world yaw directly every frame: face the listener / initial camera center by default, or the live camera when "follow camera" is on.
- Speaker root rotation is now only used for audio directivity (reset to identity when directivity is off); moving ADM objects keep their directivity aimed at the listener when directivity is enabled.
- Front-channel (FC) visual box is nudged in front of the screen plane correctly (local-space offset sign fixed).

## v41.3 — Faster Atmos export + progressive ADM playback
- Atmos export now pipes ffmpeg's elementary-stream output straight into oadec's stdin (`-` input), so stripping and ADM decoding overlap instead of running back-to-back; the temporary `.eac3/.thd` file is no longer written. On an 8 GB 1 h 4K episode: ~96 s total instead of ~158 s (dump 96 s + oadec 62 s). Fallback to the old two-step file mode if the pipe fails.
- ADM (Atmos) playback now uses the progressive segmented PcmStore as well: playback starts after the first two 15 s segments (~30 s) instead of fully decoding the entire 25-channel ADM WAV (previously up to ~17 GB / minutes for a 1 h episode).
- Note: the export still has to read the whole mkv once (Matroska has no per-track index), so first-time export time is I/O bound by the size of the video file; the result is cached and subsequent opens are instant.

## v41.2 — Start-up buffering, wait for video, Dolby Vision notice
- Progressive loading now pre-buffers the first two 15 s segments (30 s) before starting playback, avoiding the start-up stutter while later segments are still being decoded.
- Audio playback waits until the VLC video output is prepared (max 6 s), so picture and sound start together (previously audio played immediately while VLC was still opening/seeking the file on a network share, which showed up as a large A/V delay).
- ffprobe now reads Dolby Vision side data; for Dolby Vision Profile 5 sources (e.g. 飞驰人生3 4K DV) an on-screen notice is shown for 8 s: "杜比视界 Profile 5 片源：本播放器不解析 DV 色彩，画面可能偏色，建议换 HDR10/SDR 版本" (+ `[ST][Hint] Dolby Vision profile=5` log).

## v41.1 — A/V sync controls + hold video while progressive audio waits
- Experiments panel: new "音画同步 A/V SYNC (ms)" slider (-300..+1000 ms, persisted as `avVideoLeadMs` in settings v12). Positive values advance the video picture relative to the audio clock — use it to compensate VLC's 4K60 display latency (measured roughly 0.4-0.7 s on 4K60 HDR video).
- When progressive audio is waiting for an undecoded segment (or finished/paused), the VLC video is now paused instead of running ahead, so resuming after a segment wait no longer leaves picture and sound out of sync.
- Debug: `-stvidsnap` saves the current screen texture as PNG (colour diagnostics).

## v41.0 — Progressive (segmented) audio loading
- Opening a movie no longer waits for the whole soundtrack to be decoded: the source is decoded on demand in 15-second segments (`PcmStore`), starting playback as soon as segment 0 is ready (seconds instead of scanning the whole 30 GB mkv container).
- Background worker decodes the current segment + 2 ahead via ffmpeg input seeking (`-ss/-t` + channelsplit); seeking to an undecoded position just decodes that one segment, pauses briefly and resumes at the target time (with underrun protection).
- Segments are cached per file under `%TEMP%/SpatialTheater/<hash>/seg/<k>/` and reused across runs. Legacy full-file caches still load via the old fast path.
- Decoded-PCM cache quota raised 6 GB → 16 GB and the most recently used entry is now always protected from LRU eviction (previously a >6 GB movie cache was deleted on every startup, forcing a full re-decode each time).
- CLI self-test: `-stprogseek` (seek to 45 s while progressive).

## v40.9 — One-click Atmos playback (ffmpeg + oadec -> ADM)
- Dolby Atmos streams are detected from ffprobe's stream profile (`Dolby Digital Plus + Dolby Atmos`, `Dolby TrueHD + Dolby Atmos`).
- Opening such a file (e.g. a WEB-DL mkv with E-AC-3 JOC) now automatically: strips the selected audio stream with ffmpeg (`-c copy`, raw `.eac3`/`.thd`), runs `oadec.exe decode --format adm -p 3`, parses the resulting ADM BWF and plays it with the v40.8 object-trajectory engine. No manual pre-conversion needed.
- ADM export is cached under `%TEMP%/SpatialTheater/adm/<hash>/adm.wav` (reused on later opens/stream switches), with a disk-space guard before exporting; raw elementary stream is removed after a successful export.
- Bundle `oadec.exe` (v0.18.0, GPLv3) next to ffmpeg in `Assets/StreamingAssets/ffmpeg/`; `tools/fetch-deps.ps1` downloads it (`-SkipOadec` to skip). Docs / third-party notices updated.

## v40.8 — ADM BWF object playback (Atmos object trajectories)
- WAV files that carry ADM metadata (`axml` + `chna` chunks, e.g. `oadec decode --format adm`) are detected automatically.
- New `AdmBwf` parser reads the channel table, maps every WAV channel to its ADM object/channel format, and extracts all `audioBlockFormat` position keyframes (Cartesian XYZ / spherical, `rtime`, `duration`, `jumpPosition` interpolation).
- Object tracks (`typeDefinition=Objects`) are rendered as individual Steam Audio voices whose world positions are interpolated from the keyframes every frame; the bed stays on fixed speaker positions. WAV channel names in the mixer rows come from the ADM objects (`Atmos_Obj_1` …), UI/levels work per object.
- Custom/unknown channel layouts (e.g. 25-channel ADM BWF) are decoded with an `asplit` + per-channel `pan` filter graph fallback.

## v40.7 — Aspect-fit video (letterbox / pillarbox)
- Non-16:9 videos (4:3, 21:9, vertical, …) are no longer stretched to the screen: the screen shader (`SpatialTheater/VideoScreen`) remaps UVs to the video's native aspect and fills the rest with black bars. Applied automatically on every VLC texture resize; Unity VideoPlayer fallback uses `FitInside`.

## v40 — LibVLC video backend, multi audio tracks, speaker placement, AmbiX, experiments & UI polish
- **LibVLC video backend**: video (mp4, mkv, ts, m2ts, HEVC, …) now plays through an embedded vlc-unity / LibVLC 4 pipeline with D3D11VA hardware decoding; automatic fallback to Unity VideoPlayer if the VLC plugins are missing. Tested up to 4K.
- **Multi audio track selection**: mkv/ts files with several audio tracks — TRANSPORT panel shows `音轨 n/N` (language / channels), click to cycle; selection persists per file and playback resumes at the same position.
- **Speaker placement mode (`P`)**: drag each speaker in world space, see live coordinates; camera stays movable (right-drag look, WASD walk, arrows/Shift+Q/E turn). Positions are saved and auto distance-delay is recalculated. 「恢复默认位置」 button resets everything.
- **3-axis gizmo + rotation (`R` in placement mode)**: red/green/blue arrows move along X/Y/Z (1 cm snap), orange ring rotates yaw (1° snap); hold Shift for fine 0.1° / 1 mm. Per-speaker yaw is persisted.
- **AmbiX (Ambisonics)**: 4 / 9 / 16-channel AmbiX files are detected and decoded through Steam Audio's ambisonic source (higher orders truncated to 1st order).
- **Remappable keys**: new key-settings window (「按键设置…」 in SPATIAL card), 33 actions, conflict swap, saved to `keybindings.cfg`, reset-to-defaults.
- **Experiments panel (behind the camera)**: 「实验玩法 EXPERIMENTS」 with **source directivity** — speaker orientation (placement yaw) now really affects the sound via Steam Audio directivity (weight & sharpness sliders, LFE unaffected).
- **Fixes**: lyrics screen now depth-tests against 3D geometry (speakers in front correctly occlude it); capsule / pill buttons no longer deform into a teardrop shape on the right end.
- **Apple-style micro-animations**: buttons grow on hover and squish on press with eased springs; toggle knobs slide smoothly; slider thumbs grow on hover/drag.

## v38 — Queue editor, spectrum, presets, drop, subtitles, loudness & tidy layout
- v37.1–v37.7 cumulative: queue editor panel, 16-bar spectrum, media keys, H hide panels; tuning presets (3) & camera presets (3); drag-and-drop media/m3u; sidecar .srt subtitles; metadata tags; 7.1 pink-noise channel test; loudness normalization (-18 dBFS target, ±12 dB); follow-camera speaker billboard fix; all panels arranged right-side matching reference layout (settings v8 migration).

## v37.5 — Fix speaker billboard with follow-camera on
- `AudioEngine.BuildVoices` set `Instance` before `ClearVoices()`, which immediately nulled it; speakers never saw follow-camera state. Moved assignment after `ClearVoices()`.

## v37.4 — Draggable transport/queue/preset panels
- TRANSPORT, QUEUE and PRESETS panels can now be dragged by their title bar; positions persist in settings.
- QUEUE panel reopens with the 队列 button on TRANSPORT; H toggles all panels.

## v37.3 — Drop, subtitles, metadata, test signal, loudness normalization
- Drag a media file/folder/.m3u onto the window to play (Windows WM_DROPFILES).
- Sidecar `.srt` subtitles (same basename as media) rendered on the screen.
- Track metadata (artist · title · album) read from ffprobe tags, shown in TRANSPORT.
- 7.1 channel test signal: pink noise on one channel at a time (PRESETS > 测试, cycles ch 1..8).
- Loudness normalization: RMS/replay-gain style auto gain toward -18 dBFS, clamped ±12 dB (`loudnessNormalize` in settings.json).

## v37.2 — Tuning & camera presets
- PRESETS panel (预设 button): 3 tuning preset slots (master, bass management/crossover, 12-band EQ, per-channel gain/mute/delay) and 3 desktop camera presets.

## v37.1 — Queue editor, spectrum, media keys, panel hide
- Queue editor panel (队列): browse 10 per page, click to play, move up/down, remove.
- 16-bar spectrum strip in the transport panel.
- Windows media keys: play/pause, next, previous, stop.
- `H` hides/shows all panels.

## v37 — Continuous playback & transport panel
- Playlist queue: opening a file builds the queue from its folder (sorted), or import an `.m3u/.m3u8`; queue + index + play mode + last position persist across restarts.
- Continuous playback: auto-advance at end of file; play modes 顺序 / 列表循环 / 单曲循环 / 随机.
- New standalone TRANSPORT panel: 上一曲 / 播放暂停 / 停止 / 下一曲 / 循环模式 / A-B 循环 / 定时关闭 (30-90 min with 10 s fade out), shows track n/N and time.
- Keyboard: PageUp/PageDown prev/next, `.` stop.
- Resume last file at saved position (paused) on startup.

## v36 — Follow-camera orientation fix
- Speaker boxes billboard toward the camera only while "FOLLOW camera" is ON; turning it OFF restores their room-facing orientation (position still snaps back to world layout as before).

## v35 — Follow-camera speaker visuals
- Speaker boxes now billboard toward the viewer (yaw only) every frame, so with "FOLLOW camera" on the box/driver keeps facing the camera while the array orbits with the view; positions remain rigidly attached to the camera pose.

## v34 — Fixes from code review
- **Cache LRU direction fixed** (v33 sorted newest-first and evicted the most recently used entries first; now evicts oldest-first).
- EQ: bands at 0 dB are skipped on the audio thread in binaural mode too (matches SpeakerMixer; less CPU).
- Voice AudioSource priority set to 0 (highest).

## v33 — Maintenance fixes
- **LFE latency compensation**: the bass-management sum is computed from the previous audio callback block (cross-source ordering), which used to leave the LFE 10–20 ms behind the main channels. All channels now take a uniform one-block input delay, so the LFE's own track lines up with the bass sum and everything stays sample-aligned.
- **Decoded-PCM cache budget**: LRU cleanup of `%TEMP%\SpatialTheater` (default quota 6 GB) runs at startup and after each decode; the currently loaded file is never evicted, and cache hits touch the directory timestamp.
- **Build deps script**: `tools/fetch-deps.ps1` downloads FFmpeg + Steam Audio 4.8.1 into place (README documents the fixed versions/URLs).

## v32 — Speaker output modes
- New **OUTPUT** cycle in the SPATIAL card: Binaural (HRTF, default) → 5.1 real speakers → 7.1 real speakers.
- New `SpeakerMixer`: custom procedural multi-channel clip (`AudioClip.Create` streaming callback) that performs the per-voice DSP (12-band EQ, bass management, per-channel gain/mute/delay) and maps channels 1:1 onto the physical output device.
- 5.1: FL/FR/FC/LFE/SL/SR; extra surround and height channels are folded into SL/SR (×0.71). 7.1: FL/FR/FC/LFE/SL/SR/BL/BR.
- Automatic fallback to binaural when the Windows output device is not configured for 5.1/7.1 (with a red hint in the panel).
- CLI: `-out=5.1|7.1|binaural`. Settings version 5 (`outputMode`).

## v31 — EQ & panel layout
- 12-band full-range EQ (20 Hz – 16 kHz, ±12 dB, RBJ peaking biquads) running before bass management on every channel.
- 12-detent crossover panel; `Q`/`E` adjust the selected EQ band ±1 dB (`Shift+Q/E` rotates the view).
- All three control panels placed on the right side; all panels draggable with persisted positions.

## v24–v27 — Big-screen lyrics
- NetEase-style lyric page on the theater screen (current line highlighted, smooth scroll, progress bar, title/source).
- Sources: same-name `.lrc` (UTF-8 / UTF-16 / GBK), embedded tags, online lookup via music.163.com.
- `L` toggles lyrics; hidden automatically for video files.

## v20–v22 — Bass management / LFE
- LFE playback gain (+16 dB) applied to the whole LFE output, tanh soft limiter.
- LFE volume range widened to −25…+30 dB; other channels −12…+6 dB.

## v6–v19 — Scenes & look
- Three scenes: theater, glass ocean window, ocean platform (walkable beach, animated ocean, grass, trees, fireflies).
- Frosted-glass control panel (custom GlassUI shader), per-channel delay alignment, full-bed upmix ("ALL CH"), distance/reverb controls.

## v4–v5 — Core
- ffmpeg decode → per-channel streamed PCM → Steam Audio HRTF spatialization, bass management, per-channel mixer panel, desktop/VR modes.
