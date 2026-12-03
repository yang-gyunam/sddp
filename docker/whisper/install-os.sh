#!/bin/sh
# SPDX-License-Identifier: Apache-2.0
# Installs the package set named in a lock file. Each lock version is the audited minimum:
# Ubuntu keeps only the latest update of a package in its indexes, so an exact version
# stops being installable after the next security update (and ports.ubuntu.com, used by
# ARM64, has no snapshot service). The installed set must still equal the lock's package
# set, and every version must be at least the locked one. Newer versions are listed.
set -eu
export LC_ALL=C DEBIAN_FRONTEND=noninteractive
lock=$1
installed=$(mktemp)
expected_names=$(mktemp)
actual_names=$(mktemp)
trap 'rm -f "$installed" "$expected_names" "$actual_names"' EXIT
dpkg-query -W -f='${Package}\t${Version}\n' | sort > "$installed"

set --
while IFS='	' read -r package minimum; do
  current=$(awk -v name="$package" '$1 == name { print $2 }' "$installed")
  if [ -z "$current" ] || dpkg --compare-versions "$current" lt "$minimum"; then
    set -- "$@" "$package"
  fi
done < "$lock"
if [ "$#" -gt 0 ]; then
  apt-get update -o Acquire::Retries=3
  apt-get install -y --no-install-recommends "$@"
  rm -rf /var/lib/apt/lists/*
fi

dpkg-query -W -f='${Package}\t${Version}\n' | sort > "$installed"
cut -f1 "$lock" | sort > "$expected_names"
cut -f1 "$installed" > "$actual_names"
if ! diff -u "$expected_names" "$actual_names"; then
  echo 'The installed package set differs from the lock. Review the change and update the lock.' >&2
  exit 1
fi
status=0
while IFS='	' read -r package minimum; do
  current=$(awk -v name="$package" '$1 == name { print $2 }' "$installed")
  if dpkg --compare-versions "$current" lt "$minimum"; then
    echo "ERROR: $package $current is older than the locked minimum $minimum" >&2
    status=1
  elif [ "$current" != "$minimum" ]; then
    echo "newer than lock: $package $minimum -> $current"
  fi
done < "$lock"
exit "$status"
