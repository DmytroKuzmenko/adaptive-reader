#!/usr/bin/env bash
# Records docs/images/demo.webp from a new build with an empty database. Needs Docker and nothing else.
# DOCKER_BUILD_FLAGS is passed to `docker build`, for example to limit it on a shared machine.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

export COMPOSE_PROJECT_NAME="${COMPOSE_PROJECT_NAME:-adaptive-reader-demo}"
trap 'docker compose down --volumes --timeout 5; docker image rm "$COMPOSE_PROJECT_NAME-app" "$COMPOSE_PROJECT_NAME-record"' EXIT

# shellcheck disable=SC2086 # several flags are allowed
docker build ${DOCKER_BUILD_FLAGS:-} -t "$COMPOSE_PROJECT_NAME-app" ../..
# shellcheck disable=SC2086
docker build ${DOCKER_BUILD_FLAGS:-} -t "$COMPOSE_PROJECT_NAME-record" .
docker compose run --rm --user "$(id -u):$(id -g)" record
