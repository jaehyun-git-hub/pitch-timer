#!/bin/sh
# 맥에서 윈도우용 실행 파일을 만든다. 도커(Docker)만 있으면 된다.
set -e
cd "$(dirname "$0")"
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' PitchTimer.csproj)
mkdir -p ../dist
docker run --rm -v "$PWD":/src:ro -v pitchtimer-nuget:/root/.nuget -v "$PWD/../dist":/out mcr.microsoft.com/dotnet/sdk:9.0 sh -ec "
  cp -r /src /b; cd /b
  dotnet run --project test/Test.csproj
  rm -rf test bin obj
  dotnet build PitchTimer.csproj -c Release -o app --nologo -v q
  cp app/PitchTimer.exe /out/PitchTimer-$version-windows.exe"
ls -l "../dist/PitchTimer-$version-windows.exe"
