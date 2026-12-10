# Test image of the multi-machine environment, see docs/MultiMachineTest.md.
# One image serves the hub and the daemon machines. The build context is the publish directory of cluster.sh.
FROM mcr.microsoft.com/dotnet/aspnet:10.0

RUN apt-get update \
    && apt-get install -y --no-install-recommends openssh-server openssh-client procps \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /run/sshd \
    && useradd --create-home --shell /bin/sh mailbox \
    && useradd --create-home --shell /bin/bash dev \
    && install -d -m 0700 -o mailbox -g mailbox /home/mailbox/.ssh /var/lib/mailbox \
    && printf '%s\n' 'PasswordAuthentication no' 'KbdInteractiveAuthentication no' 'PermitRootLogin no' 'AllowUsers mailbox' \
        > /etc/ssh/sshd_config.d/mailbox.conf

COPY hub /opt/agent-mailbox/hub
COPY daemon /opt/agent-mailbox/daemon
COPY cli /opt/agent-mailbox/cli
RUN ln -s /opt/agent-mailbox/hub/mailbox-hub /usr/local/bin/mailbox-hub \
    && ln -s /opt/agent-mailbox/daemon/mailboxd /usr/local/bin/mailboxd \
    && ln -s /opt/agent-mailbox/cli/mailbox /usr/local/bin/mailbox

CMD ["sleep", "infinity"]
