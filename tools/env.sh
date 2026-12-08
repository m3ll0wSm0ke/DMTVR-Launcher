# Source before dotnet commands: keeps the SDK, NuGet cache and CLI home on E: (owner rule: never fill C:).
export DOTNET_ROOT="E:/Tools/dotnet"
export PATH="/e/Tools/dotnet:$PATH"
export DOTNET_CLI_HOME="E:/Tools/dotnet-home"
export NUGET_PACKAGES="E:/Tools/nuget-packages"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
