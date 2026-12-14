#!/usr/bin/env bash
# Selected HRM rollback validation only. No production DB, migrations, publish or deployment.
# Requires Bash and .NET 8 SDK. Run from any directory with:
#   bash scripts/validate-hrm-single-scope.sh
# Optional: DOTNET_BIN, HRM_ARTIFACTS_DIR and HRM_LOG_DIR override the defaults.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DOTNET="${DOTNET_BIN:-dotnet}"
ARTIFACTS="${HRM_ARTIFACTS_DIR:-$ROOT/.artifacts/hrm-single-scope}"
LOGS="${HRM_LOG_DIR:-$ARTIFACTS/validation-logs}"
mkdir -p "$ARTIFACTS" "$LOGS" "$LOGS/test-results"
ARTIFACTS="$(cd "$ARTIFACTS" && pwd)"
LOGS="$(cd "$LOGS" && pwd)"
cd "$ROOT"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_USE_MSBUILD_SERVER=0
COMMON=(--artifacts-path "$ARTIFACTS" -m:1 -nr:false -p:UseSharedCompilation=false -p:RunAnalyzers=false -v minimal)
printf 'step\texit_code\n' > "$LOGS/summary.tsv"
step() {
    local name="$1"; shift
    printf '\n===== %s =====\n' "$name"
    printf '%q ' "$@" > "$LOGS/$name.command.txt"; printf '\n' >> "$LOGS/$name.command.txt"
    if "$@" 2>&1 | tee "$LOGS/$name.log"; then
        printf '%s\t0\n' "$name" >> "$LOGS/summary.tsv"
    else
        local code="${PIPESTATUS[0]}"
        printf '%s\t%s\n' "$name" "$code" >> "$LOGS/summary.tsv"
        echo "FAILED: $name. This is not a full application build or deployment check." >&2
        exit "$code"
    fi
}
step sdk "$DOTNET" --version
step access-build "$DOTNET" build tests/HrmBranchAccessIsolated/HrmBranchAccessIsolated.csproj "${COMMON[@]}"
step access-tests "$DOTNET" "$ARTIFACTS/bin/HrmBranchAccessIsolated/debug/HrmBranchAccessIsolated.dll"
step integration-build "$DOTNET" build tests/HrmPersonnelImportIntegration/HrmPersonnelImportIntegration.csproj "${COMMON[@]}"
step integration-tests "$DOTNET" "$ARTIFACTS/bin/HrmPersonnelImportIntegration/debug/HrmPersonnelImportIntegration.dll"
step data-tests "$DOTNET" test tests/HrmSingleScopeDataTests/HrmSingleScopeDataTests.csproj "${COMMON[@]}" --logger 'trx;LogFileName=hrm-single-scope-data.trx' --results-directory "$LOGS/test-results"
step pure-tests "$DOTNET" test tests/Inventory.Hrm.Tests/Inventory.Hrm.Tests.csproj "${COMMON[@]}" --logger 'trx;LogFileName=hrm-pure.trx' --results-directory "$LOGS/test-results"
step affected-razor-build "$DOTNET" build tests/HrmWelfareRazorCompile/HrmWelfareRazorCompile.csproj "${COMMON[@]}"
echo "Selected HRM checks passed. Full API/client build, SQL Server, real RBAC, browser and production data are NOT validated by this script."
echo "Logs: $LOGS"
