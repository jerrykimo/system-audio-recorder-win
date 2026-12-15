<div align="center">

<img src="AppIcon.png" alt="系统录音图标" width="88" height="88" />

# 系统录音 · System Audio Recorder (Windows)

**轻量、极简、零依赖的 Windows 系统声音内录与简易波形编辑工具**  
*Lightweight Windows system audio loopback recorder & waveform editor (~130 KB single EXE, zero dependencies).*

[![Release](https://img.shields.io/github/v/release/jerrykimo/system-audio-recorder-win?label=下载最新版&color=2563eb)](https://github.com/jerrykimo/system-audio-recorder-win/releases/latest)
[![Platform](https://img.shields.io/badge/平台-Windows%2010%20%2F%2011-0ea5e9)](#下载与使用)
[![Size](https://img.shields.io/badge/单文件体积-~130%20KB-10b981)](#核心特性)
[![Format](https://img.shields.io/badge/输出格式-48%20kHz%2016--bit%20WAV-6366f1)](#核心特性)
[![License](https://img.shields.io/badge/License-MIT-64748b)](LICENSE)

[下载使用](#下载与使用) · [界面预览](#界面预览) · [编辑器快捷键](#编辑器快捷操作) · [从源码构建](#从源码构建) · [更新日志](CHANGELOG.md) · [macOS 版](https://github.com/jerrykimo/system-audio-recorder)

</div>

---

录下电脑正在播放的声音，扬声器照常出声；录完可直接在内置波形编辑器里精剪和调音量。  
这是 macOS 版 [system-audio-recorder](https://github.com/jerrykimo/system-audio-recorder) 的 Windows 原生同款，保持同样克制干净的界面与打开即用体验。

**作者：Wayne Wang（GitHub：[@jerrykimo](https://github.com/jerrykimo)）**

## 界面预览

### 极简主界面 · 一键录制
打开即录，默认存到桌面「系统录音」文件夹；录完直接点 **「编辑」** 或 **「显示」**。

<p align="center">
  <img src="docs/screenshot-main.png" alt="系统录音主界面" width="420" />
</p>

### 内置波形编辑器 · 横纵缩放与游标精剪
支持横向时间轴放大、纵向波幅显示放大、暂停游标留在原地、实时时间标签、删左/删右/剪掉中间/一分为二切分、多步撤销与音量平衡。

<p align="center">
  <img src="docs/screenshot-editor.png" alt="内置简易波形编辑器" width="760" />
</p>

## 核心特性

- **打开就能用，零外部依赖**：基于 Windows 10/11 系统自带的 `.NET Framework 4.x` 原生编译，独立 `系统录音.exe` 仅约 **130 KB**，无需装 Node/Python/运行库，无需虚拟声卡，无联网、无弹窗。
- **纯净系统内录（WASAPI Loopback）**：只抓取电脑正在播放的系统声音，不录麦克风、不录屏幕、不弹「屏幕共享」提示框，扬声器/耳机照常出声。
- **自动音量还原**：针对无独立硬件音量芯片的设备（例如光纤/数字音频输出 S/PDIF），录制时实时抵消 Windows 软件主音量衰减，确保录出来的音量与你实际听到的播放响度一致。
- **静音保活不断流**：内置 WASAPI 静音保活时钟，视频暂停或短暂静音时录音时间轴依旧连续不跳秒。
- **标准无损 WAV 流式落盘**：输出 `48 kHz`、`16-bit`、双声道标准 WAV，边录边写盘并每 2 秒刷新一次文件头防意外断电损坏；自定义保存目录自动记忆。
- **内置波形编辑器**：
  - **横纵双向缩放**：横向 `1x ~ 64x` 动态重采样（放再大也不糊），配顶部时间刻度尺与底部平移滚动条；纵向 `1x ~ 16x` 仅放大波形视觉高度，方便看清小声音且不改变真实音量。
  - **暂停游标留在原地**：黄色游标顶部自带跟随时间标签（精确到 `0.01` 秒），空格随时播放/暂停且游标稳停原地。
  - **多种剪辑与多步撤销**：一键「删左边」「删右边」「从游标切分」（拆分为第 1/2 段两份 WAV），或框选中间区域一键「剪掉中间」（接缝处 3 ms 微平滑防爆音），支持 `Ctrl + Z` 最多 20 步撤销。
  - **音量调节**：`0% ~ 300%` 滑块实时调节（显示分贝与过载标红提醒），或点 **「自动平衡」** 一键拉到合适响度且不破音。

## 编辑器快捷操作

| 操作 | 效果 |
| --- | --- |
| `鼠标左键单击波形` | 将黄色游标精准定位到点击处（播放中无缝跳转） |
| `按住鼠标左键拖动` | 在波形上拉出橙色选区（用于「剪掉中间」） |
| `Space`（空格） | 播放 / 暂停（**暂停时游标留在原地**，再按原地续播） |
| `鼠标滚轮` | 以指针位置为中心**横向放大 / 缩小**时间轴（`1x ~ 64x`） |
| `Ctrl + 滚轮` | **纵向放大 / 缩小**波形显示幅度（`1x ~ 16x`） |
| `Shift + 滚轮` | 横向放大后左右平移波形 |
| `←` / `→` 方向键 | 按当前缩放精度微调游标位置 |
| `Delete` | 剪掉当前橙色选中的中间片段并无缝拼接 |
| `Esc` | 取消当前选区 |
| `Ctrl + Z` | 撤销上一步剪切或删除（最多 20 步） |

## 下载与使用

系统要求：**Windows 10 / Windows 11**。

1. 前往 [Releases 页面](https://github.com/jerrykimo/system-audio-recorder-win/releases/latest) 下载 `SystemAudioRecorder-Windows-x64.zip`。
2. 解压后把 `系统录音.exe` 放到任意位置（例如桌面），双击直接打开。
3. 点击 **「开始录制」**，播放你想录制的声音，确认电平条正常跳动。
4. 点击 **「停止并保存」**，可在下方点 **「显示」** 定位文件，或点 **「编辑」** 直接剪切和调音量。

> **关于 Windows 安全提示**：预编译版本未经商业代码签名证书签名，首次双击时 Windows SmartScreen 可能提示「Windows 已保护你的电脑」，点击 **「更多信息 → 仍要运行」** 即可；你也可以按下文用 Windows 自带编译器 1 秒自行从源码构建。

## 从源码构建

Windows 10 / 11 系统自带 `.NET Framework 4.x` 编译器（`csc.exe`），**不需要安装 Visual Studio 或任何第三方 SDK**：

```powershell
git clone https://github.com/jerrykimo/system-audio-recorder-win.git
cd system-audio-recorder-win
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

约 1 秒即会在当前目录生成独立单文件 `系统录音.exe`。如需重新生成矢量图标 `AppIcon.ico`，删除原有 `.ico` 后重新运行 `build.ps1` 即可（由 `tools\IconGen.cs` 自动生成）。

## 排障与命令行自检

- **录不到声音**：确认电脑正在播放声音且系统未静音；如果录制中途插拔或切换了耳机/扬声器，请停止后重新开始录制。
- **文件大小上限**：经典 WAV 格式上限约 4 GB，接近上限时程序会自动停止并完整保存文件。
- **命令行静默自检**（全程不出声，结果输出为 JSON）：

```powershell
# 检测系统音频采集通道、软件音量补偿与 WAV 写入
.\系统录音.exe --self-test "$env:TEMP\sysrec-check.wav"

# 检测删左、删右、剪掉中间、撤销与音量缩放导出
.\系统录音.exe --self-test-edit "$env:TEMP\sysrec-edit-check"
```

## 更新日志

完整版本改动记录见 [CHANGELOG.md](CHANGELOG.md) 与 [Releases](https://github.com/jerrykimo/system-audio-recorder-win/releases)。

## 开源与署名

Copyright © 2026 **Wayne Wang（GitHub：@jerrykimo）**。

本项目采用 [MIT License](LICENSE)。允许使用、修改和再分发（包括商业用途）；分发本项目或其重要组成部分时，必须保留上述版权署名和完整许可证声明。

欢迎提交 Issues 和改进建议，如果这个小工具帮到了你，点个 ⭐ Star 支持一下！
