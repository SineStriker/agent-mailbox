#!/usr/bin/env bash
# Runs the multi-machine test environment in Docker, see docs/MultiMachineTest.md.
#
#   cluster.sh up      publish the programs, build the image and start hub, ws1, gpu2 and lab3
#   cluster.sh test [scenario...]
#                      run all or the named scenarios against running containers
#   cluster.sh down    remove the containers and the network of this environment
#   cluster.sh all     up, test and down; the environment is kept if a scenario fails
set -euo pipefail

readonly IMAGE=agent-mailbox-test
readonly NETWORK=amb-net
readonly LABEL=agent-mailbox-test
readonly NODES=(ws1 gpu2 lab3)
readonly HUB_DATA=/var/lib/mailbox/hub
readonly CFG=/home/dev/.config/agent-mailbox
readonly PASSWORD=alice-password
readonly SRC=$(cd "$(dirname "$0")/.." && pwd)
readonly WORK=${AMB_DOCKER_WORK:-${XDG_CACHE_HOME:-$HOME/.cache}/agent-mailbox-docker}

if ! command -v dotnet >/dev/null && [[ -x $HOME/.dotnet/dotnet ]]; then
    export PATH=$HOME/.dotnet:$PATH DOTNET_ROOT=$HOME/.dotnet
fi

log() { printf '%s\n' "$*" >&2; }

# Runs a command in the hub container as the hub user.
hubx() { docker exec -i -u mailbox amb-hub "$@"; }

# Runs mailbox on machine $1 as agent $2.
mbx() { local m=$1 a=$2; shift 2; docker exec -i -u dev "amb-$m" mailbox --as "$a" "$@"; }

# Writes standard input to $CFG/$2 on machine $1 with mode 0600.
put() { docker exec -i -u dev "amb-$1" sh -c "umask 077 && mkdir -p \"\$(dirname '$CFG/$2')\" && cat > '$CFG/$2'"; }

# Retries a command once per second until it succeeds or $2 seconds pass.
wait_until() {
    local what=$1 timeout=$2; shift 2
    local end=$((SECONDS + timeout))
    until "$@" >/dev/null 2>&1; do
        if ((SECONDS >= end)); then
            log "    timed out: $what"
            return 1
        fi
        sleep 1
    done
}

check() {
    local what=$1; shift
    if "$@" >/dev/null 2>&1; then return 0; fi
    log "    failed: $what"
    return 1
}

# Filters in pipelines read all input: grep -q and head exit early, and the writer then fails with SIGPIPE under pipefail.
connected() { mbx "$1" probe status | grep 'connected: yes' >/dev/null; }
disconnected() { mbx "$1" probe status | grep 'connected: no' >/dev/null; }
inbox_has() { mbx "$1" "$2" inbox | grep -- "$3" >/dev/null; }
contains() { grep -q -- "$2" <<<"$1"; }
lacks() { ! grep -q -- "$2" <<<"$1"; }

start_hub() {
    docker exec -d -u mailbox amb-hub sh -c "exec mailbox-hub --data $HUB_DATA serve --urls https://0.0.0.0:8765 \
        --certificate $HUB_DATA/tls/hub.crt --key $HUB_DATA/tls/hub.key >>/var/lib/mailbox/hub.log 2>&1"
    wait_until "the hub listens on hub.sock" 30 hubx test -S "$HUB_DATA/hub.sock"
}

stop_hub() {
    docker exec amb-hub pkill -u mailbox -f "mailbox-hub --data $HUB_DATA serve" || true
    wait_until "the hub stops" 30 bash -c "! docker exec amb-hub pgrep -u mailbox -f 'mailbox-hub --data $HUB_DATA serve'"
}

start_daemon() {
    docker exec -d -u dev "amb-$1" sh -c "exec mailboxd --config $CFG/mailboxd.toml >>/home/dev/mailboxd.log 2>&1"
}

stop_daemon() {
    docker exec "amb-$1" pkill -u dev -x mailboxd || true
    wait_until "mailboxd on $1 stops" 30 bash -c "! docker exec amb-$1 pgrep -u dev -x mailboxd"
}

# Runs a review command on machine $1 with password $2. mailbox reads the password only from a terminal,
# therefore script(1) provides a pseudo-terminal and the password is typed into it.
review() {
    local m=$1 password=$2; shift 2
    printf '%s\r' "$password" | docker exec -i -u dev "amb-$m" script -qec "mailbox --as alice $* --user alice" /dev/null
}

# Prints the identifier of the only pending review item of machine $1. A daemon handles only the items of its own machine.
review_item() { review "$1" "$PASSWORD" review list | grep -oE '\b[0-9A-HJKMNP-TV-Z]{26}\b' | sed -n 1p; }

approve() { review "$1" "$PASSWORD" review approve "$2"; }

publish() {
    log "Publishing to $WORK"
    rm -rf "$WORK"
    mkdir -p "$WORK"
    dotnet publish "$SRC/AgentMailbox.Hub" -c Release -o "$WORK/hub" --nologo -v q
    dotnet publish "$SRC/AgentMailbox.Daemon" -c Release -o "$WORK/daemon" --nologo -v q
    dotnet publish "$SRC/AgentMailbox.Cli" -c Release -o "$WORK/cli" --nologo -v q
    cp "$SRC/docker/Dockerfile" "$WORK/"
    log "Building image $IMAGE"
    docker build -q -t "$IMAGE" "$WORK" >/dev/null
}

up() {
    publish
    docker network create --label "$LABEL=1" "$NETWORK" >/dev/null
    for m in hub "${NODES[@]}"; do
        docker run -d --init --name "amb-$m" --hostname "$m" --network "$NETWORK" --label "$LABEL=1" "$IMAGE" >/dev/null
    done

    log "Setting up the hub"
    hubx mailbox-hub --data "$HUB_DATA" cert create --name hub >/dev/null
    docker exec -d amb-hub /usr/sbin/sshd -D
    start_hub
    printf '%s\n' "$PASSWORD" | hubx mailbox-hub --data "$HUB_DATA" user add alice >/dev/null
    local hostkey
    hostkey=$(docker exec amb-hub cut -d ' ' -f 1,2 /etc/ssh/ssh_host_ed25519_key.pub)

    # ws1 connects over WSS with a token and the self-signed certificate of the hub.
    hubx mailbox-hub --data "$HUB_DATA" machine add ws1 | put ws1 token
    hubx cat "$HUB_DATA/tls/hub.crt" | put ws1 hub.crt
    put ws1 mailboxd.toml <<EOF
machine_id = "ws1"
hub_url = "https://hub:8765"
token_file = "token"
hub_certificate = "hub.crt"
EOF

    # gpu2 and lab3 connect over SSH with keys restricted to mailbox-hub relay.
    for m in gpu2 lab3; do
        docker exec -u dev "amb-$m" sh -c "mkdir -p -m 0700 $CFG/ssh && ssh-keygen -q -t ed25519 -N '' -C dev@$m -f $CFG/ssh/id"
        docker exec "amb-$m" cat "$CFG/ssh/id.pub" | hubx sh -c 'cat > /tmp/key.pub'
        hubx mailbox-hub --data "$HUB_DATA" machine add "$m" --ssh-key /tmp/key.pub 2>/dev/null \
            | hubx sh -c 'umask 077 && cat >> ~/.ssh/authorized_keys'
        printf 'hub %s\n' "$hostkey" | put "$m" ssh/known_hosts
        put "$m" mailboxd.toml <<EOF
machine_id = "$m"
hub_url = "ssh://mailbox@hub"
ssh_identity = "ssh/id"
ssh_known_hosts = "ssh/known_hosts"

[[root]]
name = "work"
path = "/home/dev/work"
read = ["*"]
write = ["ws1"]
EOF
    done

    # Messages pass without review. Writes of claude to gpu2 wait for the owner of gpu2, and writes of
    # late on ws1 wait for the owner of ws1.
    local auto='{"outbound":{"default":"auto","rules":[]},"inbound":{"default":"auto","rules":[]}}'
    for m in "${NODES[@]}"; do
        hubx mailbox-hub --data "$HUB_DATA" owner add "$m" alice >/dev/null
        printf '%s\n' "$auto" | hubx mailbox-hub --data "$HUB_DATA" policy set "$m" - >/dev/null
        docker exec -u dev "amb-$m" sh -c "mkdir -p ~/work && echo 'hello from $m' > ~/work/hello.txt"
        start_daemon "$m"
    done
    printf '%s\n' '{"outbound":{"default":"auto","rules":[]},"inbound":{"default":"auto","rules":[{"match":{"op":"fs_write","from_agent":"claude"},"policy":"review"}]}}' \
        | hubx mailbox-hub --data "$HUB_DATA" policy set gpu2 - >/dev/null
    printf '%s\n' '{"outbound":{"default":"auto","rules":[{"match":{"op":"fs_write","from_agent":"late"},"policy":"review"}]},"inbound":{"default":"auto","rules":[]}}' \
        | hubx mailbox-hub --data "$HUB_DATA" policy set ws1 - >/dev/null

    for m in "${NODES[@]}"; do
        wait_until "$m connects" 60 connected "$m"
    done
    log "Environment is up: hub, ${NODES[*]}"
}

scenario_messages() {
    local id reply third
    id=$(mbx ws1 claude send --to codex@gpu2 --subject "from ws1" --body "over wss and ssh" | sed -n 1p)
    wait_until "gpu2 receives the message of ws1" 30 inbox_has gpu2 codex "$id" || return 1
    check "the body arrives unchanged" contains "$(mbx gpu2 codex read "$id")" "over wss and ssh" || return 1
    reply=$(mbx gpu2 codex reply "$id" --body "reply over ssh" | sed -n 1p)
    wait_until "ws1 receives the reply" 30 inbox_has ws1 claude "$reply" || return 1
    third=$(mbx lab3 dsh send --to codex@gpu2 --subject "ssh to ssh" --body x | sed -n 1p)
    wait_until "gpu2 receives the message of lab3" 30 inbox_has gpu2 codex "$third"
}

scenario_network_outage() {
    local id
    docker network disconnect "$NETWORK" amb-gpu2
    id=$(mbx ws1 claude send --to codex@gpu2 --subject "during outage" --body queued | sed -n 1p)
    sleep 5
    if inbox_has gpu2 codex "$id"; then
        log "    failed: the message arrived while gpu2 was disconnected"
        docker network connect "$NETWORK" amb-gpu2
        return 1
    fi
    docker network connect "$NETWORK" amb-gpu2
    wait_until "gpu2 receives the queued message after the outage" 240 inbox_has gpu2 codex "$id"
}

scenario_remote_read() {
    check "ws1 reads a file of gpu2" contains "$(mbx ws1 claude fs cat gpu2:work/hello.txt)" "hello from gpu2" || return 1
    check "a path with .. is rejected" bash -c "! docker exec -u dev amb-ws1 mailbox --as claude fs cat 'gpu2:work/../.bashrc'" || return 1
    check "an unconfigured root is rejected" bash -c "! docker exec -u dev amb-ws1 mailbox --as claude fs cat 'gpu2:home/.bashrc'" || return 1
    docker exec -u dev amb-gpu2 ln -sfn /etc/passwd /home/dev/work/link
    check "a symbolic link is not followed" bash -c "! docker exec -u dev amb-ws1 mailbox --as claude fs cat gpu2:work/link" || return 1
    check "lab3, which gpu2 does not allow to write, is rejected without review" \
        bash -c "! printf x | docker exec -i -u dev amb-lab3 mailbox --as dsh fs write gpu2:work/x.txt --new --from-file -" || return 1
    check "the rejected write left no file" bash -c "! docker exec amb-gpu2 test -e /home/dev/work/x.txt"
}

scenario_reviewed_write() {
    local out item
    out=$(printf 'written by ws1\n' | mbx ws1 claude fs write gpu2:work/out.txt --new --from-file - 2>&1 || true)
    check "the write is held for review" contains "$out" "pending review" || return 1
    check "the held write has not run" bash -c "! docker exec amb-gpu2 test -e /home/dev/work/out.txt" || return 1
    item=$(review_item gpu2)
    check "the review item is listed" test -n "$item" || return 1
    check "a wrong password is rejected" bash -c "! printf 'wrong\r' | docker exec -i -u dev amb-gpu2 script -qec 'mailbox --as alice review approve $item --user alice' /dev/null" || return 1
    check "a password from a pipe is refused" bash -c "! printf '$PASSWORD\n' | docker exec -i -u dev amb-gpu2 mailbox --as alice review approve $item --user alice" || return 1
    check "the owner approves" approve gpu2 "$item" || return 1
    wait_until "the approved write runs" 30 docker exec amb-gpu2 test -e /home/dev/work/out.txt || return 1
    check "the content is written" contains "$(docker exec amb-gpu2 cat /home/dev/work/out.txt)" "written by ws1"
}

scenario_write_approved_while_offline() {
    local out item
    # The outbound review of ws1 holds the write; the hub previews it on gpu2 first, therefore gpu2 is online here.
    out=$(printf 'approved while offline\n' | mbx ws1 late fs write gpu2:work/late.txt --new --from-file - 2>&1 || true)
    check "the write is held for the outbound review of ws1" contains "$out" "pending review" || return 1
    item=$(review_item ws1)
    check "the review item is listed on ws1" test -n "$item" || return 1
    stop_daemon gpu2
    # The relay ends with the ssh process of the daemon, and the hub then unregisters gpu2.
    sleep 3
    out=$(approve ws1 "$item" 2>&1 || true)
    log "    approval while gpu2 is offline: $(grep -v "$PASSWORD" <<<"$out" | tr -d '\r' | grep . | tail -n 1)"
    check "gpu2 has not written the file while offline" bash -c "! docker exec amb-gpu2 test -e /home/dev/work/late.txt" || return 1
    start_daemon gpu2
    wait_until "gpu2 reconnects" 60 connected gpu2 || return 1
    wait_until "the approved write runs after gpu2 reconnects" 60 docker exec amb-gpu2 test -e /home/dev/work/late.txt
}

# Runs ssh on gpu2 with the key of its daemon.
gpu2_ssh() {
    docker exec -i -u dev amb-gpu2 timeout 20 ssh -F none -o BatchMode=yes -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes \
        -i "$CFG/ssh/id" -o "UserKnownHostsFile=$CFG/ssh/known_hosts" "$@"
}

scenario_ssh_key_restrictions() {
    local out
    out=$(gpu2_ssh mailbox@hub id </dev/null 2>&1 || true)
    check "a remote command does not run" lacks "$out" "uid=" || return 1
    check "the relay answers instead" contains "$out" "invalid_request" || return 1
    out=$(gpu2_ssh -tt mailbox@hub 'cat /etc/passwd' </dev/null 2>&1 || true)
    check "a terminal session does not run a shell" lacks "$out" "root:x:" || return 1
    out=$(gpu2_ssh -W localhost:8765 mailbox@hub </dev/null 2>&1 || true)
    check "port forwarding is refused" contains "$out" "prohibited" || return 1
    check "remote forwarding is refused" bash -c "! docker exec -u dev amb-gpu2 timeout 20 ssh -F none -o BatchMode=yes -o IdentitiesOnly=yes \
        -i $CFG/ssh/id -o UserKnownHostsFile=$CFG/ssh/known_hosts -o ExitOnForwardFailure=yes -N -R 9000:localhost:22 mailbox@hub" || return 1
    check "sftp is refused" bash -c "! echo ls | docker exec -i -u dev amb-gpu2 timeout 20 sftp -F none -o BatchMode=yes -o IdentitiesOnly=yes \
        -i $CFG/ssh/id -o UserKnownHostsFile=$CFG/ssh/known_hosts -b - mailbox@hub" || return 1

    # The forced command fixes the machine: the key of gpu2 cannot connect as lab3.
    put gpu2 impostor.toml <<EOF
machine_id = "lab3"
hub_url = "ssh://mailbox@hub"
ssh_identity = "ssh/id"
ssh_known_hosts = "ssh/known_hosts"
socket_path = "/home/dev/impostor.sock"
data_dir = "/home/dev/impostor"
EOF
    out=$(docker exec -u dev amb-gpu2 timeout 8 mailboxd --config "$CFG/impostor.toml" 2>&1 || true)
    check "the hub authenticates the key as gpu2" contains "$out" "as machine 'gpu2'" || return 1
    check "lab3 stays connected" connected lab3
}

scenario_plaintext_rejected() {
    local out status
    put ws1 plaintext.toml <<EOF
machine_id = "ws1"
hub_url = "ws://hub:8765"
token_file = "token"
socket_path = "/home/dev/plaintext.sock"
EOF
    status=0
    out=$(docker exec -u dev amb-ws1 timeout 8 mailboxd --config "$CFG/plaintext.toml" 2>&1) || status=$?
    check "the daemon refuses a plaintext hub_url" test "$status" -ne 0 -a "$status" -ne 124 || return 1
    check "the daemon names the reason" contains "$out" "without TLS" || return 1
    status=0
    out=$(hubx timeout 8 mailbox-hub --data /tmp/plaintext serve --urls http://0.0.0.0:9999 2>&1) || status=$?
    check "the hub refuses plaintext on a non-loopback address" test "$status" -ne 0 -a "$status" -ne 124
}

scenario_directory() {
    local out
    mbx gpu2 codex agent set --harness codex --model gpt-x --description "Runs GPU benchmarks" \
        --workdir /home/dev/secret-workdir --session secret-session >/dev/null || return 1
    mbx lab3 dsh agent set --model ds-x --description "Runs lab jobs" >/dev/null || return 1
    wait_until "ws1 sees the profile of codex@gpu2" 30 bash -c "docker exec -u dev amb-ws1 mailbox --as claude agents | grep 'codex@gpu2  \[codex, gpt-x\]' >/dev/null" || return 1
    check "ws1 may read and write gpu2:work" contains "$(mbx ws1 claude agents)" "root gpu2:work  (read, write)" || return 1
    check "the hub stores no workdir or session" bash -c "! docker exec amb-hub grep -raE 'secret-workdir|secret-session|/home/dev/work' $HUB_DATA" || return 1

    # lab3 moves to bob, who shares no machine with alice. lab3 is then hidden until bob grants it.
    printf '%s\n' bob-password1 | hubx mailbox-hub --data "$HUB_DATA" user add bob >/dev/null
    hubx mailbox-hub --data "$HUB_DATA" owner add lab3 bob >/dev/null
    hubx mailbox-hub --data "$HUB_DATA" owner remove lab3 alice >/dev/null
    out=$(mbx ws1 claude agents)
    check "ws1 does not see lab3 without a grant" lacks "$out" "lab3" &&
        hubx mailbox-hub --data "$HUB_DATA" machine share lab3 ws1 >/dev/null &&
        out=$(mbx ws1 claude agents) &&
        check "ws1 sees dsh@lab3 after the grant" contains "$out" "dsh@lab3  \\[ds-x\\]" &&
        check "ws1 sees its access to lab3:work" contains "$out" "root lab3:work  (read, write)" &&
        check "the grant is one-way" lacks "$(mbx lab3 dsh agents)" "ws1"
    local result=$?

    hubx mailbox-hub --data "$HUB_DATA" machine unshare lab3 ws1 >/dev/null
    hubx mailbox-hub --data "$HUB_DATA" owner add lab3 alice >/dev/null
    hubx mailbox-hub --data "$HUB_DATA" user remove bob >/dev/null
    return $result
}

scenario_thread() {
    local task all private out
    task=$(mbx ws1 claude send --to codex@gpu2 --cc dsh@lab3 --subject "thread over wss and ssh" --body "task body" | sed -n 1p)
    wait_until "lab3 receives the task" 30 inbox_has lab3 dsh "$task" || return 1
    all=$(mbx lab3 dsh reply "$task" --all --body "dsh to all" | sed -n 1p)
    wait_until "gpu2 receives the reply of lab3" 30 inbox_has gpu2 codex "$all" || return 1
    private=$(mbx gpu2 codex reply "$all" --body "codex to dsh only" | sed -n 1p)
    wait_until "lab3 receives the private reply" 30 inbox_has lab3 dsh "$private" || return 1
    wait_until "ws1 receives the reply of lab3" 30 inbox_has ws1 claude "$all" || return 1

    out=$(mbx ws1 claude thread "$all")
    check "ws1 sees 2 messages of the thread" contains "$out" "Thread $task: 2 messages" || return 1
    check "ws1 does not see the private reply" lacks "$out" "codex to dsh only" || return 1
    check "lab3 sees 3 messages of the thread" contains "$(mbx lab3 dsh thread "$task")" "Thread $task: 3 messages"
}

scenario_hub_restart() {
    local id
    stop_hub
    for m in "${NODES[@]}"; do
        wait_until "$m notices that the hub stopped" 120 disconnected "$m" || return 1
    done
    start_hub
    for m in "${NODES[@]}"; do
        wait_until "$m reconnects" 90 connected "$m" || return 1
    done
    id=$(mbx ws1 claude send --to dsh@lab3 --subject "after restart" --body x | sed -n 1p)
    wait_until "lab3 receives a message after the restart" 30 inbox_has lab3 dsh "$id"
}

readonly SCENARIOS=(messages directory thread remote_read reviewed_write write_approved_while_offline ssh_key_restrictions plaintext_rejected network_outage hub_restart)

run_tests() {
    local failed=0 s
    for s in "${@:-${SCENARIOS[@]}}"; do
        log "Scenario $s"
        if "scenario_$s"; then
            log "    passed"
        else
            failed=$((failed + 1))
        fi
    done
    log "$failed scenario(s) failed"
    return $((failed > 0))
}

down() {
    local ids
    ids=$(docker ps -aq --filter "label=$LABEL=1")
    if [[ -n $ids ]]; then
        # shellcheck disable=SC2086
        docker rm -f $ids >/dev/null
    fi
    if docker network ls -q --filter "name=^$NETWORK\$" --filter "label=$LABEL=1" | grep . >/dev/null; then
        docker network rm "$NETWORK" >/dev/null
    fi
    log "Environment removed"
}

case ${1:-} in
up) up ;;
test)
    shift
    run_tests "$@"
    ;;
down) down ;;
all)
    up
    run_tests
    down
    ;;
*)
    sed -n '2,9p' "$0" | sed 's/^# \{0,1\}//' >&2
    exit 2
    ;;
esac
