[English](README.en.md) | [**简体中文**](README.md)

# PasswordVault

**Windows 原生 · 本地优先 · 完全离线**的密码管理器——WPF 图形界面与本地 HTTP API 共享同一套核心，**AI Agent 可以通过 Token 授权安全地检索密码**。

单文件 exe、零运行时安装、数据就在你自己的磁盘上。

![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET%2010-LTS-512BD4)
![Tests](https://img.shields.io/badge/tests-170%20passed-4c1?logo=xunit)
![Encryption](https://img.shields.io/badge/encryption-Argon2id%20%2B%20AES--256--GCM-green)
![Zero cloud](https://img.shields.io/badge/cloud-0-orange)

## 界面

| 主界面（列表 + 详情） | 编辑记录 |
|---|---|
| <img src="assets/screenshots/main.png" width="430"> | <img src="assets/screenshots/edit.png" width="280"> |

| 设置（含数据目录迁移） | Agent Token 创建 | 快速搜索（Ctrl+Shift+P） |
|---|---|---|
| <img src="assets/screenshots/settings.png" width="260"> | <img src="assets/screenshots/token.png" width="230"> | <img src="assets/screenshots/search.png" width="280"> |

*英文界面截图见 [README.en.md](README.en.md)。*

## 🤖 AI Agent 原生接入（核心亮点）

市面上的密码管理器要么把 Agent 挡在门外，要么给一把"主密码级"的全权限钥匙。PasswordVault 给的是**最小权限的本地 API**：

- **只监听 `127.0.0.1`**：不暴露局域网；Host 头校验防 DNS Rebinding、无通配 CORS、请求限流、`Cache-Control: no-store`。
- **7 档细粒度权限**：`vault:status / search / read / reveal / write / delete / admin`。给 Agent 的 Token 默认**只读**——能查账号、能取密码，但删不掉、改不了、也管不了 Token。
- **Agent 永远无法解锁**：解锁只能在 GUI 输入主密码。保险库锁着时，所有 Token 一律收到 `VAULT_LOCKED`——本机恶意进程即使偷到 Token 也读不走锁着的库。
- **Token 只存哈希**：明文仅创建时展示一次；泄露只能撤销重建，无法从数据库反推。
- **CLI 自助建权**（无人值守场景）：

  ```bash
  PasswordVault.exe --create-token "Hermes Agent" --scopes vault:search,vault:read,vault:reveal
  ```

Agent 侧接入只需一个 Bearer Token：

```bash
BASE=http://127.0.0.1:18765/api/v1
curl -H "Authorization: Bearer $TOKEN" "$BASE/search?q=github"
curl -H "Authorization: Bearer $TOKEN" "$BASE/passwords/<id>"
curl -X POST -H "Authorization: Bearer $TOKEN" "$BASE/secrets/<id>/reveal"
```

<details>
<summary>完整路由表</summary>

| 方法 | 路径 | 所需权限 |
|---|---|---|
| GET | `/health` | 无需认证（仅存活探测） |
| GET | `/vault/status` | status |
| GET | `/search?q=&category=&tag=&favorites=` | search |
| GET | `/passwords/{id}` | read |
| POST | `/secrets/{id}/reveal` | reveal |
| POST / PUT | `/passwords`、`/passwords/{id}` | write |
| DELETE | `/passwords/{id}` | delete |
| GET / POST / DELETE | `/tokens`、`/tokens/{id}` | admin |
| POST | `/vault/lock` | admin |

</details>

## 🔐 安全模型

| 层 | 实现 |
|---|---|
| 密钥派生 | Argon2id（内存/迭代参数按规格书基准调优） |
| 密钥架构 | 主密码 → KEK → 包裹 DEK（信封加密：改主密码无需重加密全部数据） |
| 数据加密 | 整条记录 JSON → AES-256-GCM，**数据库文件不含任何明文**（含标题、URL、备注） |
| 剪贴板 | 复制密码 N 秒后自动清除；Win11 22H2+ 同时清系统剪贴板历史（Win+V） |
| 审计 | 每次 CRUD / 解锁 / Token 调用写本地审计日志，日志永不记录密码明文 |
| 依赖 | 全部固定版本 + `packages.lock.json`；无自制加密算法，仅用经审定的库 |

## ✨ 功能

- 暗黑主题（跟随系统/浅色/深色即时切换）、**双语界面（English / 中文，可跟随系统或强制指定，即时切换）**、全键盘快捷键、托盘常驻 + 开机静默自启
- 分类 / 标签 / 收藏 / 实时搜索 / `Ctrl+Shift+P` 快速搜索浮窗
- 密码生成器（长度 / 字符集 / 避开易混淆字符）、**修改主密码**（验证旧密码即时轮换密钥，记录无需重新加密）
- 批量删除（多选 + 单事务）、CSV 导入（Bitwarden / Chrome 格式预览）、`.pvb` 加密备份
- **数据目录可选**：设置里直接迁移到任意盘（NAS / 云同步盘），不写死 AppData
- 空闲自动锁定（含「永不锁定」档）+ Windows 锁屏联动锁定

## 📦 下载与安装

到 [Releases](../../releases) 下载：

- **PasswordVault-Setup-x.y.z.exe** — 安装版（开始菜单快捷方式，可勾选开机自启）
- **PasswordVault-x.y.z-portable-win-x64.zip** — 便携版，解压即用（自包含 .NET，无需安装运行时）

首次启动设置主密码即可。**主密码无法找回**——忘了只能重置保险库。

## 🛠️ 从源码构建

要求：Windows 10/11 x64 + [.NET 10 SDK](https://dotnet.microsoft.com/)。

```bash
dotnet restore          # 依赖版本全部锁定（packages.lock.json）
dotnet build -c Release
dotnet test  -c Release # 170 个测试
dotnet publish src/PasswordVault.Desktop -c Release -r win-x64 \
    --self-contained true -p:PublishSingleFile=true -o publish
```

## 🗂️ 项目结构

```
src/
  PasswordVault.Core/           # 领域模型、接口、配置（不依赖 UI / SQLite）
  PasswordVault.Security/       # Argon2id、AES-GCM、信封加密、密钥管理
  PasswordVault.Infrastructure/ # SQLite(Dapper)、仓储、备份、导入、配置加载
  PasswordVault.Api/            # ASP.NET Core Minimal API（内嵌于同一进程）
  PasswordVault.WinRT/          # Win11 剪贴板历史清理投影
  PasswordVault.Desktop/        # WPF GUI（单进程三入口：GUI + API + CLI）
tests/                          # 4 个测试工程，170 用例
docs/                           # 用户手册、架构文档
plan.md / start.md              # 技术开发规格书 / 开发纪律
```

架构红线：GUI 与 API 共用同一套 Core 业务，**不存在两套实现**；GUI 不直接碰 SQL，API 不绕过仓储。

## 🗺️ Roadmap

- [ ] MCP Server（Agent 免 HTTP 直连）
- [ ] 浏览器扩展自动填充
- [ ] DPAPI 免主密码快速解锁（Windows Hello 风格）
- [ ] 多设备同步（基于 `.pvb` 加密备份的合并协议）

## 📄 License

[MIT](LICENSE)
