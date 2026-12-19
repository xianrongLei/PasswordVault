# PasswordVault 架构说明

## 定位

Windows 原生单机密码管理器：单进程、双入口（WPF GUI + 本地 HTTP API）、统一业务核心。
详细规格见仓库根 `plan.md`（技术开发规格书 V1.0）。

## 进程模型

```
PasswordVault.exe（单实例，用户登录后由任务计划程序自启动）
├── WPF GUI（用户操作）
├── HTTP API（Kestrel，127.0.0.1:18765，Agent 调用）——阶段 5 实装
└── 统一业务核心（Core）
        └── SQLite（%LOCALAPPDATA%\PasswordVault\data\vault.db）
```

## 项目与依赖方向

| 项目 | TFM | 引用 |
|---|---|---|
| PasswordVault.Core | net10.0 | 无（不引用任何其它项目） |
| PasswordVault.Infrastructure | net10.0-windows | Core |
| PasswordVault.Api | net10.0 | Core（+ ASP.NET Core 框架） |
| PasswordVault.Desktop | net10.0-windows | Core、Infrastructure、Api |

强制规则：

- GUI 不允许直接执行 SQL；API 不允许绕过 Repository 访问数据库。
- 数据库访问只存在于 Infrastructure/Repositories。
- Desktop 是单进程宿主：持有 ApiHost 与 Vault 状态，GUI 与 API 调用同一套 Core 服务。

## 用户数据目录（与程序目录分离）

```
%LOCALAPPDATA%\PasswordVault\
├── data\vault.db        # SQLite（WAL）
├── backups\             # 加密备份（.pvb）
├── logs\vault.log.*     # Serilog 按天滚动，UTF-8
└── config\appsettings.json
```

配置文件中禁止出现主密码、DEK、API Token 明文。

## 安全基线（阶段 1 已落实部分）

- API Host 配置强制回环（加载时兜底 + ApiHost 构造时二次防御）。
- 日志纪律：禁止输出密码、主密码、Token、密钥。
- 单实例：命名 Mutex（`Local\`），第二实例通知主实例显示窗口后退出；Mutex 遗弃可接管。
- 自启动：HKCU Run 键（当前用户登录时启动），无需管理员权限，可在配置中关闭。
  （实测本机非提升令牌下任务计划根目录拒绝创建任务，Run 键为等效登录触发机制，见 AutostartManager 注释。）

## 依赖管理

- 集中版本管理：`Directory.Packages.props`（CPM），所有 NuGet 版本固定。
- `RestorePackagesWithLockFile=true`，提交 `packages.lock.json`。
- 依赖按阶段引入：Dapper / Microsoft.Data.Sqlite / Argon2（阶段 2），CommunityToolkit.Mvvm / 托盘（阶段 4）。
