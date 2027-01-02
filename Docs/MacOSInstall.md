# Installing Yafc on macOS

The release files contain all the libraries that Yafc needs (Lua and SDL2), so you only have to install .NET 10. The Yafc files are not signed by Apple, so macOS blocks them until you remove the quarantine flag.

1. Download the latest [Yafc-CE release](https://github.com/Yafc-CE/yafc-ce/releases). The macOS files have the old name OSX: `OSX-arm64` is for Apple Silicon Macs, and `OSX-intel` is for Intel Macs. Extract the file.
2. Install the [.NET 10 Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0): download the macOS installer, `Arm64` for Apple Silicon Macs or `x64` for Intel Macs. A newer version, like .NET 11, does not replace it.
3. Open a terminal and go to the extracted folder, for example `cd ~/Downloads/OSX-arm64`.
4. Remove the quarantine flag from the Yafc files:
   ```
   xattr -dr com.apple.quarantine .
   ```
5. Start Yafc with `./Yafc`. If you get a "permission denied" error, run `chmod +x Yafc` first.

If you prefer [Homebrew](https://brew.sh/), you can install .NET with `brew install dotnet@10` in step 2. Yafc doesn't find that version by itself, so run this before you start Yafc:
```
export DOTNET_ROOT="$(brew --prefix dotnet@10)/libexec"
```
This only applies to the current terminal window. Add the line to `~/.zshrc` to make it permanent.

## Selecting the Factorio folders

In the welcome screen, select these folders:
- Factorio data folder:
  - Standalone version: `/Applications/factorio.app/Contents/data`
  - Steam version: `~/Library/Application Support/Steam/steamapps/common/Factorio/factorio.app/Contents/data`
- Mods folder: `~/Library/Application Support/factorio/mods`

If you type or paste a path, replace `~` with your home folder, like `/Users/<your user name>`.

## Building from source

See [How to build Yafc from sources](HowToBuild.md). The repository already contains the Lua and SDL2 libraries, so you don't have to build those. If you prefer not to use the included files, you can build both from their original source code before you build Yafc.

For SDL2, run `sdl/build-macos.sh`. It downloads the official SDL2 sources and replaces the libraries in the repository. See the [SDL readme](../sdl/README.md) for what you need to install first.

For Lua:
- Download and extract the [lua 5.2.1 source code](https://www.lua.org/ftp/lua-5.2.1.tar.gz)
- Apply the [.patch](../lua/lua-5.2.1.patch) file to the extracted lua source code.
- Modify the `src/Makefile` to include the following two lines. Note that the second line must start with a tab:
```
liblua.dylib: $(CORE_O) $(LIB_O)
        $(CC) -dynamiclib -o $@ $^ $(LIBS)
```
- Run `make macosx` in the root directory
- Run `make -C src liblua.dylib`. This will create `src/liblua.a` and `src/liblua.dylib`.
- Overwrite `liblua52.a` and `liblua52.dylib` in `Yafc/lib/osx-arm64` (Apple Silicon Macs) or `Yafc/lib/osx` (Intel Macs) with the two created files. For example, on Apple Silicon:
```
cp src/liblua.a <yafc repo>/Yafc/lib/osx-arm64/liblua52.a
cp src/liblua.dylib <yafc repo>/Yafc/lib/osx-arm64/liblua52.dylib
```
