# 系统录音 · System Audio Recorder (Windows)

轻量 Windows 系统音频录制与简易编辑工具。录下电脑正在播放的声音，扬声器照常出声。

这是 macOS 版 [system-audio-recorder](https://github.com/jerrykimo/system-audio-recorder) 的 Windows 原生同款，保持同样极简克制的界面与即开即用体验。

**作者：Wayne Wang（GitHub：[@jerrykimo](https://github.com/jerrykimo)）**

## 功能

- **一键系统内录**：点击开始录制、停止并保存，带大号计时器、实时电平条与文件大小提示。
- **纯净捕获，扬声器照常出声**：直接调用 Windows 底层 WASAPI Loopback 接口，只录系统声音，不录麦克风、不录屏幕、不弹共享确认窗。
- **自动音量还原**：针对无硬件音量芯片的播放设备（如数字/光纤输出 S/PDIF），录制时自动抵消 Windows 软件主音量衰减，确保录出的音量与实际播放响度一致。
- **静音保活不断流**：内置 WASAPI 静音保活时钟，视频暂停或短暂静音时时间轴依旧连续不跳秒。
- **标准无损输出**：48 kHz、16-bit、双声道 WAV，流式落盘并每 2 秒刷新文件头防断电损坏；默认保存到桌面「系统录音」文件夹，支持自定义目录并自动记忆。
- **内置简易编辑器**：支持打开刚录完的音频或任意已有 WAV 文件：
  - **横纵双向缩放波形**：支持横向时间轴放大（`1x ~ 64x`，滚轮/按钮缩放，带时间刻度尺与平移滚动条）和纵向幅度显示放大（`1x ~ 16x`，`Ctrl + 滚轮`/按钮，不改变实际音量），窗口可拉大或最大化
  - **暂停游标留在原地**：点击波形落位、空格键随时播放/暂停且游标稳停原地，方向键可微调游标
  - **多种剪切方式与多步撤销**：以游标位置一键「删左边」「删右边」「从游标切分」（一分为二导出两段），或拖拽/设起终点框选中间区域一键「剪掉中间」（接缝处 3ms 微淡化防爆音），支持 `Ctrl + Z` 多步撤销
  - **音量调节与保存**：滑块调节 `0% ~ 300%` 音量（实时显示分贝与过载标红提示）或一键「自动平衡」，支持另存为新文件或安全覆盖原文件
- **零依赖、单文件**：基于 Windows 10/11 自带的 .NET Framework 4.x 原生编译，独立 `系统录音.exe` 仅约 115 KB，无第三方依赖、无联网功能。

## 下载与使用

系统要求：**Windows 10 / Windows 11**（系统自带 .NET Framework 4.x，无需安装额外运行库或虚拟声卡）。

1. 在 [Releases](https://github.com/jerrykimo/system-audio-recorder-win/releases/latest) 下载 `SystemAudioRecorder-Windows-x64.zip`，解压后将 `系统录音.exe` 放到任意位置（例如桌面）。
2. 双击打开 `系统录音.exe`，点击 **「开始录制」**。
3. 播放需要录制的声音，确认电平条正常跳动。
4. 点击 **「停止并保存」**，可点 **「显示」** 在文件夹中定位文件，或点 **「编辑」** 直接剪切与调节音量。

> 提示：预编译可执行文件未经商业代码签名证书签名，首次打开时 Windows SmartScreen 可能提示「Windows 已保护你的电脑」，点击「更多信息 → 仍要运行」即可，也可按下文 1 秒从源码自行构建。

## 从源码构建

Windows 10 / 11 自带 `.NET Framework 4.x` 编译器（`csc.exe`），无需安装 Visual Studio 或其他 SDK：

```powershell
git clone https://github.com/jerrykimo/system-audio-recorder-win.git
cd system-audio-recorder-win
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

构建完成后会在当前目录生成独立单文件 `系统录音.exe`，同时支持用 `tools\IconGen.cs` 重新生成多尺寸图标 `AppIcon.ico`。

## 排障与静默自检

- **录不到声音**：确认电脑正在播放声音且系统未静音；如果录制中途切换了耳机或扬声器，请停止后重新开始录制。
- **4 GB 上限**：经典 WAV 文件大小上限约 4 GB，达到上限时会自动停止并保存。
- **命令行自检**（静默运行，不发声，结果写入 JSON）：

```powershell
# 检测系统录音通道与 WAV 写入
.\系统录音.exe --self-test "$env:TEMP\sysrec-check.wav"

# 检测剪切与音量调节核心
.\系统录音.exe --self-test-edit "$env:TEMP\sysrec-edit-check"
```

## 更新日志

版本迭代记录见 [CHANGELOG.md](CHANGELOG.md) 与 [Releases](https://github.com/jerrykimo/system-audio-recorder-win/releases)。

## 开源与署名

Copyright © 2026 **Wayne Wang（GitHub：@jerrykimo）**。

本项目采用 [MIT License](LICENSE)。允许使用、修改和再分发（包括商业用途）；分发本项目或其重要组成部分时，必须保留上述版权署名和完整许可证声明。

Issues 和改进建议欢迎提交到本仓库。
