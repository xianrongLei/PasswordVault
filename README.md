# PasswordVault

Windows 原生密码管理器（开发中）。规格书：`plan.md`；开发总指令：`start.md`。

- 技术栈：C# / .NET 10 LTS / WPF / ASP.NET Core Minimal API / SQLite / Dapper / AES-256-GCM / Argon2id
- 当前进度：**阶段 6（测试与交付）已完成 —— 第一版全部 6 个阶段完成**

## 环境要求

- Windows 10/11 x64
- .NET 10 SDK（`winget install Microsoft.DotNet.SDK.10`）

## 常用命令

```bash
# 还原（生成/校验 packages.lock.json）
dotnet restore

# Debug / Release 编译
dotnet build -c Debug
dotnet build -c Release

# 运行全部测试
dotnet test -c Release

# 本地运行
dotnet run --project src/PasswordVault.Desktop

# 自包含单文件发布（WPF 需实际验证，见规格书 11.4）
dotnet publish src/PasswordVault.Desktop -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

## 运行时数据

程序运行后数据全部位于 `%LOCALAPPDATA%\PasswordVault\`（data / backups / logs / config；
可用注册表 `HKCU\Software\PasswordVault\DataRoot` 改到其它盘，实际根 = `DataRoot\PasswordVault`），
与程序目录完全分离，可整体迁移。

## 开发阶段

1. **项目基础设施** ✅（Solution、依赖关系、配置、Serilog、单实例、自启动、Release 发布）
2. **加密与数据库** ✅（SQLite+版本化迁移、Argon2id、AES-256-GCM、DEK/KEK 信封加密、初始化/解锁/锁定/主密码轮换、加密安全测试）
3. **核心业务** ✅（CRUD、收藏、分类标签、内存搜索索引、CSV/JSON 导入、加密备份恢复）
4. **Windows GUI** ✅（WPF 主窗口三态界面、系统托盘、全局快捷键 Ctrl+Shift+P/L/N、密码生成器、剪贴板定时清除、自动锁定/锁屏锁定、导入/备份/恢复对话框）
5. **HTTP API** ✅（Kestrel 仅监听 127.0.0.1、Token SHA-256 哈希+固定时间比较、Scope 授权、Host 头校验防 DNS Rebinding、限流、Cache-Control: no-store、搜索/读取/reveal/写入/锁定/Token 管理、GUI 设置页 Token 管理、端到端 curl 验证）
6. **测试与交付** ✅（156 项自动化测试：单元/API 集成/加密/数据库损坏与迁移恢复；GUI 深色+浅色主题渲染核验；便携式发布 `dist\PasswordVault\`；用户手册 `docs\user-manual.md`；CLI `--init` / `--create-token`）

## 界面主题

- 深色 / 浅色 / 跟随系统（默认），设置页即时切换；标题栏随主题同步（DWM）。
- 现代控件样式（扁平圆角、悬停/聚焦状态），零额外第三方 UI 依赖。

## 便携发布与命令行

- 便携发布目录：`dist\PasswordVault\`（自包含单文件 + 原生依赖 + README.txt，免安装）。
- 命令行：`PasswordVault.exe --init "<主密码>"`（无人值守初始化）、
  `PasswordVault.exe --create-token "<名称>"`（创建 Agent Token，明文打印一次）。
- 用户手册：`docs\user-manual.md`。
