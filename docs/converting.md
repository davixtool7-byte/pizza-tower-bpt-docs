# Converting PC mods

The converter compares a PC mod with the original game and moves the changes to the port. You get a `.bptmod` to put on your phone.

## Setup

1. Download the [converter](../converter) folder.
2. Download [UndertaleModTool CLI 0.9.2.0](https://github.com/UnderminersTeam/UndertaleModTool/releases/tag/0.9.2.0) and extract it to `converter/utmt`.
3. Copy the port's APK to `converter/base`. It has to be the same one you have installed.
4. Copy the original 1.1.28 `data.win` from your Steam copy to `converter/base`.

Keep only one APK in `base`.

## Converting

On Windows, drag the mod onto `convert.bat`.

On Linux:

```
./convert.sh mod.xdelta
```

It takes a `.xdelta`, a `data.win`, a `.zip` or a folder. Extract `.rar` files first.

The result goes to `converter/output`. Big mods need about 5 GB of free RAM.

Large WAV files are compressed if you have ffmpeg installed. Without it the mod still works, but the file is bigger.

## New versions of the port

A `.bptmod` only works with the APK it was made with. When the port updates, replace the APK in `base` and convert the mod again. If you share a converted mod, say which version of the port it's for.

## What can't be converted

- YYC mods, since they don't have readable code
- Fan games rebuilt from scratch instead of modded from the original
- Mods for any version other than 1.1.28
- `.xdelta` files with secondary compression. Patch the game on PC and convert the new `data.win`

Windows DLL and Steam functions don't exist on Android. The converter leaves them empty, so any feature that needs them won't work.

The converter doesn't fix bugs. If the mod has one on PC, it will have it on the phone.
