# Fixing problems

## Messages in the MODS menu

**"The game needs access to files to use mods."**
Press ALLOW FILE ACCESS and turn it on for Pizza Tower.

**"PC mods must be converted first."**
You added a `.xdelta` or `data.win`. See [Converting PC mods](converting.md).

**"This mod was made for another version of the game."**
Convert the mod again with the APK you have installed.

**"This file is not a valid mod."**
The download is broken, or the zip has no `sprites`, `sounds` or `lang` folder.

**"Not enough free space on the phone."**
Converted mods need around 300 MB free while installing.

**"The mod failed to start and was turned off."**
The game failed to open twice in a row with that mod on.

## My sprite didn't change

- Check the name in `info.txt`. Capital letters matter.
- Make sure it's a real PNG and not a renamed JPG.
- Close the game from the recent apps screen and open it again.
- You may have hit the [memory limit](sprites.md#size-limits).

## My animation is cut in the wrong places

The frame count is wrong. Add `_strip` and the right number to the file name.

## My sound doesn't play

It's probably not OGG Vorbis. See [Sounds and music](sounds.md#format).

## The game stopped opening after I added files

Rename the `sprites` folder and try again. If the game opens, put the files back a few at a time until you find the bad one.

## Old Android versions

Converted mods were tested on Android 13. Android 10 and older load them in a different way that hasn't been tested yet.
