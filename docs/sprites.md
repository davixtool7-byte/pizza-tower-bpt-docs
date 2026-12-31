# Sprites

Name the PNG after the sprite and put it in `bptptfiles/android/sprites`.

## Finding a sprite

Open `info.txt`. Each line has the name, frame count, size and origin:

```
spr_player_idle | 21 | 100 x 100 | 50, 50
```

That is Peppino standing still: 21 frames, 100x100 each.

## Strips

Put all the frames side by side in one PNG. For the sprite above that's a 2100x100 image called `spr_player_idle.png`.

The game cuts it using the original frame count. If yours has a different number of frames, add it to the name:

```
spr_player_idle_strip10.png
```

## Separate frames

Number them from 0:

```
spr_player_idle_0.png
spr_player_idle_1.png
spr_player_idle_2.png
```

Or put them in a folder named after the sprite, such as `sprites/spr_player_idle/0.png`.

All frames need to be the same size. Any frame that doesn't match the first one is skipped.

## Using another size

Your sprite can be bigger or smaller than the original. It stays centered and keeps its feet on the ground. The hitbox doesn't change.

## Palettes

Peppino and The Noise get their clothes from a palette swap. If you want the outfits to keep working, only use colors from the original sprite. Any other color stays the same on every outfit.

## Size limits

A frame can't be larger than 4096x4096.

There's also a memory limit for all replaced sprites, between 64 and 400 MB depending on the phone's RAM. A 2 GB phone gets around 200 MB. To work out what a sprite costs, multiply width x height x 4 x frames. The idle example is about 0.8 MB.

Once the limit is reached, the remaining sprites keep their original look.
