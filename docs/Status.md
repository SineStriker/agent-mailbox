# 项目状态

本文件只记录当前状态、已知问题与待办事项。各功能的实现过程、测试数量与缺陷回放记录见 git 历史。

## 当前阶段

M1（基本收发）、M2（审核）、M3（只读文件操作）、M4（写入文件操作）与 M5（唤醒）已实现。验收标准见 `docs/Design.md` 第 13 节，各阶段的步骤划分见 `docs/Review.md` 第 1 节与 `docs/FileTool.md` 第 1 节。协议版本为 6。

## 功能

| 功能 | 状态 | 文档 |
|---|---|---|
| 消息收发、离线排队与补发、投递与已读回执 | 已实现 | `docs/Design.md` 第 5 节 |
| 线程查看 `mailbox thread` | 已实现 | `docs/Design.md` 5.4 节 |
| 消息文件导出 | 已实现，格式见下文 | `docs/Design.md` 5.3 节 |
| 出站与入站审核、终端审核命令 | 已实现 | `docs/Review.md` |
| 只读与写入文件操作、`fs sync`、写入的审核 | 已实现 | `docs/FileTool.md` |
| 唤醒、`mailbox wait`、唤醒失败通知 | 已实现 | `docs/Design.md` 第 9 节，`docs/AgentWake.md` |
| 以 JSON 文件登记唤醒命令（`wake set --file`） | 已实现 | `docs/Design.md` 9.1 节 |
| 唤醒失败的重试（`wake_retry_seconds`） | 已实现，默认关闭 | `docs/Design.md` 9.2 节 |
| agent 资料、目录与可见范围 | 已实现 | `docs/Design.md` 4.2 节 |
| TLS 与 SSH 传输、`authorized_keys` 检查 | 已实现 | `docs/Design.md` 第 10 节 |
| 新审核项的桌面通知 | 已实现，默认关闭 | `docs/Design.md` 7.3 节 |
| daemon 日志文件 | 已实现，默认写入 `~/.local/state/agent-mailbox/mailboxd.log` | `docs/Design.md` 5.3 节 |
| daemon 上报带提交号的版本 | 已实现 | `docs/Design.md` 4.2 节 |
| 控制台：审核、机器、策略、消息、用户、机器注册、操作审计 | 已实现 | `docs/Review.md` 第 8 节 |
| 控制台：注册、长期会话与敏感操作的密码确认、分页、中英文界面 | 已实现 | `docs/Review.md` 8.1 节 |
| 时间显示带 UTC 偏移 | 已实现 | — |
| 控制台：主页、侧栏导航、深色模式 | 已实现 | `docs/Review.md` 8.2 节 |
| 控制台：用户资料、角色修改、停用用户、机器详情标签页 | 已实现 | `docs/Review.md` 8.1、8.2 节 |
| 自动启动的模板（systemd、launchd、任务计划程序） | 暂未完成，模板未实测 | `docs/Autostart.md` |
| Windows 通知区域图标（`windows_notifier = "notify_icon"`） | 原型，默认关闭，未在 Windows 上实测 | `docs/Design.md` 7.3 节，`docs/WindowsTest.md` J1 |
| 消息的全文搜索（FTS5 trigram 索引） | 已实现 | `docs/Review.md` 8.3 节 |
| 消息与操作记录的保留策略、手动清理、数据库压缩与控制台的数据页面 | 已实现，自动清理默认关闭 | `docs/Review.md` 8.4 节 |

## 平台验证

| 平台 | 状态 |
|---|---|
| Linux x64 | 全部测试通过 |
| Windows x64 | 全部测试在 7e54a72 上运行。SSH relay 的测试在 Windows 上跳过，因为 Windows 上的 hub 不提供本机 socket。日志测试的 4 项行尾失败已于 729efb3 修正，修正后尚未在 Windows 上重新运行 |
| Linux arm64、macOS arm64 | 未运行。文件系统的原生调用依据官方文档编写 |

多机测试环境见 `docs/MultiMachineTest.md`，Windows 联调步骤见 `docs/WindowsTest.md`。Claude Code、Codex 与 DeepSeek Harness 的唤醒方式已在 Linux 与 Windows 上实测，见 `docs/AgentWake.md`。

## 与设计的差异

| 内容 | 状态 |
|---|---|
| `audit.log`（5.3 节） | 只记录文件操作，格式见 `docs/FileTool.md` 第 9 节 |
| 机器之间的粗粒度开关（10 节） | 负责人决定不实现，权限只由目标机器的配置决定 |
| 时钟偏差检测 | 负责人决定不实现，部署说明要求开启自动校时 |

## 已知问题与未验证的行为

- 两个 daemon 使用同一 SSH 私钥时，hub 将二者视为同一台机器，双方反复互相取代会话，直到其中一方停止。
- 桌面通知：macOS 的 `osascript`、Linux 桌面的 `notify-send` 与 WSL 的 toast 未实测。Windows 上的通知以 Windows PowerShell 的名义显示。
- 整文件分块读取期间文件被修改时的检测没有自动化测试，因为测试无法在两次分块请求之间修改文件。
- `mailbox-hub` 与 `mailboxd` 的参数解析没有自动化测试，因为入口直接使用控制台。
- 以 SSH 公钥注册机器的功能在 Windows 上的 hub 中不可用：强制命令不能包含 Windows 路径中的反斜杠。

## 待办

按顺序：

1. 在 win1 上实测通知区域图标（`docs/WindowsTest.md` J1），据结果决定 `windows_notifier` 的默认值。

其他：

- 自动启动的完成，暂缓：在各平台上实测模板（包括 `docs/WindowsTest.md` J2），解决 Windows 上的控制台窗口问题，决定是否以 `AppHostDotNetSearch` 免去 `DOTNET_ROOT`，见 `docs/Autostart.md` 第 7 节。
- 使用文档站点（VitePress）与控制台中的链接，暂缓。
- 在 Linux arm64、macOS arm64 与 Windows 上运行文件系统测试。

## 消息文件导出

daemon 在数据目录下导出 `inbox/<agent>/<id>.md`，以及 `queued/`、`sent/`、`rejected/` 下的 `<id>.md`。具体格式如下：

- 文件以 YAML front matter 开头，记录 `id`、`thread`、`in_reply_to`、`from`、`to`、`cc`、`kind`、`subject`、`created_at` 与 `refs`，其后为正文。字段值一律为双引号字符串，换行与控制字符经过转义，因此字段值无法提前结束 front matter。
- 文件先写入 `tmp/` 再重命名，读取方不会读到写了一半的文件。文件权限为 `0600`，目录权限为 `0700`。
- 导出文件是供负责人查看的副本，SQLite 仍是唯一权威。导出失败只记录警告，不影响收发。daemon 启动时补写缺失的文件。投递与已读状态不导出，以 `mailbox sent` 为准。
- 被 hub 拒绝的消息进入 `rejected/`，被审核驳回的消息同样进入该目录。
- 消息 ID 与 agent 名称作为路径的一部分，导出前分别按 ULID 与标识符规则校验，以防止被攻破的 hub 借消息 ID 写入或删除数据目录之外的文件。
