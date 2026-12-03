#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 3 || ! -f "$1" || -z "$2" || -z "$3" ]]; then
  echo 'Usage: check-single-host-postgres-fence.sh <compose-file> <database-container> <database-name>' >&2
  exit 2
fi

state="$(docker container inspect --format '{{.HostConfig.NetworkMode}}|{{.HostConfig.RestartPolicy.Name}}|{{len .HostConfig.PortBindings}}|{{.HostConfig.PublishAllPorts}}|{{range $name, $_ := .NetworkSettings.Networks}}{{$name}} {{end}}|{{.State.Status}}|{{.Id}}|{{.State.StartedAt}}' "$2")"
IFS='|' read -r mode restart ports publish_all networks status container_id started_at <<< "$state"
if [[ "$mode" != none || "$restart" != no || "$ports" != 0 || "$publish_all" != false ||
      ( -n "$networks" && "$networks" != 'none ' ) || ( "$status" != running && "$status" != exited ) ]]; then
  echo 'ERROR: the source PostgreSQL container needs network_mode: none, no published ports, and restart: "no".' >&2
  exit 1
fi

# A planned stop keeps StartedAt. Recreating the container or starting it again changes the ID.
printf '%s.%s\n' "$container_id" "${started_at//:/-}"
