# PasswordVault 用户手册

Windows 原生本地密码管理器：单机、离线、数据全部保存在你自己的电脑上，
并为本地 AI Agent（如 Hermes）提供受 Token 授权的 HTTP 接口。

## 1. 运行模型

- 双击 `PasswordVault.exe` 即可运行，无需安装（自包含，绿色便携）。
- 程序常驻系统托盘：关闭主窗口只是隐藏，程序继续在后台运行。
  真正退出请用托盘右键菜单 →「退出程序」。
- 默认在当前 Windows 用户登录时自动启动（可在设置中关闭）。
- 所有数据位于 `%LOCALAPPDATA%\PasswordVault\`（data / backups / logs / config），
  可用注册表 `HKCU\Software\PasswordVault\DataRoot`（REG_SZ）改到其它盘（如 NAS 同步盘），
  实际数据根 = `DataRoot\PasswordVault`。建议把 `data\` 排除出云盘实时同步（SQLite 运行文件），
  异地备份交给 `backups\*.pvb` 加密备份即可。
  与程序所在目录完全分离，程序可随时移动或升级。

## 2. 首次使用：设置主密码

首次启动会显示初始化向导。主密码规则与铁律：

- 至少 8 位，不能是空密码或明显弱密码。
- **主密码无法找回**。遗忘后所有密码将无法解密（只能重建保险库）。
- 主密码只用于派生解密密钥，本身不写入数据库或日志。

设置完成后保险库处于解锁状态；下次启动或锁定后，需要在解锁界面输入主密码。

## 3. 锁定与解锁

| 方式 | 说明 |
| --- | --- |
| 手动锁定 | 主窗口「锁定」按钮 / 托盘菜单 / 全局快捷键 `Ctrl+Shift+L` |
| 空闲自动锁定 | 默认 15 分钟无操作（可设 5/10/15/30/60 分钟或永不） |
| 锁屏自动锁定 | Windows 锁屏时自动锁定（默认开启，可关） |
| 退出程序 | 退出时自动锁定并清除内存中的密钥 |

锁定后任何界面和 Agent 都无法读取密码明文。

## 4. 日常管理

- **新增/编辑/删除**：底栏「＋ 新增密码」或快捷键 `Ctrl+Shift+N`；详情页「编辑」「删除」。
- **搜索**：左上搜索框实时过滤；全局快捷键 `Ctrl+Shift+P` 弹出快速搜索窗
  （↑↓ 选择、Enter 打开、Esc 隐藏）。
- **筛选**：左侧列表提供 全部 / 收藏 / 按分类 / 按标签 筛选。
- **复制**：详情页一键复制用户名、密码；复制密码后默认 30 秒自动清除剪贴板
  （仅当剪贴板内容仍是本次复制时才清除，可在设置调整秒数）。
  注意：若系统开启了 **Windows 剪贴板历史（Win+V）**，程序只能清空“当前”剪贴板，
  历史列表里的旧密码条目是 Windows 托管的，第三方程序无权删除——
  对安全性敏感时建议在「系统设置 → 剪贴板」清除历史或关闭该功能（程序会在状态栏提醒你一次）。
- **显示密码**：详情页「显示密码」临时查看明文。
- **密码生成器**：编辑窗口内置（长度、大小写、数字、符号、避开易混淆字符）。
- **中文支持**：名称、用户名、分类、标签、备注均可使用中文。

## 5. 导入、备份与恢复

- **导入**：底栏「导入」，支持 CSV / JSON（Chrome、Bitwarden 等常见导出格式的中英文表头），
  先预览再确认导入。
- **备份**：底栏「备份」生成 `.pvb` 加密备份文件，备份口令独立于主密码（可另设）。
- **恢复**：底栏「恢复」选择 `.pvb` 文件，支持「合并（跳过已存在）」或「替换全部」。
- 备份文件是加密的，可放心放到网盘；忘记备份口令同样无法恢复。

## 6. 设置页

托盘菜单或主窗口「⚙ 设置」：

- 自动锁定档位、锁屏锁定开关。
- 剪贴板自动清除秒数。
- Windows 登录自动启动开关。
- HTTP API 端口（默认 18765，修改后重启程序生效）。
- **外观主题**：跟随系统（默认）/ 浅色 / 深色，切换即时生效。
- **Agent API Token 管理**：创建（明文只显示一次，请立即复制）、撤销。

## 7. 本地 HTTP API（AI Agent 接入）

- 只监听 `127.0.0.1:18765`，仅本机可访问；无 Token 一律 401。
- 创建 Token 两种方式：
  - 设置页「Agent API Token → 创建 Token...」
  - 命令行：`PasswordVault.exe --create-token "Hermes Agent"`（明文打印一次）
- Token 权限（scope）：`vault:status / search / read / reveal / write / delete / admin`；
  默认只授予 status/search/read/reveal（只读 + 取用密码）。
- 主要端点（前缀 `/api/v1`，请求头 `Authorization: Bearer <Token>`）：

| 端点 | 作用 |
| --- | --- |
| `GET /health` | 服务健康（无需 Token） |
| `GET /vault/status` | 保险库状态（locked/unlocked） |
| `GET /search?q=关键词` | 搜索记录（不含密码） |
| `GET /passwords/{id}` | 账号资料（不含密码） |
| `POST /secrets/{id}/reveal` | 读取密码明文（需 reveal 权限） |
| `POST /vault/lock` | 锁定保险库（需 admin 权限） |

- curl 示例：

```bash
curl -H "Authorization: Bearer <Token>" "http://127.0.0.1:18765/api/v1/search?q=邮箱"
curl -X POST -H "Authorization: Bearer <Token>" \
  "http://127.0.0.1:18765/api/v1/secrets/<id>/reveal"
```

- 保险库锁定时，Agent 搜索/读取一律返回 `423 VAULT_LOCKED`——
  Agent 永远不能绕过主密码和锁定状态。
- Token 撤销后立即失效；数据库只保存 Token 哈希，不存明文。

## 8. 数据位置、迁移与删除

| 内容 | 位置 |
| --- | --- |
| 数据库 | `%LOCALAPPDATA%\PasswordVault\data\vault.db` |
| 备份 | `%LOCALAPPDATA%\PasswordVault\backups\` |
| 配置 | `%LOCALAPPDATA%\PasswordVault\config\appsettings.json` |
| 日志 | `%LOCALAPPDATA%\PasswordVault\logs\`（不含任何密码明文） |

- **迁移**：拷走 `vault.db`（或做一份 `.pvb` 备份）+ 记住主密码，在新机器上装好程序放回原路径即可。
- **彻底删除数据**：退出程序后删除 `%LOCALAPPDATA%\PasswordVault\` 整个目录。
- 卸载程序不会自动删除数据目录。

## 9. 常见问题

- **端口被占用**：API 不会自动换端口。托盘菜单会显示 API 异常，可在设置改端口后重启，
  或用托盘「重试启动 HTTP API」。GUI 功能不受影响。
- **忘记主密码**：无法恢复。只能删除 `data\vault.db` 重新初始化（丢失全部记录），
  或从 `.pvb` 备份恢复（需要备份口令）。
- **双击没反应**：程序可能已在后台运行（看托盘图标）；再启动一个实例会自动唤起已有窗口。
- **无人值守初始化**：`PasswordVault.exe --init "<主密码>"`（脚本/Agent 场景）。
