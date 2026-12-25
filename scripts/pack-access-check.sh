#!/usr/bin/env bash
# Pack Telekinesis.AccessCheck, then prove it in a project: three gaps must be found, and none after the repair.
set -euo pipefail
cd "$(dirname "$0")/.."; out="$PWD/artifacts/packages"; rm -f "$out"/Telekinesis.AccessCheck.*.nupkg
dotnet build src/Telekinesis.Medium.Generators -c Release -v q --nologo >/dev/null
dotnet pack src/Telekinesis.AccessCheck -c Release -o "$out" --nologo -v q >/dev/null
box="$(mktemp -d)"; trap 'rm -rf "$box"' EXIT; cd "$box"; export NUGET_PACKAGES="$box/packages"
printf '<configuration><packageSources><add key="local" value="%s" /></packageSources></configuration>' "$out" > nuget.config
cat > App.csproj <<X
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
<ItemGroup><PackageReference Include="Telekinesis.AccessCheck" Version="*-*" PrivateAssets="all" /><Page Include="*.xaml" /></ItemGroup></Project>
X
page(){ echo "<Page xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Button $1 Click='OnCart'><FontIcon/></Button><Border $2/><Button $1><FontIcon/></Button></Page>" > Main.xaml; }
count(){ dotnet build -t:Rebuild --nologo >log 2>&1 || { cat log >&2; echo "the build failed"; return; }; { grep -oE 'Main.xaml\([0-9,]+\): warning ACCESS00[0-9]' log || true; } | sort -u | wc -l; }
page "" "Tapped='Open'"; before=$(count); page "AutomationProperties.Name='Cart'" ""; after=$(count)
echo "found before the repair: $before of 3, after: $after"; [ "$before" = 3 ] && [ "$after" = 0 ]; ls -l "$out"/Telekinesis.AccessCheck.*.nupkg
