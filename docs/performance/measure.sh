#!/bin/bash
# Measures versions A to E for a year and for a month, on one core and on four. How to start it: ../performance.md.
# usage: measure.sh [database] [versions, for example de] [numbers of cores, for example "1 4 0"; 0 means all]
# Every version runs four times. The first run may read from disk, so the medians are taken from the other three.
database=${1:-Reconciliation}
versions=${2:-a-e}
cores_to_try=${3:-1 4}
cd "$(dirname "$0")" || exit 1

sql() { SQLCMDPASSWORD=$MSSQL_SA_PASSWORD /opt/mssql-tools18/bin/sqlcmd -C -I -b -S localhost -U sa -d "$database" "$@"; }
use_cores() { sql -Q "ALTER DATABASE SCOPED CONFIGURATION SET MAXDOP = $1"; }

work=$(mktemp -d)
trap 'use_cores 0; rm -rf "$work"' EXIT
trap 'exit 1' INT TERM

printf '%-6s %-24s %-20s %8s %8s %8s\n' cores period version cpu_ms time_ms reads
for cores in $cores_to_try; do
    use_cores "$cores" || exit 1
    for period in "2025-01-01 2025-12-31" "2025-03-01 2025-03-31"; do
        for file in [$versions]-*.sql; do
            sed "s/2025-01-01/${period% *}/; s/2025-12-31/${period#* }/" "$file" > "$work/version.sql"
            {
                echo "SET STATISTICS TIME, IO ON;"
                for run in 1 2 3 4; do printf "PRINT 'run'\nGO\n:r %s\nGO\n" "$work/version.sql"; done
            } > "$work/all.sql"
            sql -i "$work/all.sql" > "$work/out.txt" || { cat "$work/out.txt"; exit 1; }

            # Adds up everything between two "run" lines: compiling, executing, and both statements of version B.
            awk '/^run/ { run++ }
                 match($0, / logical reads [0-9]+/) { reads[run] += substr($0, RSTART + 15, RLENGTH - 15) }
                 /CPU time = / { gsub(/[^0-9]+/, " "); cpu[run] += $1; time[run] += $2 }
                 END { for (i = 2; i <= run; i++) print cpu[i], time[i], reads[i] }' "$work/out.txt" > "$work/runs.txt"
            median() { cut -d' ' -f"$1" "$work/runs.txt" | sort -n | sed -n 2p; }
            printf '%-6s %-24s %-20s %8s %8s %8s\n' "${cores/#0/all}" "${period/ / - }" "${file%.sql}" "$(median 1)" "$(median 2)" "$(median 3)"
        done
    done
done
