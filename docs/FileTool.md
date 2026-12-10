# 文件工具

本文档规定文件工具的实现细节，是 `docs/Design.md` 第 6 节的补充。两者冲突时以 `docs/Design.md` 为准。实施进度见 `docs/Status.md`。

## 1. 实施步骤

| 步骤 | 内容 |
|---|---|
| M3a | `AgentMailbox.FileSystem` 类库：路径校验、root 解析、逐级打开、glob，以及只读操作 `stat`、`ls`、`tree`、`cat`、`grep` |
| M3b | `fs.*` 帧，daemon 的 root 配置与请求执行，hub 的路由、`target_offline` 与审计日志，见第 8 节与第 9 节 |
| M3c | CLI 命令 `mailbox fs`，包括在 CLI 侧比较两次读取结果的 `diff`，见第 10 节 |
| M4a | 文件系统类库的写入操作与禁止列表，见第 11 节 |
| M4b | 写入操作的帧、daemon 执行、hub 判定策略。策略为 `auto` 时同步执行，见第 12.4 节 |
| M4c | CLI 命令 `write`、`patch`、`mkdir`、`mv`、`rm` 与 `sync`，见第 13 节 |
| M4d | 写入的审核：预览、hub 保存请求、审核入口、执行与结果通知，见第 12.1 至 12.3 节与第 12.6 节 |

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

写入操作的请求与应答：

```json
{"type":"fs.request","request_id":"…","agent":"claude","target":"gpu2","source":"ws1",
 "query":{"root":"repo","path":"src/a.py","operation":"write","content":"aW1wb3J0IG9zCg==","expected_sha256":"…"}}
{"type":"fs.response","request_id":"…","result":{"status":{"path":"src/a.py","kind":"file"},"sha256":"…","previous_sha256":"…"}}
{"type":"fs.response","request_id":"…","result":{"pending_review":"01J…"}}
```

写入请求需要审核时，hub 不转发请求，应答中只有 `pending_review`，即被保存的写入的编号，见第 12.6 节。

`operation` 取 `stat`、`list`、`read`、`read_lines`、`search`、`write`、`patch`、`mkdir`、`move`、`delete` 之一，其他取值在反序列化时被拒绝。写入操作的参数为 `content`（Base64）、`patch`、`expected_sha256`、`destination`（`move` 的目标路径，位于同一 root）与 `parents`（`mkdir -p`）。`list` 的 `hashes` 为真时，每个普通文件附带 SHA-256。`batch` 见第 13.2 节。`preview` 只能由 hub 设置，见第 12.6 节。`list` 的 `depth` 为 1 时对应 `ls`，大于 1 时对应 `tree`。`read` 的 `data` 在 JSON 中以 Base64 编码。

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
| `already_exists` | 写入操作要求路径不存在，但路径已存在（M4） |
| `conflict` | 文件当前内容的 SHA-256 与 `expected_sha256` 不符（M4） |
| `denied` | 路径匹配禁止列表，或该 root 未启用该操作（M4） |
| `patch_failed` | 补丁格式错误，或无法逐行一致地应用（M4） |
| `rate_limited` | 请求方机器超过 `max_req_per_min` |
| `unsupported` | 目标机器的平台不支持文件操作 |
| `io_error` | 其他输入输出错误 |
| `unknown_machine`、`target_offline`、`timeout` | 由 hub 返回，含义见 8.2 节 |
| `hub_unavailable` | 由发起方 daemon 返回，表示未连接 hub 或 hub 未应答 |

### 8.5 限制

- 写入内容与补丁各不超过 2 MiB，Base64 编码后仍在帧大小上限之内。
- `max_req_per_min` 按请求方机器分别计数，默认 600，采用一分钟的滑动窗口，被拒绝的请求不计数。本机请求同样计数。
- daemon 同时执行的文件操作不超过 4 个，其余请求排队。
- 结果序列化后超过帧大小上限（4 MiB）减去 64 KiB 时返回 `too_large`。文件系统的限制约束的是原始内容，而 JSON 转义可能使文本膨胀至六倍，例如控制字符。

## 9. 审计

- 目标 daemon 在数据目录的 `audit.log` 中逐行追加 JSON 记录，字段为 `at`、`source`、`agent`、`root`、`operation`、`path`、`result`（`ok` 或错误码）、`sha256`（读取的文件的哈希，或写入后的哈希）、`previous_sha256`（写入前的哈希）、`destination`（`move` 的目标路径）与 `write_id`（经审核的写入的编号，见第 12.6 节）。Unix 上该文件以 `0600` 创建。被拒绝的请求，包括超出速率限制的请求，同样记录。
- hub 在数据库的 `file_audit` 表中记录经其路由的请求，另含 `target` 字段。M3 的数据库在启动时补充 `previous_sha256` 与 `destination` 两列，M4c 的数据库补充 `write_id` 列。`timeout`、`target_offline` 等由 hub 返回的结果同样记录。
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

## 11. 写入操作

### 11.1 操作

| 操作 | 行为 |
|---|---|
| `write` | 写入整个文件。请求携带 `expected_sha256`，目标文件当前的哈希与之不符时返回 `conflict`。该值为 null 表示文件必须不存在。内容不超过 2 MiB。父目录必须已存在 |
| `patch` | 在目标机器上应用 unified diff。上下文必须逐行一致，不做模糊匹配，无法完整应用时返回 `patch_failed`，文件不变。可选携带 `expected_sha256` |
| `mkdir` | 创建一级目录，父目录必须已存在。可选 `parents` 逐级创建 |
| `mv` | 在同一 root 内重命名**普通文件**，目标路径必须不存在。目录的重命名不在 M4 范围内，原因是移动目录会使其中所有文件的路径同时改变，禁止列表需要检查整棵子树 |
| `rm` | 删除普通文件，不递归，不删除目录。root 配置 `allow_rm = true` 时才可用，默认关闭 |

所有写入操作需要 root 的 `write` 授权。写权限不包含读权限，但 `patch` 需要读取目标文件，因此由目标 daemon 在内部读取，不向请求方返回内容。

### 11.2 原子写入

1. 逐级打开父目录，不跟随符号链接，与读取相同。
2. 打开目标文件（不跟随链接）并校验 `expected_sha256`。目标必须是普通文件或不存在，是符号链接时返回 `symbolic_link`。
3. 在父目录中以 `O_CREAT | O_EXCL | O_NOFOLLOW` 创建临时文件 `.mailbox-<16 位十六进制随机数>.tmp`，写入内容，设置权限，`fsync` 后关闭。Windows 使用 `CREATE_NEW` 与 `FILE_FLAG_OPEN_REPARSE_POINT`。
4. 以 `renameat` 将临时文件替换为目标文件，然后对父目录执行 `fsync`。`expected_sha256` 为 null 时，Linux 使用 `renameat2(RENAME_NOREPLACE)`，macOS 使用 `renameatx_np(RENAME_EXCL)`，Windows 使用不带 `MOVEFILE_REPLACE_EXISTING` 的 `MoveFileExW`，因此「文件必须不存在」的检查没有竞态。Linux 上不支持 `RENAME_NOREPLACE` 的文件系统返回 `EINVAL`，此时改用 `linkat` 建立硬链接再删除临时文件名，`linkat` 同样在目标存在时原子地失败。
5. 第 3 步之后任一步失败时删除临时文件。

- 同一 daemon 对同一 root 的写入操作逐个执行。检查与重命名之间的窗口因此只对本机其他进程开放，而本机进程本来就能直接修改这些文件。

- 第 3 步与第 4 步之间，本机其他进程对目标文件的修改会被覆盖。该窗口在 POSIX 上无法以普通文件操作消除，因此记录为已知限制。
- 以重命名替换文件，因此目标文件是硬链接时，只替换该名称，不修改共享同一 inode 的其他文件。
- 覆盖已有文件时保留其权限位，但去除 setuid、setgid 与 sticky 位。新文件的权限为 `0666` 去除 umask，**从不带可执行位**。Windows 上不处理权限。
- `patch` 要求目标文件为有效的 UTF-8，以免替换无效字节而改动补丁之外的内容。补丁的格式规则：hunk 必须从头部所写的行号开始，不允许偏移；上下文行与删除行必须逐字节一致，包括 `\r`；行数必须与头部一致；只能包含一个文件。
- 不创建符号链接，也不跟随符号链接，与 `docs/Design.md` 第 6.2 节一致。

### 11.3 禁止列表

- 写入、`patch`、`mkdir`（包括 `-p` 创建的每一级）、`mv`（源路径与目标路径）与 `rm` 都检查禁止列表，检查在访问任何文件之前进行。读取不检查。
- 默认禁止列表的每一项在**任意深度**匹配，即等价于前缀 `**/`，以覆盖子模块与嵌套仓库。匹配对象是**绝对路径**，即 root 解析后的路径加上相对路径，因此 root 位于 `.git` 内时拒绝其中的一切写入，root 为 `~/.config` 时拒绝 `fish/config.fish`。
- 所有平台都按大小写不敏感匹配，例如 `.GIT/hooks` 同样被拒绝。macOS、Windows 与部分 Linux 文件系统（如 ext4 的 casefold 目录、WSL 中挂载的 Windows 分区）不区分大小写。.NET 的不变区域性大小写转换不把 ASCII 以外的字符映射为 ASCII 字母，因此 `ſ`（U+017F）、`ı`（U+0131）、`İ`（U+0130）、`K`（U+212A，开尔文符号）与 `Å`（U+212B）单独折叠为对应字母。
- 默认列表为 `docs/Design.md` 第 6.2 节的内容，并有以下扩充：

| 模式 | 扩充理由 |
|---|---|
| `.git/**`（替代 `.git/hooks/**` 与 `.git/config`） | `.git` 内还有 `info/attributes`、`modules/*/hooks` 等可导致命令执行的文件，经文件工具写入 `.git` 不属于正常协作 |
| `.bash_profile`、`.bash_login`、`.bash_logout`、`.login`、`.logout`、`.zprofile`、`.zshenv`、`.zlogin`、`.zlogout`、`.cshrc`、`.tcshrc`、`.config/fish/**` | 设计中的「等 shell 启动文件」的具体清单，包括退出登录时执行的文件 |
| `CLAUDE.local.md`、`GEMINI.md`、`.gemini/**`、`.mcp.json`、`.cursor/**` | 其他 agent 的配置与工具定义 |
| `.vscode/**`（替代 `.vscode/tasks.json`） | `settings.json` 等文件可以配置编辑器自动运行的程序路径 |

- `deny_extra` 追加模式，模式规则与第 6 节的 glob 相同，但不自动加 `**/` 前缀。默认列表不能在配置中删除个别项，原因是删除默认项等于在该机器上恢复间接执行的途径。

## 12. 写入请求与审核

### 12.1 流程

1. 发起方 daemon 向 hub 发送写入请求。本机写入不经过 hub，也不审核，只检查 root 授权与禁止列表并记录审计，原因是本机 agent 本来就能直接写本机文件。
2. hub 依次判定发起方机器的出站策略与目标机器的入站策略，`op` 为 `fs_write`。
3. 两道均为 `auto` 时，hub 立即转发给目标 daemon，请求同步完成，与读取相同。
4. 需要审核时，hub 保存审核项（包括写入内容），向发起方返回 `pending_review` 与审核项编号。出站审核通过后再判定入站审核，与消息相同。
5. 审核全部通过后，hub 将请求转发给目标 daemon。目标离线时，hub 在其重新连接后转发。审核通过后 7 天内仍未执行的请求作废，并通知发起方。
6. 执行结果（成功及新哈希、`conflict`、禁止列表拒绝等）或驳回意见，以 `review@hub` 的系统消息发给发起方 agent。

### 12.2 审核项中的 diff

- `patch` 的审核项直接显示该补丁，即实际执行的内容。
- `write` 的审核项需要显示相对于目标文件当前内容的 diff。hub 不保存目标机器的文件，因此需要审核时，hub 向目标 daemon 请求一次**预览**：目标 daemon 计算当前内容与新内容的 diff 并返回，hub 将其与当前哈希一同存入审核项。执行时以该哈希作为 `expected_sha256`，审核期间文件被修改则返回 `conflict`，因此负责人批准的 diff 与实际执行的结果一致。
- 预览会向审核人展示目标文件的现有内容。发起方机器对该 root 没有读权限时，预览只显示新内容的全文，不显示 diff，以免审核人借此看到发起方无权读取的内容。

### 12.3 sync

- 一次 `sync` 对同一台目标机器的所有写入合并为一个审核项，内含每个文件的 diff，一次批准或驳回全部。
- 目标 daemon 逐个文件执行，每个文件单独原子替换，整体不是事务。结果通知列出每个文件的结果。

### 12.4 M4b 的范围

- 写入操作需要 root 的 `write` 授权，由目标 daemon 判定，与读取相同。授权不足时同样返回 `unknown_root`。
- hub 对每个写入请求判定两道策略。任一策略要求审核时，hub 按第 12.6 节保存请求。
- 写入请求没有收件 agent 与消息类型，因此含 `to_agent` 或 `kind` 的规则不匹配写入请求。

### 12.5 审计

- 写入记录中的 `previous_sha256` 与 `sha256` 分别对应 `docs/Design.md` 第 6.2 节的 `sha256_before` 与 `sha256_after`。
- 预览请求在两端的审计记录中以 `preview` 为结果，hub 保存写入时记录 `pending_review`，审核通过后的执行按普通写入记录。
- 预览、保存与执行的记录均带有写入的编号 `write_id`，因此可以从任一端的审计记录追溯到审核项。hub 在预览之前分配编号，预览失败时该编号不对应任何保存的写入。`fs.request` 帧的 `write_id` 只由 hub 设置，daemon 发送的值被忽略。

### 12.6 M4d 的实现

**预览。** 需要审核时，hub 先向目标 daemon 发送同一请求，并设置 `preview`。目标 daemon 执行除修改之外的全部检查（授权、禁止列表、路径、`expected_sha256`、补丁能否应用），返回每个操作的预览文本与当前哈希，不修改文件。检查失败时 hub 将该错误直接返回发起方，不产生审核项，因此审核人只看到能够执行的写入。目标离线时返回 `target_offline`，不保存请求。daemon 发送的请求带 `preview` 时，hub 以 `invalid_request` 拒绝。

**预览文本。** `write` 与 `patch` 显示当前内容与新内容的 unified diff，二进制内容只说明大小与哈希；`mkdir`、`move` 与 `delete` 各显示一行说明。发起方机器对该 root 没有读权限时，`write` 显示以空文件为旧文件的 diff，`patch` 显示补丁本身，均不包含当前内容。单个操作的预览不超过 256K 个字符，一个请求的预览合计不超过 768K 个字符，超出部分以说明代替。

**锁定哈希。** hub 将预览返回的当前哈希写入 `patch` 与 `delete` 的 `expected_sha256` 后保存请求。`write` 的 `expected_sha256` 由发起方给出，或为空表示要求文件不存在，保持不变。审核期间文件被修改时，执行返回 `conflict`，因此执行结果与审核人看到的 diff 一致。

**审核项。** 每个写入请求对应一个审核项，`batch` 同样只对应一个。预览失败的批次操作不进入审核项，在应答的 `results` 中以错误返回，其余操作的结果带 `pending_review`；全部失败时不产生审核项。审核项以消息的形式显示，发件人为发起方 agent，收件人为 `files@<目标机器>`，正文为操作摘要与预览文本，因此终端审核命令与控制台无需修改即可处理。写入不能编辑，编辑后批准返回错误，审核人只能批准或驳回。负责人身份与先到先得的条件更新与消息的审核相同。

**执行。** 出站审核通过后判定入站策略，需要时产生入站审核项。全部通过后，hub 以原发起方的机器与 agent 将请求发给目标 daemon。目标离线时请求保持已批准状态，目标重新连接后执行。hub 每小时检查一次，审核通过 7 天后仍未执行的请求作废。hub 在执行期间重启时，请求在启动时恢复为已批准状态，再次执行时由 `expected_sha256` 防止重复修改。

**通知。** 执行结果、驳回与作废均以 `review@hub` 的系统消息发给发起方 agent。执行结果逐个列出操作的 `ok` 与新哈希，或错误码与说明。目标未在超时内应答时，通知说明结果未知。

**CLI。** 写入命令收到 `pending_review` 时输出 `pending review: write <编号>`，以退出码 0 结束。`sync` 在被保存的每个操作后注明 `pending review`。

**已知限制。** 对某个 root 只有写权限的机器，可以借助 `expected_sha256` 的冲突、补丁能否应用以及结果中的 `previous_sha256` 推测文件内容。需要隐藏内容的 root 不应向该机器授予写权限。

## 13. CLI（M4）

```bash
mailbox fs write gpu2:repo/src/a.py --from-file a.py [--expect <sha256> | --new]
mailbox fs patch gpu2:repo/src/a.py --from-file change.diff [--expect <sha256>]
mailbox fs mkdir gpu2:repo/src/new [-p]
mailbox fs mv gpu2:repo/a.txt gpu2:repo/b.txt
mailbox fs rm gpu2:repo/old.txt [--expect <sha256>]
mailbox fs sync :repo/src gpu2:repo/src [--dry-run]
```

- `write` 与 `patch` 必须给出 `--from-file`，`-` 表示从标准输入读取 UTF-8 文本。不设默认值，以免 agent 忘记提供输入时命令一直等待标准输入。
- `write` 不带 `--expect` 与 `--new` 时，CLI 先以 `stat` 取目标文件的哈希作为 `expected_sha256`，文件不存在时要求其不存在，因此在此之后发生的修改仍会冲突。成功时输出 `created` 或 `replaced`、路径与新的 SHA-256。
- `patch` 的输入可以直接取自 `mailbox fs diff` 的输出，例如以目标文件为旧文件、本机文件为新文件生成的 diff。
- `mv` 只在同一台机器的同一 root 内移动文件，跨 root 或跨机器的复制使用 `write` 或 `sync`。
- `--from-file` 读取的是 agent 本机的任意文件，由 CLI 以 agent 自身的权限读取，与 agent 直接读取该文件等价。

### 13.1 sync

- 源路径为目录时，同步其下所有内容；源路径为文件时，目标路径表示目标文件。两侧可以位于任意机器，包括同一台机器。
- CLI 以带哈希的 `list` 请求（`hashes`）各取一次两侧的清单，只读取并传输 SHA-256 不同的文件，因此未改动的文件不产生额外请求。目标 daemon 对清单中的文件计算哈希，总量不超过 `max_search_bytes`，超出的文件不带哈希，`sync` 将其列为跳过。
- 目标中缺少的目录以 `mkdir -p` 创建，包括空目录。目标中多出的文件**不删除**，只报告数量。源中的符号链接与其他类型的条目不复制，并报告。
- 每个文件的写入以清单中目标文件的哈希作为 `expected_sha256`，新文件要求不存在，因此清单之后在目标侧发生的修改会以 `conflict` 失败，而不会被覆盖。源文件读取后核对其哈希与清单一致，不一致时跳过。
- 超过 2 MiB 的文件、在目标中类型不同的路径，以及被目标拒绝的写入（例如禁止列表），逐个报告，命令以退出码 1 结束，其余文件照常同步。
- 写入以 `batch` 请求发送。一批的内容不超过 1.5 MiB、操作不超过 1000 个，超出时拆成多批。每一批对应一个审核项。
- `--dry-run` 只输出计划，每行为 `mkdir`、`create` 或 `update` 加目标路径。

### 13.2 batch

`batch` 是写入操作的一种，`operations` 中列出同一 root 上的写入操作，目标 daemon 依次执行。各操作独立成功或失败，整体不是事务。请求方对该 root 没有写权限、`operations` 为空或超过 1000 个、含非写入操作、含嵌套的 `batch`，或某个操作的 root 与批次不同时，整个请求以错误返回，不执行任何操作。应答的 `results` 按顺序列出每个操作的 `result` 或 `error` 与 `detail`。两端的审计日志按单个操作分别记录。速率限制将一个批次计为一个请求。
