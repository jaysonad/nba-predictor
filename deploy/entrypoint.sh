#!/bin/sh
set -eu
# Fly volumes mount owned by root; hand /data to the unprivileged app user, then drop root.
if [ "$(id -u)" = "0" ]; then
  chown -R app:app /data
  exec setpriv --reuid=app --regid=app --init-groups dotnet /app/NbaPredictor.Api.dll
fi
exec dotnet /app/NbaPredictor.Api.dll
