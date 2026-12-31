# Sounds and music

Name the OGG after the sound and put it in `bptptfiles/android/sounds`:

```
mu_medievalentrance_3.ogg
```

All 688 names are in [sounds.txt](../lists/sounds.txt). Music starts with `mu_` and sound effects start with `sfx_`.

## Format

It has to be OGG Vorbis. MP3, WAV and Opus won't work, even if you rename them to `.ogg`.

In Audacity, export as "Ogg Vorbis". With ffmpeg:

```
ffmpeg -i song.mp3 -c:a libvorbis -q:a 5 mu_medievalentrance_3.ogg
```

## Loops

Loop points are set by time. Keep your song the same length and tempo as the original or it will loop in the wrong place.

## Numbered sounds

Some effects pick a random sound each time they play. Those have numbers at the end, like `_2` and `_3`. Replace all of them if you only want to hear yours.
