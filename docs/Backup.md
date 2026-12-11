# 备份与恢复

本文件说明 hub 与 daemon 的数据需要备份的内容、备份方法与恢复步骤，面向 hub 的管理员与各机器的负责人。

## 1. 备份范围

hub 的全部状态保存在数据目录中（`--data` 指定，默认为 `$XDG_DATA_HOME/agent-mailbox/hub` 或 `~/.local/share/agent-mailbox/hub`）：

| 内容 | 位置 | 说明 |
|---|---|---|
| 数据库 | `hub.db`，运行时另有 `hub.db-wal` 与 `hub.db-shm` | 消息、审核项与审核策略、用户与密码哈希、控制台会话、机器与 token 哈希、可见范围、操作审计、保留设置 |
| TLS 证书与私钥 | `tls/hub.crt`、`tls/hub.key` | 以 `mailbox-hub cert create` 生成时位于此处；以 `--out` 指定其他目录时按实际位置备份 |

hub 之外还需要备份：

- 经由 SSH 连接的机器：hub 系统用户的 `~/.ssh/authorized_keys` 中的 relay 行。
- 以系统服务运行 hub 时的服务定义，例如 systemd 的单元文件。

各机器的 daemon 需要备份：

| 内容 | 位置 | 说明 |
|---|---|---|
| 配置 | `mailboxd.toml`，默认位于 `~/.config/agent-mailbox/` | 机器 ID、hub 地址、root 与权限 |
| 凭证 | `token_file` 指定的 token 文件，或 `ssh_identity` 指定的私钥与 `ssh_known_hosts` | 丢失后由管理员重新签发 token 或重新注册公钥 |
| hub 证书 | `hub_certificate` 指定的文件 | 可以从 hub 重新复制 |
| 数据库 | 数据目录下的 `daemon.db`，默认位于 `~/.local/share/agent-mailbox/daemon/` | 本机收到的消息、尚未发出的队列、唤醒命令与 agent 资料 |
| 文件操作日志 | 数据目录下的 `audit.log` | 本机作为目标机器时的文件操作记录 |

`hub.db` 含有密码哈希与会话，token 文件与私钥可以冒充机器。备份文件的权限必须为 `0600`，所在目录为 `0700`，并且不得存放在 agent 所在用户可读的位置，原因见 `docs/Design.md` 第 3 节。

## 2. hub 的在线备份

hub 运行期间不得直接复制 `hub.db`：数据库使用 WAL 模式，最近提交的事务位于 `hub.db-wal` 中，单独复制 `hub.db` 得到的文件可能缺少这些事务或不一致。在线备份使用 SQLite 的备份接口，备份期间 hub 照常运行。

以 hub 的系统用户执行以下命令，其中 `<数据目录>` 与 `<备份目录>` 替换为实际路径。命令使用 Python 标准库中的 `sqlite3` 模块，不需要安装其他程序：

```bash
umask 077
python3 -I -c '
import sqlite3, sys
source = sqlite3.connect("file:" + sys.argv[1] + "?mode=ro", uri=True)
target = sqlite3.connect(sys.argv[2])
source.backup(target)
target.close()
source.close()
' <数据目录>/hub.db <备份目录>/hub-$(date -u +%Y%m%dT%H%M%SZ).db
```

安装了 `sqlite3` 命令行工具时，也可以执行 `sqlite3 <数据目录>/hub.db ".backup '<备份文件>'"`，两者使用同一个备份接口。

备份完成后检查副本的完整性，输出应为 `ok`：

```bash
python3 -I -c 'import sqlite3, sys; print(sqlite3.connect(sys.argv[1]).execute("PRAGMA integrity_check").fetchone()[0])' <备份文件>
```

TLS 证书与私钥只在签发时变化，签发后备份一次即可。

## 3. 定期备份

建议每天备份一次，保留最近 14 份，并将副本另存到 hub 主机以外的位置，以防止 hub 主机的磁盘损坏时备份一同丢失。以下 crontab 条目由 hub 的系统用户安装，每天 03:00 备份并删除 14 天以前的副本：

```cron
0 3 * * * umask 077; python3 -I -c 'import sqlite3, sys; s = sqlite3.connect("file:" + sys.argv[1] + "?mode=ro", uri=True); t = sqlite3.connect(sys.argv[2]); s.backup(t); t.close(); s.close()' <数据目录>/hub.db <备份目录>/hub-$(date -u +\%Y\%m\%dT\%H\%M\%SZ).db && find <备份目录> -name 'hub-*.db' -mtime +14 -delete
```

crontab 中的 `%` 必须写作 `\%`。备份是否成功由管理员定期检查，例如查看备份目录中最新文件的时间。

hub 的数据保留与清理（`docs/Review.md` 8.4 节）只删除 hub 数据库中的记录，不影响已有的备份。需要彻底删除某段时间的记录时，同时删除包含这些记录的备份。

## 4. hub 的恢复

1. 停止 hub。
2. 将数据目录中的 `hub.db`、`hub.db-wal` 与 `hub.db-shm` 移到其他位置保存，不要直接删除。
3. 将备份文件复制为数据目录中的 `hub.db`，所有者为 hub 的系统用户，权限为 `0600`。
4. 若证书一并丢失，将 `tls/` 恢复到原位置。
5. 启动 hub。各机器的 daemon 按退避间隔自动重连，最长间隔为 30 秒。

恢复使 hub 回到备份时的状态，备份之后的变更全部丢失：

- 备份之后签发的 token 与注册的机器失效，由管理员重新签发或注册。
- 备份之后创建的用户、修改的密码、负责人、审核策略与可见范围恢复为备份时的值。
- 备份之后的控制台会话失效，用户重新登录。
- 备份之后经过 hub 的消息与审核项不在 hub 中。发送方与接收方 daemon 的本地数据库与导出的 Markdown 文件中仍有这些消息。

恢复之后消息状态在 hub 与 daemon 之间的一致性没有自动化测试。恢复后由负责人以 `mailbox sent` 与控制台检查最近的消息，必要时由 agent 重新发送。

## 5. daemon 的备份与恢复

daemon 的配置与凭证在修改后备份一次即可。`daemon.db` 同样使用 WAL 模式，在线备份时将第 2 节命令中的路径换为 `<daemon 数据目录>/daemon.db`；也可以先停止 daemon，再复制整个数据目录。

恢复时停止 daemon，以与第 4 节相同的方式替换 `daemon.db`，再启动 daemon。备份之后本机收到与发出的消息不在恢复后的数据库中；hub 是否重新投递这些消息未经测试，需要时由发送方重新发送。

机器重装时，若不需要保留本机的消息历史，只恢复配置与凭证即可；daemon 在空的数据目录中创建新的数据库。