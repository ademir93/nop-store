#!/usr/bin/env bash
#
# Deploy one nopCommerce environment. Called by the GitHub Actions workflows.
#
#   ./deploy.sh dev    -> builds & runs the app on host port 5502 (Development)
#   ./deploy.sh prod   -> builds & runs the app on host port 5501 (Production)
#
# Requires: docker, docker compose, and the env var SA_PASSWORD (the shared
# SQL Server 'sa' password, injected from the GitHub Actions secret).
set -euo pipefail

ENV="${1:-}"
case "$ENV" in
  dev)  PORT=5502; ASPNET_ENV="Development" ;;
  prod) PORT=5501; ASPNET_ENV="Production"  ;;
  *) echo "usage: $0 <dev|prod>" >&2; exit 1 ;;
esac

: "${SA_PASSWORD:?SA_PASSWORD must be set (SQL Server sa password)}"

# Run relative to this script's own directory regardless of caller.
cd "$(dirname "$(readlink -f "$0")")"

echo ">> [$ENV] ensuring shared docker network 'nopnet' exists"
docker network inspect nopnet >/dev/null 2>&1 || docker network create nopnet

echo ">> [$ENV] ensuring shared SQL Server is up"
SA_PASSWORD="$SA_PASSWORD" docker compose -f docker-compose.db.yml -p nop-db up -d

echo ">> [$ENV] building image and (re)starting app container on port $PORT"
NOP_ENV="$ENV" \
NOP_PORT="$PORT" \
ASPNETCORE_ENVIRONMENT="$ASPNET_ENV" \
  docker compose -f docker-compose.app.yml -p "nop-$ENV" up -d --build

echo ">> [$ENV] pruning dangling images"
docker image prune -f >/dev/null

echo ">> [$ENV] done. App is on http://<this-host>:$PORT"
