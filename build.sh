#!/usr/bin/env bash
# Tests, builds both apps and copies them to release/.
set -euo pipefail
cd "$(dirname "$0")"
dotnet run -c Release --project tests/ProtocolTests
mkdir -p release
for app in Sender Receiver; do
  dotnet build "src/$app/$app.csproj" -c Release
  cp "src/$app/bin/Release/net472/Kvanity$app.exe" release/
done
ls -l release
