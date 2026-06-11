# App Icon Design

**Date:** 2026-06-11
**Status:** Approved

## Overview

为 IPModifier 应用添加自定义图标，用于窗口标题栏和系统托盘。

## Icon Design

**视觉设计：**
- 两个交错叠放的圆角菱形（旋转 ±15°），分别使用 Windows 11 系统蓝 `#0078D4` 和浅蓝 `#60CDFF`
- 每个菱形色块内部居中显示白色加粗 "IP" 文字
- Segoe UI 字体，Fluent Design 圆角语言
- 双层结构象征新旧 IP 切换

**尺寸规格：**
- 16×16 — 系统托盘
- 32×32 — 标题栏 / 小图标
- 256×256 — 完整图标 / 任务栏

## Implementation Plan

### 1. 生成 .ico 文件
- 编写一次性生成脚本（C# 控制台或 PowerShell + System.Drawing），绘制双层菱形 + IP 文字
- 输出多分辨率 `.ico` 文件到 `AutoIpChanger/Resources/app.ico`

### 2. 嵌入项目资源
- 将 `app.ico` 添加到 `.csproj`，配置为 Win32 嵌入资源
- 移除 WinForms 隐式全局 using 后确保 System.Drawing 可用

### 3. 窗口标题栏图标
- 在 `MainWindow.xaml` 的 `FluentWindow` 上设置 `Icon` 属性，指向嵌入的图标资源
- WPF-UI 的 TitleBar 会自动显示该图标

### 4. 系统托盘图标
- `MainWindow.xaml.cs` 中 `CreateTrayIcon()` 已使用 `Icon.ExtractAssociatedIcon()` 提取 exe 图标
- exe 嵌入 .ico 后托盘自动获取，无需额外代码改动

### Files Changed
- `AutoIpChanger/Resources/app.ico` — 新增
- `AutoIpChanger/AutoIpChanger.csproj` — 添加资源引用
- `AutoIpChanger/MainWindow.xaml` — 设置 Icon 属性
