#!/bin/bash
# Main-network services of BCN P2P on the VPS (run as root, bcnp2p.py and nostr.py next to this script):
#  - p2p.bytecoin.community: the Nostr relay for the main network (the stand's relay process, 127.0.0.1:7447;
#    offers carry their network, so test and main offers never mix). No node, no faucet here.
#  - updates the main arbitrator's code (limits) and restarts it.
#  - bcn-p2p-arb-check.timer: a Telegram alert (bcn-monitor's bot, /etc/bcn-monitor.env) when the arbitrator
#    or the relay stops, and when it is back.
set -eu
S=$(cd "$(dirname "$0")" && pwd)

cat > /etc/nginx/sites-available/bcn-p2p <<'EOF'
# BCN P2P relay (main network). certbot adds the TLS part.
limit_req_zone $binary_remote_addr zone=p2p_ws:5m rate=120r/m;
limit_conn_zone $binary_remote_addr zone=p2p_conn:5m;

server {
    server_name p2p.bytecoin.community;
    access_log off;
    server_tokens off;
    client_max_body_size 1m;

    location = / { default_type text/plain; return 200 "BCN P2P relay. Experimental: small sums only.\n"; }
    location = /relay {
        limit_conn p2p_conn 20;
        limit_req zone=p2p_ws burst=60 nodelay;
        proxy_pass http://127.0.0.1:7447;
        proxy_http_version 1.1;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection "upgrade";
        proxy_read_timeout 300s;
    }
    location / { return 404; }
    listen 80;
    listen [::]:80;
}
EOF
ln -sf /etc/nginx/sites-available/bcn-p2p /etc/nginx/sites-enabled/bcn-p2p
nginx -t
systemctl reload nginx
[ -d /etc/letsencrypt/live/p2p.bytecoin.community ] || certbot --nginx -d p2p.bytecoin.community --non-interactive --redirect
nginx -t && systemctl reload nginx

install -o root -g root -m 644 "$S/bcnp2p.py" "$S/nostr.py" /opt/bcn-p2p-main/
chmod -R go-rwx /var/lib/bcn-p2p-main
systemctl restart bcn-p2p-main-arb

cat > /usr/local/sbin/bcn-p2p-arb-check <<'EOF'
#!/bin/bash
# Alert once when the main arbitrator or the relay stops, once when both are back.
. /etc/bcn-monitor.env
st=/var/lib/bcn-p2p-arb-check.state; old=$(cat $st 2>/dev/null || echo ok)
bad=""
systemctl is-active --quiet bcn-p2p-main-arb || bad="$bad arbitrator"
systemctl is-active --quiet bcn-p2p-test-relay || bad="$bad relay"
now=ok; [ -n "$bad" ] && now="down:$bad"
[ "$now" = "$old" ] && exit 0
if [ "$now" = ok ]; then msg="BCN P2P: арбітр і реле знову працюють"; else msg="⚠ BCN P2P зупинено:$bad (VPS). Угоди основної мережі не просуваються."; fi
if [ -n "${TELEGRAM_BOT_TOKEN:-}" ] && curl -fsS -m 20 -o /dev/null "https://api.telegram.org/bot$TELEGRAM_BOT_TOKEN/sendMessage" --data-urlencode "chat_id=$TELEGRAM_CHAT_ID" --data-urlencode "text=$msg"; then
    echo "$now" > $st
fi
EOF
chmod 700 /usr/local/sbin/bcn-p2p-arb-check
cat > /etc/systemd/system/bcn-p2p-arb-check.service <<'EOF'
[Unit]
Description=BCN P2P: alert when the main arbitrator or the relay stops
[Service]
Type=oneshot
ExecStart=/usr/local/sbin/bcn-p2p-arb-check
EOF
cat > /etc/systemd/system/bcn-p2p-arb-check.timer <<'EOF'
[Unit]
Description=BCN P2P arbitrator check every 5 min
[Timer]
OnBootSec=5min
OnUnitActiveSec=5min
[Install]
WantedBy=timers.target
EOF
systemctl daemon-reload
systemctl enable --now bcn-p2p-arb-check.timer
systemctl is-active bcn-p2p-main-arb bcn-p2p-test-relay
