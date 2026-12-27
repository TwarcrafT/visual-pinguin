#!/bin/sh
export DOTNET_ROOT=/app/lib/dotnet8/lib
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export PATH=/app/bin:/app/lib/dotnet8/bin:$PATH
export LD_LIBRARY_PATH=/app/lib/dotnet8/lib${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}
exec /app/lib/dotnet8/lib/dotnet /app/lib/visual-pinguin/VisualPinguin.dll "$@"
