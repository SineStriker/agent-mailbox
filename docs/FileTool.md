# 文件工具

本文档规定文件工具的实现细节，是 `docs/Design.md` 第 6 节的补充。两者冲突时以 `docs/Design.md` 为准。实施进度见 `docs/Status.md`。

## 1. 实施步骤

| 步骤 | 内容 |
|---|---|
| M3a | `AgentMailbox.FileSystem` 类库：路径校验、root 解析、逐级打开、glob，以及只读操作 `stat`、`ls`、`tree`、`cat`、`grep` |
| M3b | `fs.*` 帧，daemon 的 root 配置与请求执行，hub 的路由、`target_offline` 与审计日志，见第 8 节与第 9 节 |
| M3c | CLI 命令 `mailbox fs`，包括在 CLI 侧比较两次读取结果的 `diff`，见第 10 节 |

## 2. 路径

请求中的路径相对于 root，以 `/` 分隔。空路径与 `.` 表示 root 本身，末尾的 `/` 被忽略。以下路径在所有平台上均被拒绝：

- 绝对路径；
- 含 `\`、NUL 或其他控制字符的路径；
- 含空组成部分、`.` 或 `..` 的路径；
- 单个组成部分超过 255 字节、整个路径超过 4096 字节（UTF-8）的路径。

在 Windows 上，以下组成部分同样被拒绝，原因是它们会成为其他文件的别名，从而绕过禁止列表：

- 含 `: * ? " < > |` 的组成部分，其中 `:` 用于访问备用数据流；
- 以点或空格结尾的组成部分，Win32 路径规范化会删除这些字符；
- 含 `~` 后接数字的组成部分，例如 `GIT~1`，这类名称可能是 8.3 短文件名。

## 3. 符号链接

- **root 以下任何一级都不跟随符号链接**，指向 root 内部的链接同样拒绝。Windows 上的 junction、挂载点等其他重解析点按符号链接处理。
- `ls` 与 `tree` 列出符号链接，类型标记为 `symlink`，但不进入其目标。`stat` 只返回其类型。`cat` 与 `grep` 不读取其目标。
- root 自身配置路径中的链接在 daemon 启动时解析一次。此后每次操作从卷根（`/` 或 `C:\`）开始逐级打开解析后的路径，同样不跟随链接。启动后 root 或其上级目录被替换为链接时，请求返回 `RootUnavailable`。
- 设计理由：逐级打开使检查与打开之间不存在竞态，并且在三个平台上行为一致。如果允许指向 root 内部的链接，macOS 与 Windows 上只能先检查后打开，存在竞态窗口。

## 4. 逐级打开

- Linux 与 macOS：每一级以 `openat` 相对父目录句柄打开，带 `O_NOFOLLOW`。文件另带 `O_NONBLOCK`，因此打开命名管道不会阻塞。打开后以 `statx`（Linux）或 `fstat`（macOS）确认类型，只读取普通文件。
- Windows：没有公开的 `openat`。每一级以带 `\\?\` 前缀的完整路径和 `FILE_FLAG_OPEN_REPARSE_POINT` 打开，打开后检查重解析点属性。路径上的每一级目录在操作结束前保持打开，并且不共享删除权限，因此其间任何一级都无法被重命名或替换。

## 5. 平台

| 平台 | 状态 |
|---|---|
| Linux x64 | 已在开发机上编译常量并运行全部测试 |
| Linux arm64 | 常量取自内核头文件，未在该平台运行 |
| macOS arm64 | 常量取自 macOS SDK 头文件，未在该平台运行 |
| macOS x64 | 不支持，该平台的目录函数需要 `$INODE64` 变体 |
| Windows | 已实现，开发机没有 Windows 版 .NET SDK，未运行 |

在不支持的平台上，文件操作返回 `Unsupported`，其他功能不受影响。

## 6. 只读操作

| 操作 | 行为 |
|---|---|
| `stat` | 返回类型、大小、修改时间。普通文件不超过 `max_file_bytes` 时附带 SHA-256 |
| `ls` | 列出一级目录项，可选附带大小与修改时间，按名称的序数顺序排列 |
| `tree` | 递归列出目录项，可限制层数。不进入 `.git` 目录，但可以将 `.git` 内的路径作为起点 |
| `cat` | 按字节范围读取，每次不超过 1 MiB，每次都返回整个文件的 SHA-256，供调用方校验分块读取的一致性。也可以按行范围读取，文本以 UTF-8 解码，无效字节替换为 U+FFFD |
| `grep` | 在文件或目录中按行搜索。正则表达式使用 .NET 语法并以 `NonBacktracking` 模式执行，匹配时间与输入长度成线性关系，因此不支持反向引用与环视。可以按字面量与忽略大小写匹配，可以用 glob 限定文件。跳过二进制文件（前 8000 字节含 NUL）与超过 `max_file_bytes` 的文件 |

glob 规则：不含 `/` 的模式（如 `*.py`）匹配任意深度的最后一个组成部分，含 `/` 的模式从 root 开始匹配整个路径。`*` 匹配任意字符序列，`?` 匹配一个字符，`[abc]`、`[a-z]`、`[!a]` 匹配字符集合，组成部分 `**` 匹配零个或多个组成部分。匹配时间与模式长度和路径长度之积成正比。

默认限制：

| 限制 | 默认值 |
|---|---|
| 单个文件大小 `max_file_bytes` | 20,000,000 字节 |
| 单次返回的文件内容 | 1 MiB |
| 单次列表的目录项数 | 10,000 |
| 单次搜索的匹配数 | 1,000 |
| 单次搜索读取的文件总大小 | 256,000,000 字节 |
| 搜索结果中单行的长度 | 1,000 个字符 |

超出列表、搜索的数量限制时，结果被截断并标记 `truncated`。

## 7. 访问控制

- root 的 `read` 与 `write` 分别列出授权机器，`*` 表示所有机器。写权限不包含读权限。
- 不存在的 root 与无权访问的 root 返回相同的错误 `UnknownRoot`，请求方因此无法探知其无权访问的 root 名称。
- 错误消息只包含相对于 root 的路径，不暴露目标机器的绝对路径。

## 8. 请求路径

### 8.1 本机请求

CLI 经本地 socket 发送 `file` 请求，其中 `machine` 为本机时，daemon 直接执行，不经过 hub。权限检查与审计与远程请求相同，请求方机器为本机，因此本机 agent 同样只能访问本机 root 中 `read` 列出了本机的部分。hub 不可达时本机请求照常工作，hub 的审计日志不记录本机请求。

### 8.2 远程请求

1. 发起方 daemon 生成 `request_id`，向 hub 发送 `fs.request`，其中包含 agent、目标机器与操作。
2. hub 校验 agent 与目标机器的标识符，目标机器未注册时返回 `unknown_machine`，未连接时返回 `target_offline`。
3. hub 将 `source` 设为该会话经 token 认证的机器，忽略 daemon 发送的值，并以 hub 生成的标识符替换 `request_id`，然后转发给目标 daemon。
4. 目标 daemon 依据 `source` 判定权限并执行，以 `fs.response` 应答。操作在后台执行，不阻塞该连接上的其他帧。
5. hub 只接受目标机器对该请求的应答，其他机器发送的同一标识符被忽略。hub 恢复发起方的 `request_id` 后转发，并写入审计记录。
6. 目标机器在 45 秒内未应答时，hub 向发起方返回 `timeout`。发起方 daemon 等待 60 秒，长于 hub 的超时，因此正常情况下总能收到 hub 的应答。

hub 不保存文件内容，只保存审计记录。

### 8.3 帧

```json
{"type":"fs.request","request_id":"…","agent":"claude","target":"gpu2","source":"ws1",
 "query":{"root":"repo","path":"src/train.py","operation":"read_lines","first_line":1,"last_line":80}}
{"type":"fs.response","request_id":"…","result":{"lines":["…"],"first_line":1,"total_lines":120,"sha256":"…"}}
{"type":"fs.response","request_id":"…","error":"symbolic_link","detail":"'out' is a symbolic link, …"}
```

`operation` 取 `stat`、`list`、`read`、`read_lines`、`search` 之一，其他取值在反序列化时被拒绝。`list` 的 `depth` 为 1 时对应 `ls`，大于 1 时对应 `tree`。`read` 的 `data` 在 JSON 中以 Base64 编码。

### 8.4 错误码

| 错误码 | 含义 |
|---|---|
| `invalid_request` | 参数非法，例如负的偏移量、空的搜索模式、不支持的正则表达式构造 |
| `invalid_path` | 路径不符合第 2 节的规则 |
| `unknown_root` | root 不存在，或请求方机器无权访问，二者不作区分 |
| `root_unavailable` | root 目录在启动时解析的路径上无法打开 |
| `not_found` | 路径不存在 |
| `symbolic_link` | 路径是或经过符号链接 |
| `not_a_file`、`not_a_directory` | 路径类型与操作不符 |
| `too_large` | 文件超过 `max_file_bytes`，或结果的 JSON 超过帧大小上限 |
| `access_denied` | 目标机器的操作系统拒绝访问 |
| `rate_limited` | 请求方机器超过 `max_req_per_min` |
| `unsupported` | 目标机器的平台不支持文件操作 |
| `io_error` | 其他输入输出错误 |
| `unknown_machine`、`target_offline`、`timeout` | 由 hub 返回，含义见 8.2 节 |
| `hub_unavailable` | 由发起方 daemon 返回，表示未连接 hub 或 hub 未应答 |

### 8.5 限制

- `max_req_per_min` 按请求方机器分别计数，默认 600，采用一分钟的滑动窗口，被拒绝的请求不计数。本机请求同样计数。
- daemon 同时执行的文件操作不超过 4 个，其余请求排队。
- 结果序列化后超过帧大小上限（4 MiB）减去 64 KiB 时返回 `too_large`。文件系统的限制约束的是原始内容，而 JSON 转义可能使文本膨胀至六倍，例如控制字符。

## 9. 审计

- 目标 daemon 在数据目录的 `audit.log` 中逐行追加 JSON 记录，字段为 `at`、`source`、`agent`、`root`、`operation`、`path`、`result`（`ok` 或错误码）与 `sha256`（读取的文件的哈希）。Unix 上该文件以 `0600` 创建。被拒绝的请求，包括超出速率限制的请求，同样记录。
- hub 在数据库的 `file_audit` 表中记录经其路由的请求，另含 `target` 字段。`timeout`、`target_offline` 等由 hub 返回的结果同样记录。
- 记录中的 root 与路径取自请求，超过 4096 个字符的部分被截断。
- 写入操作所需的操作前后哈希随 M4 加入。

## 10. CLI

| 命令 | 对应操作 |
|---|---|
| `mailbox fs stat <路径>` | `stat` |
| `mailbox fs ls <路径> [-l]` | `list`，深度为 1，`-l` 附带类型、大小与修改时间 |
| `mailbox fs tree <路径> [--depth <n>]` | `list`，默认不限层数 |
| `mailbox fs cat <路径>` | 连续的 `read` 请求，按 1 MiB 分块读取整个文件 |
| `mailbox fs cat <路径> --lines <起>-<止> [-n]` | `read_lines`，`-n` 显示行号 |
| `mailbox fs grep <路径> <模式> [--glob <glob>] [-F] [-i]` | `search` |
| `mailbox fs diff <路径> <路径>` | 两次完整读取，在 CLI 中比较 |

- 路径形如 `机器:root/路径`。`:root/路径` 表示本机，CLI 先向 daemon 查询本机的机器标识符。路径部分为空时表示 root 本身。
- 输出中的路径均相对于 root，可以直接拼成下一条命令的参数。`ls` 与 `tree` 以 `/` 标记目录、`@` 标记符号链接、`?` 标记其他类型。`grep` 每行输出 `路径:行号:内容`。
- 分块读取时，CLI 检查每一块报告的整个文件的 SHA-256 是否一致，并在读完后核对拼接结果的 SHA-256。不一致表示文件在读取期间被修改，命令失败并提示重试。
- `cat` 与 `diff` 只处理文本。前 8000 字节含 NUL 的文件视为二进制文件：`cat` 拒绝输出，`diff` 只报告是否相同。
- `diff` 输出统一格式（unified diff），上下文为 3 行，文件相同时无输出。算法为 Myers 算法，先去除共同的首尾行，剩余部分的编辑距离超过 2000 时按整体替换输出，以限制内存占用。输出格式与 GNU diff 一致，包括 `\ No newline at end of file` 标记。
- `--json` 打印 daemon 的原始应答，不适用于整文件的 `cat` 与 `diff`，二者由多次请求组成。
- 退出码与其他命令相同：0 成功，1 请求被拒绝，2 用法错误，3 无法连接 daemon。`grep` 无匹配与 `diff` 有差异时退出码均为 0。
- CLI 自身不打开任何被访问的文件，本机文件同样经 daemon 读取，因此本机与远程路径的权限和审计一致。

