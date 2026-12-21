#!/usr/bin/env bash
# Kvanity.exe'yi derler ve release/ klasorune kopyalar (Windows'ta: dotnet build da yeterli).
set -euo pipefail
cd "$(dirname "$0")"
dotnet run -c Release --project tests/ProtocolTests
dotnet build src/Kvanity/Kvanity.csproj -c Release
mkdir -p release
cp src/Kvanity/bin/Release/net472/Kvanity.exe release/Kvanity.exe
echo "Hazir: release/Kvanity.exe"
