# How to build Yafc from sources

- Download the sources,
- Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0),
- Run `dotnet publish Yafc/Yafc.csproj -c Release -r <runtime> -o Build`, where `<runtime>` is `win-x64`, `linux-x64`, `osx-x64` (Intel Macs) or `osx-arm64` (Apple Silicon Macs). Add `--self-contained` to include the .NET runtime, so it doesn't need to be installed to run Yafc.
- Your built copy is located in `Build`.
- If you want to run Yafc after that, please refer to the installation instructions in Readme.

The release files are built by the [Release workflow](../.github/workflows/release.yml), see [How to make a release](HowToRelease.md).
