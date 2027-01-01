# Installing Yafc on Linux

## Arch
There is an AUR package for yafc-ce: [`factorio-yafc-ce-git`](https://aur.archlinux.org/packages/factorio-yafc-ce-git).
Once the package is installed, it can be run with `factorio-yafc`. Note that dotnet runtime v10 is required.

## Debian-based
- Download the latest Yafc-ce release.
- [Install dotnet core (runtime version: v10)](https://learn.microsoft.com/en-us/dotnet/core/install/linux-debian)
- Install SDL2:
  - `sudo apt-get install libsdl2-2.0-0`
  - `sudo apt-get install libsdl2-image-2.0-0`
  - `sudo apt-get install libsdl2-ttf-2.0-0`
  - For reference, have following libraries: SDL2-2.0.so.0, SDL2_ttf-2.0.so.0, SDL2_image-2.0.so.0
- Make sure you have OpenGL available.
- Use the `Yafc` executable to run (you might need to give it executable permissions: `chmod +x Yafc`).

## Flathub
Note that [the version available on Flathub](https://flathub.org/apps/details/com.github.petebuffon.yafc) is not the Community Edition. Its repo can be found at https://github.com/petebuffon/yafc.

## Other
In general, ensure you have SDL2, OpenGL and dotnet runtime v10. Use the `Yafc` executable to run.
