# Deployment pipeline

Git-driven deploys for this nopCommerce store onto a single Linux machine.

| Merge into | Runs container | Host port | ASP.NET env | Database  |
| ---------- | -------------- | --------- | ----------- | --------- |
| `dev`      | `nop-dev`      | **5502**  | Development | `nop_dev` |
| `main`     | `nop-prod`     | **5501**  | Production  | `nop_prod`|

Both apps share one SQL Server container (`nop-mssql`), each installed into its
own database. All containers talk over the `nopnet` docker network.

## How it works

1. You merge a PR (or push) into `dev` or `main`.
2. GitHub Actions dispatches the matching workflow to the **self-hosted runner**
   installed on this machine (`.github/workflows/deploy-dev.yml` /
   `deploy-prod.yml`).
3. The workflow runs `deploy/deploy.sh <env>`, which:
   - ensures the `nopnet` network and the shared SQL Server are up,
   - rebuilds the app image from the repo `Dockerfile`,
   - recreates the environment's container on its port,
   - keeps `App_Data` and uploaded images in named volumes so data and install
     state survive every redeploy (plugins are baked into the image at build
     time, so they are replaced on every redeploy).

---

## One-time setup

Everything below is done **once** on this Linux machine. After that, deploys are
fully automatic on merge.

### 1. Prerequisites
- Docker + Docker Compose (already installed here).
- The `dev` and `main` branches must exist on the remote and these files must be
  committed and pushed (see "Enable it" at the bottom).

### 2. Install the GitHub Actions self-hosted runner

On GitHub: **repo → Settings → Actions → Runners → New self-hosted runner →
Linux**. GitHub shows a `./config.sh` command containing a one-time token. Then:

```bash
mkdir -p ~/actions-runner && cd ~/actions-runner
curl -o runner.tar.gz -L https://github.com/actions/runner/releases/latest/download/actions-runner-linux-x64.tar.gz
tar xzf runner.tar.gz
# paste the URL + token from the GitHub page; keep the default "linux" label:
./config.sh --url https://github.com/ademir93/nop-store --token <TOKEN> --labels linux
sudo ./svc.sh install
sudo ./svc.sh start        # runner now starts on boot and listens for jobs
```

The workflows target `runs-on: [self-hosted, linux]`, so this labelled runner
picks them up.

### 3. Add the database password secret

On GitHub: **repo → Settings → Secrets and variables → Actions → New repository
secret**.

- **Name:** `MSSQL_SA_PASSWORD`
- **Value:** a strong password (SQL Server requires 8+ chars incl. upper, lower,
  digit, symbol — e.g. `Nop_Str0ng!Pass`).

Both workflows inject this as `SA_PASSWORD` for the SQL Server container.

### 4. First deploy + nopCommerce install wizard

Merge into `dev` (and later `main`), or run locally to test:

```bash
SA_PASSWORD='Nop_Str0ng!Pass' ./deploy/deploy.sh dev
```

nopCommerce is not installed until you complete its wizard **once per
environment**. Open the site and fill in the wizard:

- Dev:  `http://<this-host>:5502`
- Prod: `http://<this-host>:5501`

In the wizard's database step use:

| Field                | Value                          |
| -------------------- | ------------------------------ |
| SQL Server name      | `nop-mssql`                    |
| Database name        | `nop_dev` (dev) / `nop_prod` (prod) |
| Create database      | ✔ (checked)                    |
| Use SQL auth         | user `sa`, the password above  |

The connection string is saved into that environment's `App_Data` volume, so you
never repeat this — future merges just rebuild and restart the container.

### 5. HTTPS

The containers only ever speak plain HTTP (`ASPNETCORE_URLS=http://+:80`, published
on 5501/5502). TLS is terminated by the reverse proxy in front of them, which must
forward `X-Forwarded-Proto` and `X-Forwarded-For`.

Two things have to line up, or the app 301-redirects in a loop:

1. **App must trust the proxy headers.** Set in `docker-compose.app.yml`
   (`HostingConfig__UseProxy: "true"` + friends). Env vars are applied *after*
   `App_Data/appsettings.json` in `Program.cs`, so these win and are re-applied on
   every deploy — no hand-editing files inside the container.
2. **The store row must be marked SSL-enabled.** Per environment, in that
   environment's database:

   ```sql
   UPDATE [Store] SET SslEnabled = 1, [Url] = 'https://your-domain/' WHERE [Name] = 'CSB Jeans';
   ```

   `Url` matters because background work with no HTTP request (emails, sitemaps,
   scheduled tasks) builds links from it. Restart the container afterwards —
   stores are cached in memory for 60 minutes and a raw `UPDATE` fires no
   invalidation event:

   ```bash
   docker restart nop-prod
   ```

   The supported alternative is **Admin → Configuration → Stores → the store →
   "Use SSL"**, which writes the same column *and* clears the cache.

> Do step 1 before step 2. `HttpsRequirementAttribute` issues **permanent (301)**
> redirects in Production, so if the app can't see `https` it will pin an
> unreachable redirect in visitors' browser caches.

Because `KnownProxies`/`KnownNetworks` are empty, forwarded headers are accepted
from **any** source. That is only safe while nothing but the proxy can reach the
app port — bind the published ports to loopback (`127.0.0.1:5501:80`) or firewall
them off, otherwise anyone hitting the host directly can spoof `X-Forwarded-Proto`.

---

## Enable it

These files must be on the remote for GitHub Actions to see them:

```bash
git add .github/workflows deploy
git commit -m "Add self-hosted deploy pipeline (dev:5502, main:5501)"
git push
```

Workflows only run once they exist on the branch being merged into, so make sure
this commit reaches both `dev` and `main`.

## Everyday operations

```bash
# tail logs
docker logs -f nop-dev
docker logs -f nop-prod

# status
docker ps --filter name=nop-

# manual redeploy without a merge
SA_PASSWORD='...' ./deploy/deploy.sh dev
```
