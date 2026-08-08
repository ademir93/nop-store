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
