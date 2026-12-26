# 测试设备 / Test Devices

> 本文件记录日常测试 BinauralStudio 用的硬件与音频链路；版本说明里的听感结论都来自这套设备。
> 测试环境更新时改这里（并注明日期）。

## 测试主机（更新 2026-12-26）

- 台式 PC，Windows 11 24H2 x64（Unity 2022.3.22f1 构建，窗口 1920×1009 / 4K 屏）
- 音频接口：Realtek High Definition Audio（板载）+ Intel 智音技术（USB / 蓝牙）
- 主要听音设备：
  - **自带音响**（板载声卡输出）—— 房间感、低频、整体响度等常规回放参考
  - **拜雅 AVENTHO 300 头戴式耳机**（Beyerdynamic AVENTHO 300）—— 双耳 HRTF / 空间化 / 声像定位的主观听感；蓝牙连接会额外叠加链路延迟（约 150–300 ms）
- 虚拟声卡：**VB-Audio Virtual Cable**
  - `CABLE Input`（2ch / 48 kHz）：立体声虚拟输入
  - `CABLE In 16ch`（16ch / 192 kHz / 24 bit，`dwChannelMask=0`）：多声道虚拟输入（QQ 音乐 Dolby / 多声道播放器）
  - `CABLE Output`：本程序「虚拟声卡 LINE IN」采集端
- 其它存在但非主用：NVIDIA High Definition Audio（HDMI/DP）、Steam Streaming Microphone、THX Spatial

## 测试用途对应

| 设备 | 用于验证 |
|---|---|
| 自带音响 | 普通回放、整体平衡、低频/分频、无 HRTF 参照 |
| 拜雅 AVENTHO 300 | 双耳渲染（HRTF / 反射 / 声场定位）、电平/声像主观判断 |
| VB-Audio Virtual Cable（2ch / 16ch） | 虚拟声卡实时输入链路（采集、多声道映射、延迟与卡顿） |

## 测试音频素材

- 程序内置：`StreamingAssets/Audio/test_5.1.flac`、`test_7.1.flac`、`test_7.1.4_sequence.wav`、`test_bass.flac` 等
- 自备音响测试曲（逐声道定位用）
- 自备 16 声道素材 / QQ 音乐 Dolby（经虚拟声卡多声道输入）

## 移动端（辅助）

- iQOO Z11 Turbo（OriginOS 16 / Android 16）
- 联想拯救者 Y700 四代（TB322FC，Android 16，已 root）
