#!/usr/bin/env bash
set -euo pipefail

# Export the OpenAPI contract snapshot (frontend/src/app/core/api/openapi.json)
# directly from Muhaasib.Api without requiring Node/Angular tooling.
# Pass --with-frontend for post-pilot web work to also regenerate generated-client.ts via NSwag.
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../../.." && pwd)"
API_PROJECT="$REPO_ROOT/backend/src/Muhaasib.Api/Muhaasib.Api.csproj"
OPENAPI_PATH="$REPO_ROOT/frontend/src/app/core/api/openapi.json"

NO_BUILD=false
WITH_FRONTEND=false
CONFIGURATION="${CONFIGURATION:-Release}"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --no-build)
      NO_BUILD=true
      shift
      ;;
    --with-frontend)
      WITH_FRONTEND=true
      shift
      ;;
    -c|--configuration)
      CONFIGURATION="${2:?missing configuration value}"
      shift 2
      ;;
    *)
      echo "Unknown option: $1" >&2
      echo "Usage: $0 [--no-build] [--with-frontend] [-c|--configuration Release|Debug]" >&2
      exit 1
      ;;
  esac
done

export DOTNET_ROLL_FORWARD=Major
export ASPNETCORE_ENVIRONMENT=Development

RUN_ARGS=(dotnet run --no-launch-profile -c "$CONFIGURATION" --project "$API_PROJECT")
if [[ "$NO_BUILD" == true ]]; then
  RUN_ARGS+=(--no-build)
fi
RUN_ARGS+=(-- --export-openapi-and-exit --output-path "$OPENAPI_PATH")

"${RUN_ARGS[@]}"

if [[ "$WITH_FRONTEND" == true ]]; then
  cd "$REPO_ROOT/frontend"
  npx nswag run nswag.json
fi
