#!/bin/bash
# Runs setup.sql inside the container of SQL Server. How to start it: ../performance.md.
# usage: setup.sh [database]
cd "$(dirname "$0")" || exit 1
SQLCMDPASSWORD=$MSSQL_SA_PASSWORD /opt/mssql-tools18/bin/sqlcmd -C -I -b -S localhost -U sa -d "${1:-Reconciliation}" -i setup.sql
