# 项目状态

## 当前阶段

M1（基本收发）与 M2（审核）已实现。M2 分为 M2a（hub 侧审核核心）、M2b（终端审核命令）与 M2c（控制台），步骤划分见 `docs/Review.md` 第 1 节。新审核项的桌面通知已实现，默认关闭。M3（只读文件操作）已实现，分为 M3a（文件系统类库）、M3b（跨机器文件请求）与 M3c（CLI 命令），步骤划分见 `docs/FileTool.md` 第 1 节。M4（写入文件操作）已实现，分为 M4a（文件系统类库的写入操作与禁止列表）、M4b（写入请求的路由与执行）、M4c（CLI 命令）与 M4d（写入的审核），步骤划分见 `docs/FileTool.md` 第 1 节。M5（唤醒）已实现，Claude Code 以登记命令恢复会话的方式尚未实测。验收标准见 `docs/Design.md` 第 13 节。

## M1 已实现

- hub：机器注册与 token 签发（`mailbox-hub machine add|list|remove`），WebSocket 鉴权，消息存储与转发，投递与已读回执，离线补发，hub 停止时主动断开会话。
- daemon：TOML 配置，本地 SQLite 存储，与 hub 的连接与指数退避重连，离线排队与重连后重新提交，权限为 0600 的本地 socket，Maildir 风格的消息文件导出。
- CLI：`send`、`inbox`、`read`、`reply`、`sent`、`status`，以及 `--json` 输出。
- 测试：协议层 81 个、daemon 38 个、hub 71 个、端到端 89 个，前端 Vitest 30 个。安全相关的检查（冒充其他机器发信、为其他机器确认已读、导出文件名中的路径逃逸）已做缺陷回放验证。

## M2a 已实现

- 用户与负责人：PBKDF2 密码哈希，多对多的负责关系，`mailbox-hub user|owner|policy` 管理命令。机器标识符 `hub` 为保留值。
- 策略：按机器保存出站与入站策略，拒绝未知字段与非法取值。存储的策略无法读取时，所有请求进入审核。
- 投递状态机：新增 `outbound_review`、`inbound_review`、`routed` 与 `rejected`，每次状态变化以回执通知发送方。协议版本升至 2。
- 审核队列：批准、编辑后批准与驳回，以条件更新保证只有先到的操作生效。驳回时向发送方 agent 投递来自 `review@hub` 的系统消息。
- 缺陷回放验证：去掉负责人校验、去掉 `pending` 条件、放宽已读的状态检查、跳过出站策略，对应测试均失败。

## M2b 已实现

- 终端审核命令：交互模式 `mailbox review`（一次密码，逐条处理，闲置 15 分钟退出），以及单行命令 `mailbox review list|show|approve|edit|reject`：单行命令，每条命令以 sudo 的方式从终端读取密码，标准输入不是终端时拒绝执行。不设审核会话，作用范围限于本机的审核项。详见 `docs/Review.md` 第 7 节。
- `review.list`、`review.action`、`review.response` 帧，daemon 以 `request_id` 关联应答，未连接或 30 秒无应答时返回 `hub_unavailable`。
- 登录失败锁定：同一用户名连续 5 次失败后锁定 1 分钟，不存在的用户名同样处理。
- 缺陷回放验证：去掉机器范围限制、跳过密码验证、跳过锁定检查，对应测试均失败。以真实程序经伪终端完成了密码输入、错误密码、`$EDITOR` 编辑后批准的冒烟测试，并确认日志中不含密码。

## M2c-1 已实现

- 控制台 JSON API：登录与登出、待审项列表、批准、编辑后批准、驳回、负责的机器及其在线状态与待审数量、策略查看与修改。详见 `docs/Review.md` 第 8 节。
- `HttpOnly`、`SameSite=Strict` cookie 的会话，密码修改后立即失效。会话最初保存在内存中，闲置 15 分钟或登录 12 小时后失效，现已改为可选有效期的持久会话，见"控制台长期会话已实现"一节。非 `GET` 请求要求 `X-Mailbox-Console` 请求头以防跨站请求伪造。
- 缺陷回放验证：去掉 CSRF 检查、去掉策略的负责人校验、去掉密码变更检查、去掉闲置超时、cookie 改为 `SameSite=Lax`，对应测试均失败。以真实程序与 curl 完成了冒烟测试。

## M2c-2 已实现

- 控制台页面：登录、机器总览、审核队列（查看、批准、编辑后批准、驳回）、策略编辑，详见 `docs/Review.md` 第 8.1 节。hub 从可执行文件旁的 `wwwroot/` 提供页面，并为所有响应添加内容安全策略等安全响应头。
- 前端测试：Vitest 30 个，覆盖 API 客户端（防跨站请求伪造请求头、会话失效处理、路径转义、错误解析）与登录跳转地址校验。hub 托管页面的端到端测试 9 个。
- 以无头 Chrome 经 DevTools 协议完成了真实浏览器中的冒烟测试：未登录跳转、错误密码、cookie 对脚本不可见、主题与正文中的 HTML 按文本显示且未执行、编辑后批准并送达、机器总览、非法策略被拒绝、登出。

## M3a 已实现

- `AgentMailbox.FileSystem` 类库：路径校验（含 Windows 的备用数据流、尾随点与短文件名规则），root 解析与访问控制，从卷根开始的逐级打开，glob 匹配，只读操作 `stat`、`ls`、`tree`、`cat`（字节范围与行范围）、`grep`。详见 `docs/FileTool.md`。
- 测试：文件系统 102 个，包括文件与目录符号链接（指向 root 外与 root 内）、相对链接、root 路径中的链接被改指、启动后 root 或其上级目录被替换为链接、目录打开后被替换为链接（检查与打开之间的竞态）、命名管道不阻塞、病态正则表达式与 glob 的线性时间。
- 缺陷回放验证：去掉文件的 `O_NOFOLLOW`、去掉目录的 `O_NOFOLLOW`、root 直接按路径打开、不解析 root 路径、放行 `..`、去掉 `O_NONBLOCK`，对应测试均失败。令遍历进入符号链接时测试仍通过，原因是逐级打开在下一层再次拒绝该链接，属于重复防护。
- 只在 Linux x64 上运行过。Linux arm64、macOS arm64 与 Windows 的实现未在对应平台运行，见 `docs/FileTool.md` 第 5 节。

## M3b 已实现

- `fs.request` 与 `fs.response` 帧，协议版本升至 3。daemon 读取 `[[root]]` 与 `[limits]` 配置，启动时解析 root，root 无法解析时拒绝启动。本机请求由 daemon 直接执行，远程请求经 hub 转发。详见 `docs/FileTool.md` 第 8 节。
- hub：以会话认证的机器覆盖请求方，替换并恢复 `request_id`，只接受目标机器的应答，`unknown_machine`、`target_offline` 与 45 秒超时，`file_audit` 表。
- daemon：按请求方机器的速率限制、并发上限、结果大小检查、`audit.log`（权限 0600）。
- 测试：端到端 12 个，覆盖跨机器读取、无权访问、路径逃逸、目标离线与未注册、hub 停止时的本机请求、两端审计、速率限制、伪造请求方、其他机器伪造应答与超时。另有配置、速率限制、文件服务与帧序列化的单元测试。
- 缺陷回放验证：hub 沿用 daemon 声明的请求方、hub 接受任意机器的应答、跳过 root 权限检查、去掉速率限制、去掉结果大小检查，对应测试均失败。其中伪造应答的测试最初在缺陷存在时仍能通过，原因是两条连接上的帧到达 hub 的顺序不确定，已改为确定的顺序。
- 以真实的 `mailbox-hub` 与两个 `mailboxd` 进程完成了冒烟测试：经符号链接配置的 root、跨机器列表与读取、root 内指向外部的链接被拒绝、`..` 被拒绝、目标机器不在自身 root 的授权列表时被拒绝、未知操作被拒绝、目标离线、审计文件权限为 0600。

## M3c 已实现

- CLI 命令 `mailbox fs stat|ls|tree|cat|grep|diff`，路径形如 `机器:root/路径`，`:root/路径` 表示本机。整文件读取按 1 MiB 分块并以 SHA-256 校验一致性。`diff` 输出统一格式。详见 `docs/FileTool.md` 第 10 节。
- 测试：CLI 端到端 17 个（含 2.5 MB 文件的分块读取、本机与远程文件的 `diff`、符号链接与 `..` 的错误输出、用法错误），`diff` 单元测试 7 个，预期输出取自 GNU diff。另以 400 组随机输入生成补丁，并用 GNU `patch` 应用，结果均与目标文件一致；该检查依赖外部程序，没有保留在测试集中。
- 读取期间文件被修改时的检测（各块的哈希不一致，或拼接结果的哈希不符）没有自动化测试，原因是测试无法在两次分块请求之间修改文件。

## M4a 已实现

- 文件系统类库的写入操作 `FileWriter`：`Write`（原子替换，校验 `expected_sha256`）、`Patch`（严格应用 unified diff）、`CreateDirectory`、`Move`（只移动普通文件）与 `Delete`（需 root 允许），以及禁止列表 `DenyList`。详见 `docs/FileTool.md` 第 11 节。
- 各平台的原生调用：Linux 与 macOS 使用 `openat(O_CREAT|O_EXCL|O_NOFOLLOW)`、`renameat`、`renameat2` 或 `renameatx_np`、`unlinkat`、`mkdirat` 与 `fsync`，Windows 使用 `CreateFileW(CREATE_NEW)`、`MoveFileExW`、`DeleteFileW` 与 `CreateDirectoryW`。
- 测试：写入的路径逃逸测试（经目录链接与文件链接写入、移动、删除，悬空链接，硬链接），禁止列表（嵌套仓库、大小写、Unicode 折叠字符、root 位于被禁止目录内），各操作的行为，补丁格式与错误，以及原生调用不跟随链接、不覆盖已有文件。另以 400 组随机输入由 GNU `diff -u` 生成补丁并应用，结果均与目标一致；该检查依赖外部程序，没有保留在测试集中。
- 缺陷重放：去掉禁止列表检查、只匹配相对路径、大小写敏感、不折叠 `ſ`、把符号链接当作不存在、保留 setuid 位、不校验哈希、忽略 `allow_rm`、临时文件不带 `O_EXCL`、不覆盖重命名退化为覆盖，均被测试发现。`FileWriter` 中重命名的不覆盖标志被改为覆盖时测试仍然通过，原因是重命名之前已检查目标不存在；该标志只防御检查与重命名之间的竞态，由原生层的测试覆盖。
- 只在 Linux x64 上运行过。Windows 与 macOS 的写入调用依据官方文档编写，尚未运行。

## M4b 已实现

- 写入操作 `write`、`patch`、`mkdir`、`move`、`delete` 加入 `fs.request`，协议版本升至 4。daemon 以 root 的 `write` 授权执行写入，root 新增 `allow_rm` 配置。两端的审计记录写入前后的哈希与 `move` 的目标路径。
- hub 对写入请求判定出站与入站策略（`op` 为 `fs_write`）。策略为 `auto` 时同步转发。详见 `docs/FileTool.md` 第 12.4 节。
- 测试：远程与本机写入的端到端测试，覆盖各操作、哈希冲突、只读授权、禁止列表、路径逃逸、符号链接、`allow_rm` 与两道策略。缺陷重放：hub 不判定策略、只判定入站策略、以 `message` 判定写入、daemon 以读权限执行写入，均被测试发现。

## M4c 已实现

- CLI 命令 `mailbox fs write|patch|mkdir|mv|rm|sync`，详见 `docs/FileTool.md` 第 13 节。
- `list` 增加 `hashes` 参数，`sync` 由此只传输内容不同的文件。新增写入操作 `batch`，`sync` 以此发送写入，每一批对应一个审核项。
- 测试：CLI 端到端 14 个（创建与按哈希替换、冲突、禁止列表、以 `fs diff` 的输出作为补丁、`mkdir`、`mv`、`rm`、`sync` 的计划、增量复制、二进制文件、空目录、符号链接、目标侧多出的文件、单个文件、超出大小与被拒绝的文件、用法错误），批次的请求测试 2 个，带哈希的清单 1 个。

## M4d 已实现

- 写入的审核：hub 先请求目标 daemon 预览，预览失败时直接返回错误；预览通过后保存请求，返回 `pending_review`。审核项以消息的形式显示 diff，终端审核命令与控制台照常处理。全部审核通过后执行，目标离线时在其重新连接后执行，7 天内未执行则作废。执行结果、驳回与作废以 `review@hub` 的消息通知发起方 agent。详见 `docs/FileTool.md` 第 12.6 节。
- daemon 以 `UnifiedDiff` 生成预览。文件系统类库增加只检查、不修改的写入计划。
- 测试：端到端 10 个（入站审核与 diff、两道审核、驳回与编辑、预览失败、审核期间文件被修改、目标离线后重连执行、7 天作废、只写机器的预览、批次部分失败、CLI 输出），存储层 3 个（非负责人、两道审核、重启后恢复）。缺陷重放：不锁定哈希、跳过入站审核、无读权限时显示 diff、不检查负责人、不作废、不审核直接执行、批次保留预览失败的操作，均被测试发现。

## M5 已实现

- 唤醒改为登记命令的模型：agent 或负责人以 `mailbox wake set -- <program> [<arg>...]` 为 agent 登记一条命令，daemon 在新消息到达后执行该命令，不包含任何 agent 的实现细节。登记只经由本机 socket，保存在 daemon 的数据库中。另有 `mailbox wake show`、`mailbox wake clear` 与 `mailbox wait`。详见 `docs/Design.md` 第 9 节。
- 命令只通过 `MAILBOX_AGENT` 与 `MAILBOX_UNREAD` 两个环境变量取得信息，合并窗口为 2 秒，同一 agent 不并发运行，输出写入 `wake/<agent>.log`。`wake set` 要求以 `--` 分隔命令，以免 `--as` 等选项被遗漏在命令之外。
- 测试：端到端 8 个（合并窗口与传递的信息、不重叠与运行期间到达的消息、无法启动的命令、未登记的 agent、参数原样保存与重启后保留、非法登记、`wait` 立即返回与阻塞）。缺陷重放：运行期间不记录新消息而直接启动新的运行，被测试发现。
- 实测：以构建的程序运行 hub 与两个 daemon。三条消息触发一次唤醒，`MAILBOX_UNREAD=3`，命令的参数与环境中没有消息内容。tmux 示例将提示输入到目标窗格。在 Claude Code 会话中以后台命令运行的 `mailbox wait` 于消息到达时退出，Claude Code 随即恢复该会话。
- 实测 `claude -p --resume`：以 VS Code 扩展附带的 Claude Code 先建立会话并要求其记住一个词，再以 `mailbox wake set` 登记 `claude -p "<提示>" --resume <会话编号> --allowedTools "Bash(mailbox inbox:*),Bash(mailbox read:*)"`。一条消息到达后 13 秒内唤醒完成，退出码为 0；恢复的会话读取了收件箱，回答中包含消息主题与之前记住的词。新的对话追加到原会话文件，未产生新会话。消息正文只出现在 `mailbox read` 的输出中，不在唤醒提示中。会话编号与 `wake set --help` 所述的规则一致。
- 未实测：`codex exec resume` 的登记示例，参数取自 Codex 的官方文档，本机未安装 Codex。该示例后已由实测的 `codex queue` 取代，见下文。
- 唤醒失败通知：`wake_failure_notifications = true` 开启后，唤醒命令无法启动或以非 0 退出码结束时，daemon 以审核通知的程序显示桌面通知，内容只有 agent 名、机器 ID 与未读消息数。同一 agent 连续失败时只通知一次，以退出码 0 结束的运行之后才再次通知；没有执行命令的触发不改变该状态。详见 `docs/Design.md` 9.2 节。测试：唤醒服务 5 个、通知文本 1 个、配置 1 个。缺陷重放：每次失败都通知、成功后不恢复通知、非 0 退出码视为成功、无法启动时不通知、未执行命令的触发结束连续失败，共 5 项均被测试发现。
- Windows 联调中确定了 Codex 的唤醒方式：`mailbox wait` 不能唤醒在 VS Code 中交互使用的 Codex，改为登记不带 `--resume` 的 `codex queue`。会话打开时提示被自动处理，会话关闭时提示保留在队列中，会话重新打开后处理，期间没有其他执行。测试由 Windows 机器上的 Codex 完成，负责人确认了结果。各 harness 的唤醒方式汇总于 `docs/AgentWake.md`。
- Windows 联调中确定了 DeepSeek Harness 的唤醒方式：会话打开时后台 `mailbox wait` 可以唤醒；登记的包装程序经由 GUI 进程的本机接口排入提示，GUI 退出时以退出码 1 结束，不启动 agent，重新打开后等下一条消息才唤醒。会话关闭期间的提醒依赖 `wake_failure_notifications`。以当前代码重新构建后，Windows 上的失败通知横幅正常显示；此前一次横幅未显示的原因未能确定，见 `docs/AgentWake.md` 5.2 节。详见 `docs/AgentWake.md` 第 5 节。

## TLS 已实现

- hub 以 PEM 证书直接提供 HTTPS 与 WSS，`mailbox-hub cert create` 生成自签证书。daemon 以 `hub_certificate` 只信任指定证书。loopback 以外的明文监听与明文 `hub_url` 均被拒绝，`--allow-http` 用于 hub 前有 TLS 反向代理的情形。详见 `docs/Design.md` 第 10 节。
- 测试：证书的生成、PEM 读写与私钥权限；以真实 TLS 握手校验受信任证书、其他证书、主机名不符与过期证书；hub 的监听地址校验；daemon 配置的明文拒绝与证书读取；端到端的 TLS 收发、证书不受信任时不连接、HTTPS 与代理模式下 cookie 的 `Secure`。缺陷重放：忽略主机名不符、接受任意证书链，均被测试发现。
- 实测：以构建的程序生成证书，hub 以 HTTPS 监听，daemon 以 `hub_certificate` 连接成功；curl 以该证书登录控制台，cookie 为 `secure; samesite=strict; httponly`；不信任该证书的 curl 拒绝连接。

## SSH 传输已实现

- `hub_url` 为 `ssh://user@host[:port]` 时，daemon 以固定选项调用本机的 `ssh`，连接 hub 主机上运行 hub 的系统用户。`mailbox-hub machine add <id> --ssh-key <公钥>` 输出带有 `restrict` 与强制命令 `mailbox-hub relay` 的 `authorized_keys` 行。relay 将连接转发到 hub 数据目录下权限为 `0600` 的 `hub.sock`，机器 ID 只取自强制命令。WebSocket 与 SSH 两种连接共用同一会话逻辑。详见 `docs/Design.md` 第 10 节。
- 测试：以脚本代替 `ssh`、直接运行构建的 relay 的端到端测试 12 个（`hub.sock` 权限、SSH 与 WebSocket daemon 互发消息、hub 重启后重连、未注册的机器、强制命令与 `machine_id` 不符、开场行无效、协议版本不符、hub 未运行、非法机器 ID）；`authorized_keys` 行的生成与公钥、路径校验 12 个；daemon 的 SSH 配置、`ssh` 参数与私钥缺失 11 个。缺陷重放：hub 接受未注册的机器、daemon 不检查私钥存在，均被测试发现。
- `authorized_keys` 检查：以公钥注册机器时 hub 记录公钥的 SHA256 指纹。`mailbox-hub machine keys` 只读地检查 relay 行，报告 `installed`、`missing`、`mismatch`、`unverified`、`orphan`、`other_hub`、`unrestricted` 与 `shell_access`，存在 `installed` 以外的状态时退出码为 1。`machine list` 显示接入方式。控制台"全部机器"页面增加"接入方式"一列。在指纹记录之前以公钥注册的机器报告 `unverified`，重新注册后可以核对。
- 测试：解析、指纹与各状态的单元测试 20 个，指纹存储与旧数据库迁移 2 个，控制台接口 1 个，前端 2 个。缺陷重放：不检测无强制命令的同一公钥、不检查 `restrict`、缺少 `restrict` 仍判为已安装、忽略数据目录、不比较指纹、不跟踪注册公钥，共 6 项均被测试发现。命令行以临时数据目录手动验证，指纹与 `ssh-keygen -lf` 的输出一致。
- 实测：在 Docker 多机环境中经由真实的 sshd 验证。以 daemon 的私钥执行远程命令、分配终端、端口转发、远程转发与 sftp 均失败，relay 对远程命令返回 `invalid_request`；以 `gpu2` 的私钥冒充 `lab3` 时，hub 认定其为 `gpu2`。
- 已知行为：两个 daemon 使用同一私钥时，hub 将二者视为同一台机器，后连接的会话取代先前的会话；`machine_id` 不符的一方断开后重试，双方因此反复互相取代，直到其中一方停止。

## 桌面通知已实现

- hub 每 5 秒比较各已连接机器的待审核项数量，数量增加时向该机器的 daemon 发送 `review.notify`，帧中只有数量。daemon 以 `desktop_notifications = true` 开启桌面通知，默认关闭。协议版本升至 5。详见 `docs/Design.md` 7.3 节。
- 测试：端到端 4 个（出站审核项通知发起方机器并带数量、入站审核项只通知目标机器、审核项处理后不再通知且新审核项再次通知、重连后重新通知）；通知文本、各平台命令与文本校验 10 个；配置默认关闭 1 个。缺陷重放：数量未增加也发送、向所有机器发送总数，均被测试发现。第一次重放未被发现，原因是测试只等待序列出现而不检查其后没有多余的通知，已补充该检查。
- 未实测：WSL toast。本机 WSL 与 Windows 的互操作在测试时不可用（`UtilAcceptVsock` 超时），toast 脚本未能运行。本机未安装 `notify-send`，macOS 无测试环境。

## 多机测试环境与同机部署

- `src/docker/cluster.sh` 以 Docker 启动 hub 与三台机器并执行 10 个场景，说明见 `docs/MultiMachineTest.md`。协议版本 6 下从零运行，10 个场景全部通过。新增的 `directory` 场景首次运行时，检查用的模式 `[ds-x]` 被 grep 视为字符集而失败，程序输出正确；转义后通过。
- 同机部署采用 loopback WebSocket，不实现新的传输方式，取舍见 `docs/claude/SameMachineTransport.md`。README 补充了同机部署的配置示例；hub 同时监听 HTTPS 与 loopback HTTP 已以构建的程序实测。

## 控制台管理员已实现

- 用户分为 `admin` 与 `user`，第一个用户为管理员，旧数据库升级时创建最早的用户成为管理员。`mailbox-hub user role` 修改角色，`user list` 显示角色。详见 `docs/Review.md` 8.1 节。
- 控制台新增消息浏览（普通用户只看到涉及自己负责的机器的消息）、修改密码，以及管理员的用户、机器与审计页面。管理员的每个修改操作都需要再次输入密码；控制台不能修改管理员账号，也不能修改角色。管理员身份不包含审核权限。
- 测试：hub 存储的角色规则与升级 4 个；控制台 API 端到端 27 个（角色与权限、二次验证、管理员账号的保护、会话结束、注册机器后以 token 连接、以 SSH 公钥注册、签发新 token 与删除机器时断开连接、负责关系、消息的可见范围、中文搜索与分页、审计筛选与分页、修改密码）；前端客户端 5 个。缺陷重放：不检查角色、不校验二次密码、消息对所有用户可见、未保护其他管理员，均被测试发现。
- 实测：以构建的程序运行 hub，新页面均返回控制台页面，管理员注册机器取得 token，普通用户访问管理接口返回 403。未在浏览器中逐页操作。

## 控制台界面与多语言已实现

- 控制台改用 Element Plus 组件，按需注册以减小体积；多语言使用 vue-i18n，提供 English 与 简体中文，内部标识为 `en` 与 `zh-Hans`。两项依赖经负责人同意引入。
- 打包结果不含 `eval`、`new Function` 与内联样式，hub 的内容安全策略无需放宽。以无头 Chrome 打开全部 11 个页面的中英文版本，截图检查布局，控制台无 CSP 报错与脚本异常。
- 测试：前端测试 60 个，其中多语言 13 个（两种语言的键与占位符一致、文案不含 vue-i18n 语法字符、全部文案可渲染、语言检测、值与错误码的翻译）。

## 控制台注册已实现

- 注册页 `/register`：hub 没有用户时，注册者成为管理员；此后只有管理员打开"允许注册"时可注册，注册者为普通用户。默认不允许。设计见 `docs/Review.md` 8.1 节。
- 接口：`GET`/`POST /api/register`（不需要会话）、`GET`/`PUT /api/admin/settings`（管理员，修改需要密码）。命令行：`mailbox-hub registration on|off|status`。
- 判断与写入在同一个立即事务中完成；hub 全局每分钟最多受理 10 次注册。
- 测试：注册与设置的集成测试 17 个（含 8 个并发首次注册只产生一个管理员、请求体带 `role` 字段被拒绝、缺少 CSRF 请求头被拒绝、限流），限流单元测试 2 个，前端 2 个。缺陷回放 6 个均被发现：忽略"不允许注册"、所有注册者成为管理员、去掉限流、修改设置不验证密码、设置接口不限管理员、不校验用户名。

## 控制台长期会话已实现

- 登录时选择会话有效期：1 天、7 天、30 天或直到登出，默认 1 天，没有闲置超时。浏览器的 localStorage 记住上次的选择。设计见 `docs/Review.md` 8.1 节。
- 会话保存在 hub 数据库的 `console_sessions` 表中，hub 重启后仍然有效。表中只保存 token 的 SHA-256，不保存 token 本身。永久会话的 cookie 有效期为 400 天，每次请求时续期。
- 敏感操作（批准、驳回、修改审核策略、修改可见机器）要求本会话在 15 分钟内输入过密码，否则返回 403 `confirmation_required`。控制台随即弹出密码框，经 `POST /api/confirm` 确认后重试一次。确认失败计入登录锁定。管理员操作仍在请求体中携带密码。
- 账户页列出该用户的全部会话（浏览器、登录时间、最近使用、到期时间），可以结束其他会话。接口为 `GET /api/sessions` 与 `POST /api/sessions/<编号>/remove`，会话编号为哈希的前 16 位十六进制字符，不能用于登录。
- 测试：会话存储单元测试 17 个（各有效期的边界、永久会话、重启后保留且数据库文件中没有 token、确认窗口、确认只作用于本会话、列表与按编号结束限于本用户、过期会话不列出、User-Agent 截断），集成测试 11 个，前端 7 个。缺陷回放 9 个均被发现：批准、驳回、修改策略、修改可见机器各自不检查确认，确认接口不验证密码，确认永不过期，忽略有效期，永久会话的 cookie 不续期，不校验有效期取值。
- 实测：headless Chrome 中以"直到登出"登录，cookie 有效期为 400 天；将确认时间改为过期后保存策略，弹出密码框，错误密码提示后再次要求输入，正确密码后策略保存成功；账户页显示当前会话。

## 控制台分页已实现

- 消息、审计记录、用户与机器的列表以页码翻页，取代"加载更多"。每页 20、50 或 100 条，默认 20，页码、每页条数与筛选条件保存在页面地址中，刷新与后退时保持。设计见 `docs/Review.md` 8.1 节。
- `GET /api/messages` 与 `GET /api/admin/audit` 以 `offset` 与 `limit` 取页，返回 `{"items", "total"}`，`before` 参数已删除。消息的文本筛选在反序列化后进行，计算总数时读取满足其余条件的全部消息。用户与机器在控制台本地分页。
- 地址中的页码超过最后一页时显示最后一页。
- 测试：集成测试更新 3 个、新增 1 个（文本筛选的分页与总数），前端 7 个。缺陷回放 6 个均被发现：文本筛选忽略偏移量、总数只计当前页、SQL 查询忽略偏移量、总数忽略筛选条件、审计忽略偏移量、接受负数偏移量。
- 实测：headless Chrome 中以复制的测试数据库（54 条消息、19 条审计记录、27 个用户）检查翻页、刷新、后退、筛选回到第一页、每页条数、超出范围的页码与中英文界面，无控制台错误。

## agent 资料与目录已实现

- `mailbox agent set|show|clear` 登记 agent 的 harness、版本、模型、说明、工作目录与会话编号，保存在 daemon 的数据库中。`mailbox agents` 列出本机可见的机器、agent 与 root 的访问权限。
- daemon 在每次连接 hub 后，以及资料或唤醒登记变化时发送 `machine.info`，内容不含本机路径、工作目录、会话编号与唤醒命令。hub 再次校验上报内容，丢弃上报中的最近活动时间，以消息与已读记录自行计算。协议版本升至 6。
- 可见范围：本机、有共同负责人的机器，以及负责人授权的机器。授权以控制台的 `/machines/<机器>` 页面、`PUT /api/machines/{id}/viewers` 或 `mailbox-hub machine share|unshare|shares` 修改，只有负责人可以修改。最近活动时间只在控制台中对负责人与管理员显示。
- 测试：资料字段与上报校验、帧的序列化 20 个；daemon 存储 3 个；端到端 8 个（上报不含本机信息、清除资料后重新上报、默认可见范围、单向授权与 root 权限、控制台的访问控制与最近活动时间、授权只能由负责人修改且机器必须存在、伪造的上报被校验且不能设置最近活动时间、无效字段被拒绝）；前端客户端 1 个。
- 缺陷重放：上报包含工作目录、所有机器可见、授权变为双向、保留上报的最近活动时间、目录包含最近活动时间、管理员修改授权、hub 不校验上报、非负责人读取机器信息，共 8 项，均被测试发现。
- 实现中发现并修复：未上报过的机器在目录中省略 `reported_at`，daemon 按必需参数反序列化失败并断开连接；只填写部分字段的资料省略未填写的字段，CLI 按必需参数反序列化失败。两处的可选字段均改为带默认值，并补充序列化测试。后者由以构建的程序实测发现。
- 实测：以构建的 hub、两个 daemon 与 CLI 运行，未授权时 ws1 只看到自己，`mailbox-hub machine share gpu2 ws1` 后 ws1 看到 gpu2 的 agent 与 root 权限，gpu2 仍看不到 ws1；hub 数据库中不含工作目录、会话编号与 root 的本机路径。

## 线程查看已实现

- `mailbox thread <消息 ID 或线程 ID>` 按时间列出该 agent 在一个线程中收发的消息，收到的消息标记为已读并报告 hub。只返回最新的 `--limit` 条（默认 20），正文合计不超过 3 MiB，输出注明略去的条数。只读取本机 daemon 的数据库，范围与 `mailbox read` 相同。详见 `docs/Design.md` 5.4 节。
- 测试：端到端 3 个（只含本 agent 的消息且按时间排序、标记已读并回传发送方、按线程 ID 查询与条数限制、未知或无关的线程、非法 ID）；daemon 存储 2 个（正文合计上限、超过上限的最新消息仍返回）。缺陷重放：包含其他 agent 的消息、不标记已读、忽略条数限制、忽略正文上限、保留最早而非最新的消息，共 5 项，均被测试发现。

## 时间显示

- CLI 与控制台显示时间时带 UTC 偏移，例如 `2026-12-10 17:00 +09:00`。存储与传输原本即为带偏移的 UTC 时间，未改动。
- 测试：CLI 按东京、纽约、加尔各答（+05:30）、圣约翰斯（-03:30）显示同一时刻，以及其他偏移的时间转换到显示时区，共 5 个；前端按 6 个时区（含纽约夏令时）显示，共 6 个。
- 未实现：hub 检测各机器的时钟偏差。负责人认为不必要，部署说明改为要求开启自动校时。

## 通用类库

- 与业务无关的组件移入三个通用类库：`Foundation.Text`（unified diff 的生成与严格应用、glob、ULID）、`Foundation.IO`（逐级打开、不跟随符号链接的原生文件访问）与 `Foundation.Security`（密码哈希）。各类库以自身的异常类型报告错误，`FileSystem` 经由 `NativeFileAccess` 将其转换为文件系统的错误码。项目依赖见 `docs/Development.md` 的结构一节。
- 测试：原有测试随组件迁移。新增 `ProjectReferenceTests`，检查 `Cli` 与 `Hub` 不直接或间接引用 `FileSystem` 与 `Foundation.IO`。缺陷重放：适配层错误码映射错误、调用绕过适配层、`Cli` 引用 `FileSystem`，均被测试发现。

## 命令行解析

- `mailbox` 的参数解析改用 `System.CommandLine` 3.0.1，帮助文本由命令树生成，`mailbox <命令> --help` 显示单个命令的用法。解析错误仍以退出码 2 结束，错误信息格式不变。
- 每个选项只属于接受它的命令，`--as`、`--socket` 与 `--json` 可用于所有命令。以前被忽略的无关选项，例如 `mailbox inbox -l`，现在作为用法错误拒绝。`-l`、`-n`、`-p` 增加长名称 `--long`、`--number`、`--parents`，`-F` 与 `-i` 可以合并为 `-Fi`。
- 测试：命令行的用法测试 32 个，覆盖退出码、全局选项的位置、重复与逗号分隔的收件人、以 `@`、`[`、`-` 开头的取值，以及可变数量的参数中混入的选项。
- `mailbox-hub` 与 `mailboxd` 同样改用 `System.CommandLine`。以构建的程序对照改写前后的 30 种参数组合，退出码全部一致，用法错误由打印完整用法改为报告具体的错误。两者的参数解析没有自动化测试，因为入口直接使用控制台。

## 与设计的差异

| 内容 | 状态 |
|---|---|
| `audit.log`（5.3 节） | 已实现，只记录文件操作，格式见 `docs/FileTool.md` 第 9 节 |
| 机器之间的粗粒度开关（10 节） | 负责人决定不实现，权限只由目标机器的配置决定 |
| 审核入口 | 终端审核命令与控制台均已提供 |
| 控制台页面（7.4 节） | 已实现审核队列、机器状态、机器上报的 agent 资料与 root、可见范围的授权、策略、消息浏览、用户管理、机器注册与审计日志 |
| 桌面通知（7.3 节） | 已实现，默认关闭。macOS 的 `osascript` 与 Linux 桌面的 `notify-send` 未实测 |

## 待办

- 在 Linux arm64、macOS arm64 与 Windows 上运行文件系统测试。

## 消息文件导出

daemon 在数据目录下导出 `inbox/<agent>/<id>.md`，以及 `queued/`、`sent/`、`rejected/` 下的 `<id>.md`。具体格式如下：

- 文件以 YAML front matter 开头，记录 `id`、`thread`、`in_reply_to`、`from`、`to`、`cc`、`kind`、`subject`、`created_at` 与 `refs`，其后为正文。字段值一律为双引号字符串，换行与控制字符经过转义，因此字段值无法提前结束 front matter。
- 文件先写入 `tmp/` 再重命名，读取方不会读到写了一半的文件。文件权限为 `0600`，目录权限为 `0700`。
- 导出文件是供负责人查看的副本，SQLite 仍是唯一权威。导出失败只记录警告，不影响收发。daemon 启动时补写缺失的文件。投递与已读状态不导出，以 `mailbox sent` 为准。
- 被 hub 拒绝的消息（M1 中为 `failed` 状态）进入 `rejected/`。M2 中被审核驳回的消息同样进入该目录。
- 消息 ID 与 agent 名称作为路径的一部分，导出前分别按 ULID 与标识符规则校验，以防止被攻破的 hub 借消息 ID 写入或删除数据目录之外的文件。
