# AutoIpModifier

自动 IP 修改工具 —— 当检测到 APIPA（自动专用 IP 寻址）时，自动将网络适配器切换到指定的静态 IP 配置。

## 功能

- 🖥️ **WPF-UI 现代界面** — 基于 [WPF-UI](https://github.com/lepoco/wpfui) 构建
- 🔄 **APIPA 自动修改** — 检测到 169.254.x.x 地址时自动切换配置
- ⚙️ **IP 配置管理** — 支持自定义 IP、子网掩码、网关、DNS
- 📋 **IP 黑名单** — 避免冲突的 IP 地址列表
- 💾 **JSON 配置存储** — 持久化保存配置
- 🪟 **浮动窗口** — 迷你悬浮窗，实时显示当前 IP

## 系统要求

- Windows 7/8/10/11
- .NET Framework 4.8
- 管理员权限（修改网络配置需要）

## 构建

```bash
# 使用 MSBuild
msbuild AutoIpModifier.sln /p:Configuration=Release

# 或使用 Visual Studio
# 打开 AutoIpModifier.sln → 生成 → 生成解决方案
```

## 使用

1. 以管理员身份运行 `AutoIpModifier.exe`
2. 配置目标 IP、子网掩码、网关、DNS
3. 选择网络接口
4. 启用「APIPA 自动修改」即可自动检测并切换

## 项目结构

```
AutoIpModifier/
├── Services/           # 核心服务
│   ├── AutoModifyService.cs     # 自动修改逻辑
│   ├── NetworkAdapterService.cs # 网络适配器管理
│   ├── NetworkConfigService.cs  # IP 配置读写
│   └── PingService.cs           # 网络连通性检测
├── Script/             # 数据模型
│   ├── Config.cs                # 配置模型
│   └── Save/                    # JSON 序列化
└── IconGenerator/      # 图标生成工具
```

## 许可

MIT License