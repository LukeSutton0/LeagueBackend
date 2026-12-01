# Deploying LeagueBackend to the Raspberry Pi

```
levelmountainsoftware.com      -> Cloudflare Pages (LeagueFrontend)
api.levelmountainsoftware.com  -> Cloudflare Tunnel -> Pi http://localhost:5010 -> PostgreSQL on the Pi
```

## 1. Move DNS to Cloudflare (once)
1. Cloudflare dashboard -> Add a domain -> `levelmountainsoftware.com` (Free plan).
2. Porkbun -> Domain -> Authoritative Nameservers -> replace with the two Cloudflare gives you.
3. Wait until Cloudflare shows the domain as **Active**.

## 2. Set up the Pi (once)
Needs a 64-bit OS (`uname -m` prints `aarch64`). Uses your existing PostgreSQL.

```bash
scp deploy/leaguebackend.service deploy/cloudflared-config.yml pi@raspberrypi.local:~   # from your PC, in LeagueBackend/
ssh pi@raspberrypi.local
```

On the Pi:

```bash
# Libraries .NET and SkiaSharp need
sudo apt-get install -y --no-upgrade libicu-dev libfontconfig1 rsync

# Database + role (other databases untouched)
sudo -u postgres psql -c "CREATE ROLE league_app LOGIN PASSWORD '<db-password>';"
sudo -u postgres createdb -O league_app leaguebackend

# Service user + app folder (the runner deploys into it, the service runs as leagueapp)
sudo useradd --system --no-create-home --shell /usr/sbin/nologin leagueapp
sudo mkdir -p /var/www/league
sudo chown github-runner:github-runner /var/www/league

# Secrets (only leagueapp can read them; the deploy never touches .env)
sudo -u leagueapp tee /var/www/league/.env >/dev/null <<'ENV'
APIKeys__RiotApi=<riot-api-key>
ConnectionStrings__MainDb=Host=localhost;Port=5432;Database=leaguebackend;Username=league_app;Password=<db-password>
Discord__BotToken=<discord-bot-token>
Discord__GuildId=465548373382922240
Discord__NotificationChannelId=1577077401005981967
ENV
sudo chown leagueapp:leagueapp /var/www/league/.env
sudo chmod 600 /var/www/league/.env

# systemd unit
sudo cp ~/leaguebackend.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable leaguebackend
```

The API listens on `localhost:5010`. If another project already uses that port (`sudo ss -ltnp | grep 5010`),
change `ASPNETCORE_URLS` in `leaguebackend.service` and the `service:` line in `cloudflared-config.yml`.

## 3. Deploy the app (every release)
Pushing to `main` deploys via `.github/workflows/deploy-pi.yml` on the Pi's self-hosted runner
(same setup as the Surveying project): unit tests -> publish -> pg_dump backup to
`~/db-backups` -> EF migrations -> rsync to `/var/www/league` -> restart. You can also run it from the
Actions tab (**Run workflow**).

One-time:
- GitHub repo -> Settings -> Secrets and variables -> Actions -> add `LEAGUE_DB_CONNECTION` =
  `Host=localhost;Port=5432;Database=leaguebackend;Username=league_app;Password=<db-password>`.
- The runner's .NET SDK and `dotnet-ef` must be version 10 (`dotnet --list-sdks`, `dotnet ef --version`;
  update with `dotnet tool update -g dotnet-ef`).
- If `github-runner`'s sudoers rules name specific units, allow `systemctl stop/restart/is-active
  leaguebackend.service` too.

`appsettings.json` is gitignored, so CI builds don't include it. Everything the app needs from it
is in the Pi's `.env` above.

Check it on the Pi: `curl http://localhost:5010/Dashboard/Players`. Logs: `journalctl -u leaguebackend -f`.

## 4. Cloudflare Tunnel (once)
**Already running cloudflared for other projects?** Don't create a second tunnel. Add this rule to your
existing `/etc/cloudflared/config.yml` above the final `- service: http_status:404` line:

```yaml
  - hostname: api.levelmountainsoftware.com
    service: http://localhost:5010
```

then `cloudflared tunnel route dns <your-tunnel-name> api.levelmountainsoftware.com` and
`sudo systemctl restart cloudflared`.

**No tunnel yet?** On the Pi:

```bash
# Install cloudflared (arm64)
curl -L -o cloudflared.deb https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-linux-arm64.deb
sudo dpkg -i cloudflared.deb

cloudflared tunnel login                          # opens a URL; pick levelmountainsoftware.com
cloudflared tunnel create leaguebackend           # prints the tunnel id
cloudflared tunnel route dns leaguebackend api.levelmountainsoftware.com

sudo mkdir -p /etc/cloudflared
sudo cp ~/.cloudflared/<TUNNEL_ID>.json /etc/cloudflared/
sudo cp ~/cloudflared-config.yml /etc/cloudflared/config.yml   # then put the tunnel id in it
sudo cloudflared service install
```

Test: `https://api.levelmountainsoftware.com/Dashboard/Players`.

## 5. Frontend on Cloudflare Pages (once)
Workers & Pages -> Create -> Pages -> connect the LeagueFrontend repo:
- Build command: `npm run build`
- Build output directory: `dist/league-frontend/browser`

Then Custom domains -> add `levelmountainsoftware.com` (and `www.` if you want it).
The production build calls `https://api.levelmountainsoftware.com` (`src/environments/environment.ts`);
the backend allows that origin via `appsettings.Production.json` (`Cors:AllowedOrigins`).
