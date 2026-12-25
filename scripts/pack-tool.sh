#!/usr/bin/env bash
# Pack the `telekinesis` .NET tool (with its Windows half) into artifacts/packages, install it in an empty place and start it.
# Publishes nothing. scripts/release.sh makes the whole release, with the archives.
set -euo pipefail
cd "$(dirname "$0")/.."; out="$PWD/artifacts/packages"; mkdir -p "$out"; rm -f "$out"/Telekinesis.[0-9]*.nupkg
version=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' src/Telekinesis.Cli/Telekinesis.Cli.csproj)
rm -rf src/Telekinesis.Cli/bin/Release/net10.0-windows/publish # nothing old may slip into the package
dotnet publish src/Telekinesis.Cli -c Release -f net10.0-windows -v q --nologo
dotnet pack src/Telekinesis.Cli -c Release -p:TargetFrameworks=net10.0 -p:PackWinPayload=true -o "$out" -v q --nologo
unzip -l "$out/Telekinesis.$version.nupkg" > "$out/contents.txt"; grep -q "tools/net10.0/any/win/Telekinesis" "$out/contents.txt" || { echo "the Windows half is missing" >&2; exit 1; }; rm "$out/contents.txt"
box="$(mktemp -d)"; trap 'rm -rf "$box"' EXIT
NUGET_PACKAGES="$box/packages" dotnet tool install Telekinesis --version "$version" --source "$out" --tool-path "$box/tool" >/dev/null
said=$("$box/tool/telekinesis" --version); echo "installed, and it says: $said"; [[ "$said" == *"$version"* ]]
ls -l "$out/Telekinesis.$version.nupkg"
