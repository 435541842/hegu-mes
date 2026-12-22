ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
if [[ -x "$ROOT/.local/dotnet/dotnet" ]]; then export DOTNET_ROOT="$ROOT/.local/dotnet"; fi
export PATH="$DOTNET_ROOT:$PATH" DOTNET_CLI_HOME="$ROOT/.local/home" NUGET_PACKAGES="$ROOT/.local/nuget" DOTNET_CLI_TELEMETRY_OPTOUT=1
export HEGU_TEST_PORT="${HEGU_TEST_PORT:-55437}"
[[ "$HEGU_TEST_PORT" == 55437 || "$HEGU_TEST_PORT" == 55447 ]] || { echo '无效的测试端口' >&2; exit 2; }
