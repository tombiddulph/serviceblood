#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

blood=.blood/toolchain/0.0.25/blood
if [[ ! -x "$blood" ]]; then
    bash scripts/install-blood.sh
fi
"$blood" pkg fetch
"$blood" build --frozen --opt=2 serviceblood.broker.main -o .blood/serviceblood
exec dotnet run --project samples/aspire/AppHost
