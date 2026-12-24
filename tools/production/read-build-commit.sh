#!/bin/sh
set -eu

expected=${GITHUB_SHA:-}
workspace=${GITHUB_WORKSPACE:-}
case "$expected" in
  ''|*[!0-9a-f]*) echo 'Release provenance requires a full lowercase GITHUB_SHA' >&2; exit 1 ;;
esac
if [ "${#expected}" -ne 40 ]; then
  echo 'Release provenance requires a full lowercase GITHUB_SHA' >&2
  exit 1
fi
if [ "$(pwd -P)" != "$workspace" ] || [ ! -d .git ]; then
  echo 'Release provenance requires the checked-out GITHUB_WORKSPACE' >&2
  exit 1
fi

# Scope the ownership exception to this Git process and this checkout.
unset GIT_DIR GIT_WORK_TREE GIT_COMMON_DIR
actual=$(git -c safe.directory= -c "safe.directory=$workspace" rev-parse --verify 'HEAD^{commit}')
if [ "$actual" != "$expected" ]; then
  printf 'Release Git HEAD mismatch: expected %s, got %s\n' "$expected" "$actual" >&2
  exit 1
fi
printf '%s\n' "$actual"
