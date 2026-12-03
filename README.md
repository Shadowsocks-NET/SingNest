# sing-box GUI

一个用 **C# / .NET 11 + Avalonia 12** 编写的跨平台 sing-box 桌面客户端，纯 C# 构建界面（不使用 XAML），交互与信息架构参考 [ShadowsocksGoGui](https://github.com/Shadowsocks-NET/ShadowsocksGoGui)。

支持 Windows / Linux / macOS，提供配置管理、订阅转换、路由与规则集、内核进程管理、Clash API 流量与延迟、系统代理、托盘、开机启动、中英双语和明暗主题。

## 功能

### 概览
- 一键连接 / 断开，启动时自动注入 Clash API 与日志配置。
- TUN 模式与系统代理开关。
- 实时上/下行速率、累计流量、活动连接数、运行时长。
- 内核日志实时输出（自动清理 ANSI 颜色码）、复制、清空。
- 当前配置摘要与 `sing-box check` 校验。

### 配置
- 多配置文件管理：新建、复制、重命名、删除、导入 JSON、搜索。
- 节点编辑：Shadowsocks、VMess、VLESS、Trojan、Hysteria2、TUIC、SOCKS、HTTP。
- 代理组：selector / urltest，显示成员数量与当前选择，支持切换。
- 延迟测试：内核运行时通过 Clash API，未运行时回退 TCP 连接测试。
- 路由：修改 `route.final`、增删路由规则，统一使用 sing-box 1.11+ 的 `action` 写法。
- 入站：一键添加 Mixed / TUN。
- JSON 源码编辑：格式化、校验、保存、重新载入。

### 订阅
- 支持 Clash YAML、sing-box JSON、Base64 节点列表、分享链接（ss / vmess / vless / trojan / hysteria2 / tuic / socks / http）。
- 自动转换为完整的 sing-box profile 并缓存，支持节点预览、转换警告、导入为配置。
- 自定义 User-Agent，支持 `file://` 与本地路径，方便离线导入。
- 订阅更新与节点数量统计。

### 规则集
- 远程 `.srs` 下载与本地缓存。
- 本地 source 规则编辑：`domain:` / `suffix:` / `keyword:` / `regexp:` / CIDR。
- 调用 `sing-box rule-set compile` 编译为 `.srs`。
- 挂载到配置 `route.rule_set`，可顺带创建引用规则。
- 内置 geosite-cn / geoip-cn / geosite-geolocation-!cn 三个官方预设（使用 jsDelivr 镜像）。

### 设置
- 内核路径、自动查找、下载最新版、检查更新与版本显示。
- 主题（跟随系统 / 浅色 / 深色）与界面语言（简体中文 / English），切换后即时重建界面。
- 开机启动、启动时最小化、关闭到托盘、托盘图标、启动后自动连接。
- Mixed / Clash 端口、Clash secret、允许局域网。
- 系统代理（Windows）、延迟测试 URL、数据目录、日志、恢复默认。
- 系统代理开启前的原始设置会备份；异常退出后下次启动自动恢复，正常退出时自动关闭。

## 截图

浅色主题：

![light](docs/screenshot-light.png)

深色 + English：

![dark](docs/screenshot-dark.png)

## 技术栈

| 组件 | 版本 |
| --- | --- |
| .NET | 11 |
| Avalonia | 12.2.1 |
| YamlDotNet | 18.1.0 |
| sing-box | 1.14.x（运行时下载，不随仓库分发） |

界面完全由 C# 构建：`App` → `MainWindow` → `PageBase` 子页面；`Ui` 提供 Card / Button / Badge / Input / Combo / Switch 等构建器；`Palette` 提供明暗两套画刷；`Branding` 在运行时绘制应用与托盘图标。

## 快速开始

### 环境要求

- .NET SDK **11.0** 或更高。
- Windows 10/11、主流 Linux 桌面或 macOS 13+。
- TUN 模式需要管理员 / root 权限；Windows 下应用可请求 UAC 重启。

### 构建与运行

```powershell
dotnet build SingboxGui.slnx -c Debug
dotnet run --project src/SingboxGui/SingboxGui.csproj
```

如果系统只安装了 .NET 运行时而没有 SDK，请先安装 SDK；或者直接使用 release 中的自包含版本。

### 首次使用

1. 打开「设置 → 内核」，点击「下载最新版」，或手动指定 `sing-box` 可执行文件。
2. 在「配置」中新建配置，或到「订阅」添加机场 / Clash YAML / 分享链接。
3. 回到「概览」选择配置并点击「连接」。
4. 需要全局代理时开启 TUN（管理员）或系统代理（Windows）。

### 自包含发布

```powershell
dotnet publish src/SingboxGui/SingboxGui.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o publish/win-x64
```

产物在 `publish/win-x64`，可直接分发，无需目标机器预装 .NET。

## 数据目录

默认位置：

| 平台 | 路径 |
| --- | --- |
| Windows | `%APPDATA%\SingboxGui` |
| Linux | `~/.config/SingboxGui` |
| macOS | `~/Library/Application Support/SingboxGui` |

可用环境变量 `SINGBOX_GUI_HOME` 覆盖，便于便携使用或自动化测试。

```
SingboxGui/
├─ settings.json          # 设置
├─ profiles/              # 配置 JSON、index.json、sing-box cache.db
├─ subscriptions/         # 订阅索引与转换后的 profile 缓存
├─ rules/                 # 规则集库、.srs 与 source 文件
├─ core/                  # 下载的 sing-box 内核
├─ run/                   # 运行时注入后的配置
├─ logs/gui.log           # GUI 日志
└─ cache/                 # 预留缓存目录
```

## 项目结构

```
src/SingboxGui/
├─ App.cs                 # Avalonia Application，主题与主窗口创建
├─ AppServices.cs         # 全局服务容器
├─ Program.cs             # 入口、单实例互斥
├─ Models/                # AppSettings、ProfileInfo、ProxyNode 等
├─ Services/
│  ├─ AppPaths.cs         # 数据目录
│  ├─ SettingsService.cs  # 设置读写（防抖）
│  ├─ ProfileService.cs   # 配置 CRUD、索引与默认模板
│  ├─ ConfigFactory.cs    # 默认配置、运行时注入、TUN 入站
│  ├─ CoreService.cs      # 内核进程、校验、日志、状态
│  ├─ ClashApiClient.cs   # /traffic /connections /proxies /delay
│  ├─ SystemProxyService.cs
│  ├─ AutostartService.cs
│  ├─ CoreDownloadService.cs
│  ├─ LinkParser.cs       # 分享链接解析
│  ├─ ClashConverter.cs   # Clash YAML → sing-box outbounds/rules
│  ├─ SubscriptionService.cs
│  ├─ RuleSetService.cs
│  └─ Localization.cs
├─ Ui/                    # Palette、Icons、Ui 构建器、Branding
└─ Views/                 # MainWindow、对话框、五个页面
```

## GitHub Actions

- `.github/workflows/build.yml`：push / PR 编译。
- `.github/workflows/release.yml`：推送 `v*` 标签后，构建 Windows / Linux / macOS 的 x64 与 arm64 自包含单文件包，并创建 GitHub Release。

```bash
git tag v1.0.0
git push origin v1.0.0
```

## 已验证

在 Windows 11 x64 上完成以下回归：

- 自包含单文件 `SingboxGui.exe` 直接启动，无需预装 .NET。
- 默认配置首次生成并通过 `sing-box check`；连接后 Clash API `/version` 可访问，Mixed 入站可代理 HTTPS。
- Clash YAML 订阅（2 节点 / 3 组 / 6 条规则）转换、校验并导入为配置。
- 规则集远程下载、挂载 `route.rule_set`、创建引用规则后再次通过校验。
- 单实例、`--replace` 管理员接管、关闭到托盘与再次唤起。
- 系统代理开关实际写入并恢复 WinINET 设置；异常退出后下次启动自动恢复。
- 浅色/深色主题与中英文界面切换。

## 已知限制

- TUN 需要管理员 / root；Windows 下由应用触发 UAC，Linux/macOS 需要以相应权限启动。
- 系统代理自动配置目前仅实现 Windows（WinINET 注册表 + `InternetSetOption`）。
- 未内置 sing-box 内核，首次使用需要下载或手动指定。
- 规则集预设使用 jsDelivr 镜像；若网络同时阻断 GitHub 与 jsDelivr，请手动下载 `.srs` 后用「添加远程」导入。
- 不支持 sing-box 全部实验性特性；节点编辑器覆盖常用协议与传输，复杂配置可直接在 JSON 页编辑。

## 致谢

- [SagerNet/sing-box](https://github.com/SagerNet/sing-box)
- [Shadowsocks-NET/ShadowsocksGoGui](https://github.com/Shadowsocks-NET/ShadowsocksGoGui)
- [AvaloniaUI](https://avaloniaui.net/)
