#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

if ! command -v dotnet >/dev/null 2>&1; then
  if [ -x "$HOME/.dotnet/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet"
    export PATH="$DOTNET_ROOT:$PATH"
  else
    echo "错误：未找到 dotnet SDK。请先安装 .NET 8 SDK。" >&2
    exit 1
  fi
fi

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1

cd "$REPO_ROOT"

echo "==> [1/2] 运行核心单元测试 (WinAutoHotspot.Core.Tests)..."
dotnet test tests/WinAutoHotspot.Core.Tests/WinAutoHotspot.Core.Tests.csproj -c Release

echo "==> [2/2] 交叉编译 Windows 64 位零依赖单文件 exe..."
rm -rf dist/win-x64
dotnet publish src/WinAutoHotspot.App/WinAutoHotspot.App.csproj \
  -c Release \
  -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:PublishReadyToRun=false \
  -p:ContinuousIntegrationBuild=true \
  -p:DebugType=none \
  -p:DebugSymbols=false \
  -o dist/win-x64

echo "==> 编译完成，产物位置："
ls -lh dist/win-x64/WinAutoHotspot.exe
