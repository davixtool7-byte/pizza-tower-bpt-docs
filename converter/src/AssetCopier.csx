using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UndertaleModLib;
using UndertaleModLib.Models;

public class AssetCopier
{
    private const int LargeSound = 262144;

    private readonly UndertaleData original;
    private readonly UndertaleData mod;
    private readonly UndertaleData port;
    private readonly TextureCopier textures;
    private readonly bool croppedMasks;

    public HashSet<string> NewObjects { get; } = new HashSet<string>();

    public AssetCopier(UndertaleData original, UndertaleData mod, UndertaleData port)
    {
        this.original = original;
        this.mod = mod;
        this.port = port;
        textures = new TextureCopier(original, mod, port);
        croppedMasks = port.IsVersionAtLeast(2024, 6);
    }

    public UndertaleSprite Find(UndertaleSprite sprite)
    {
        return sprite == null ? null : port.Sprites.ByName(sprite.Name.Content);
    }

    public UndertaleGameObject Find(UndertaleGameObject gameObject)
    {
        return gameObject == null ? null : port.GameObjects.ByName(gameObject.Name.Content);
    }

    public void AddObjects()
    {
        foreach (UndertaleGameObject source in mod.GameObjects.Where(source => source != null && Find(source) == null))
        {
            port.GameObjects.Add(new UndertaleGameObject { Name = port.Strings.MakeString(source.Name.Content) });
            NewObjects.Add(source.Name.Content);
        }
    }

    public void CopySprites()
    {
        foreach (UndertaleSprite source in mod.Sprites)
        {
            if (source == null || (source.IsSpecialType && source.SSpriteType != UndertaleSprite.SpriteType.Normal))
            {
                continue;
            }

            UndertaleSprite before = original.Sprites.ByName(source.Name.Content);
            UndertaleSprite target = Find(source);
            if (target == null)
            {
                target = new UndertaleSprite
                {
                    Name = port.Strings.MakeString(source.Name.Content),
                    IsSpecialType = true,
                    SVersion = 3,
                    SSpriteType = UndertaleSprite.SpriteType.Normal
                };
                CopySprite(source, target);
                port.Sprites.Add(target);
            }
            else if (before != null && !AreEqual(before, source))
            {
                CopySprite(source, target);
            }
        }
    }

    public void CopyTilesets()
    {
        foreach (UndertaleBackground source in mod.Backgrounds.Where(source => source != null))
        {
            UndertaleBackground before = original.Backgrounds.ByName(source.Name.Content);
            UndertaleBackground target = port.Backgrounds.ByName(source.Name.Content);
            if (target == null)
            {
                target = new UndertaleBackground { Name = port.Strings.MakeString(source.Name.Content) };
                port.Backgrounds.Add(target);
            }
            else if (before == null || (textures.AreEqual(before.Texture, source.Texture) && before.GMS2TileCount == source.GMS2TileCount))
            {
                continue;
            }

            target.Transparent = source.Transparent;
            target.Smooth = source.Smooth;
            target.Texture = textures.Copy(source.Texture);
            target.GMS2TilesetVersion = port.Backgrounds[0].GMS2TilesetVersion;
            target.GMS2TileWidth = source.GMS2TileWidth;
            target.GMS2TileHeight = source.GMS2TileHeight;
            target.GMS2TileSeparationX = 0;
            target.GMS2TileSeparationY = 0;
            target.GMS2OutputBorderX = source.GMS2OutputBorderX;
            target.GMS2OutputBorderY = source.GMS2OutputBorderY;
            target.GMS2TileColumns = source.GMS2TileColumns;
            target.GMS2ItemsPerTileCount = source.GMS2ItemsPerTileCount;
            target.GMS2TileCount = source.GMS2TileCount;
            target.GMS2FrameLength = source.GMS2FrameLength;
            target.GMS2ExportedSprite = Find(source.GMS2ExportedSprite);
            target.GMS2TileIds.Clear();
            foreach (var tile in source.GMS2TileIds)
            {
                target.GMS2TileIds.Add(tile);
            }
        }
    }

    public void WriteTextures()
    {
        textures.WritePages();
    }

    public void CopySounds(string folder)
    {
        foreach (UndertaleSound source in mod.Sounds)
        {
            if (source == null || port.Sounds.ByName(source.Name.Content) != null)
            {
                continue;
            }

            string name = source.Name.Content;
            byte[] data = FindAudio(source, folder);
            if (data != null && data.Length > LargeSound && data[0] == 'R')
            {
                data = Compress(data);
            }

            bool ogg = data != null && data[0] == 'O' && data[1] == 'g';
            string extension = ogg ? ".ogg" : ".wav";
            UndertaleEmbeddedAudio audio = null;
            if (data != null)
            {
                audio = new UndertaleEmbeddedAudio { Name = new UndertaleString("EmbeddedSound " + port.EmbeddedAudio.Count), Data = data };
                port.EmbeddedAudio.Add(audio);
            }

            var flags = UndertaleSound.AudioEntryFlags.Regular | UndertaleSound.AudioEntryFlags.IsEmbedded;
            port.Sounds.Add(new UndertaleSound
            {
                Name = port.Strings.MakeString(name),
                Type = port.Strings.MakeString(extension),
                File = port.Strings.MakeString(name + extension),
                Flags = ogg ? flags | UndertaleSound.AudioEntryFlags.IsCompressed : flags,
                Volume = source.Volume,
                Pitch = source.Pitch,
                Effects = source.Effects,
                Preload = true,
                AudioFile = audio,
                AudioID = audio == null ? -1 : port.EmbeddedAudio.Count - 1,
                AudioGroup = port.AudioGroups[port.GetBuiltinSoundGroupID()],
                GroupID = port.GetBuiltinSoundGroupID()
            });
        }
    }

    public void CopyShaders()
    {
        foreach (UndertaleShader source in mod.Shaders)
        {
            if (source == null || port.Shaders.ByName(source.Name.Content) != null)
            {
                continue;
            }

            var shader = new UndertaleShader
            {
                Name = port.Strings.MakeString(source.Name.Content),
                Type = source.Type,
                Version = port.Shaders[0].Version,
                GLSL_ES_Vertex = port.Strings.MakeString(source.GLSL_ES_Vertex.Content),
                GLSL_ES_Fragment = port.Strings.MakeString(source.GLSL_ES_Fragment.Content),
                GLSL_Vertex = port.Strings.MakeString(source.GLSL_Vertex.Content),
                GLSL_Fragment = port.Strings.MakeString(source.GLSL_Fragment.Content),
                HLSL9_Vertex = port.Strings.MakeString(""),
                HLSL9_Fragment = port.Strings.MakeString("")
            };
            foreach (var attribute in source.VertexShaderAttributes)
            {
                shader.VertexShaderAttributes.Add(new UndertaleShader.VertexShaderAttribute { Name = port.Strings.MakeString(attribute.Name.Content) });
            }
            port.Shaders.Add(shader);
        }
    }

    public void CopyObjectSettings()
    {
        foreach (UndertaleGameObject source in mod.GameObjects.Where(source => source != null))
        {
            UndertaleGameObject before = original.GameObjects.ByName(source.Name.Content);
            if (before != null && Describe(before) == Describe(source))
            {
                continue;
            }

            UndertaleGameObject target = Find(source);
            target.Sprite = Find(source.Sprite);
            target.ParentId = Find(source.ParentId);
            target.TextureMaskId = Find(source.TextureMaskId);
            target.Visible = source.Visible;
            target.Solid = source.Solid;
            target.Persistent = source.Persistent;
            target.Depth = source.Depth;
            if (NewObjects.Contains(source.Name.Content))
            {
                target.Managed = true;
            }
        }
    }

    private static string Describe(UndertaleGameObject source)
    {
        return $"{source.Sprite?.Name.Content}|{source.ParentId?.Name.Content}|{source.TextureMaskId?.Name.Content}|{source.Visible}|{source.Solid}|{source.Persistent}|{source.Depth}";
    }

    private bool AreEqual(UndertaleSprite a, UndertaleSprite b)
    {
        if (a.Width != b.Width || a.Height != b.Height || a.OriginX != b.OriginX || a.OriginY != b.OriginY
            || a.MarginLeft != b.MarginLeft || a.MarginRight != b.MarginRight || a.MarginTop != b.MarginTop || a.MarginBottom != b.MarginBottom
            || a.GMS2PlaybackSpeed != b.GMS2PlaybackSpeed || a.GMS2PlaybackSpeedType != b.GMS2PlaybackSpeedType
            || a.SepMasks != b.SepMasks || a.CollisionMasks.Count != b.CollisionMasks.Count || a.Textures.Count != b.Textures.Count)
        {
            return false;
        }
        for (int i = 0; i < a.CollisionMasks.Count; i++)
        {
            if (!a.CollisionMasks[i].Data.AsSpan().SequenceEqual(b.CollisionMasks[i].Data))
            {
                return false;
            }
        }
        for (int i = 0; i < a.Textures.Count; i++)
        {
            if (!textures.AreEqual(a.Textures[i]?.Texture, b.Textures[i]?.Texture))
            {
                return false;
            }
        }
        return true;
    }

    private void CopySprite(UndertaleSprite source, UndertaleSprite target)
    {
        target.Width = source.Width;
        target.Height = source.Height;
        target.OriginX = source.OriginX;
        target.OriginY = source.OriginY;
        target.MarginLeft = source.MarginLeft;
        target.MarginRight = source.MarginRight;
        target.MarginTop = source.MarginTop;
        target.MarginBottom = source.MarginBottom;
        target.Transparent = source.Transparent;
        target.Smooth = source.Smooth;
        target.BBoxMode = source.BBoxMode;
        target.SepMasks = source.SepMasks;
        target.GMS2PlaybackSpeed = source.GMS2PlaybackSpeed;
        target.GMS2PlaybackSpeedType = source.GMS2PlaybackSpeedType;

        target.Textures.Clear();
        foreach (var frame in source.Textures)
        {
            target.Textures.Add(new UndertaleSprite.TextureEntry { Texture = textures.Copy(frame?.Texture) });
        }

        target.CollisionMasks.Clear();
        if (croppedMasks && source.SepMasks != UndertaleSprite.SepMaskType.Precise)
        {
            return;
        }
        foreach (var mask in source.CollisionMasks)
        {
            var copy = target.NewMaskEntry(port);
            if (croppedMasks)
            {
                CropMask(source, mask.Data, target, copy.Data);
            }
            else
            {
                Buffer.BlockCopy(mask.Data, 0, copy.Data, 0, Math.Min(mask.Data.Length, copy.Data.Length));
            }
            target.CollisionMasks.Add(copy);
        }
    }

    private void CropMask(UndertaleSprite source, byte[] full, UndertaleSprite target, byte[] cropped)
    {
        var (width, height) = target.CalculateMaskDimensions(port);
        int fullStride = ((int)source.Width + 7) / 8;
        int croppedStride = (width + 7) / 8;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int fullX = x + source.MarginLeft;
                int fullY = y + source.MarginTop;
                if (fullX < 0 || fullY < 0 || fullX >= source.Width || fullY >= source.Height)
                {
                    continue;
                }
                if ((full[fullY * fullStride + fullX / 8] & (128 >> (fullX % 8))) != 0)
                {
                    cropped[y * croppedStride + x / 8] |= (byte)(128 >> (x % 8));
                }
            }
        }
    }

    private static byte[] FindAudio(UndertaleSound sound, string folder)
    {
        byte[] data = sound.AudioFile?.Data;
        if (data == null || data.Length < 16)
        {
            string file = new[] { sound.File?.Content, sound.Name.Content + ".ogg", sound.Name.Content + ".wav" }
                .Where(name => !string.IsNullOrEmpty(name))
                .Select(name => Path.Combine(folder, name))
                .FirstOrDefault(File.Exists);
            data = file == null ? null : File.ReadAllBytes(file);
        }
        return data == null || data.Length < 16 ? null : data;
    }

    private static byte[] Compress(byte[] wav)
    {
        string input = Path.GetTempFileName();
        string output = input + ".ogg";
        try
        {
            File.WriteAllBytes(input, wav);
            var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardInput = true };
            foreach (string argument in new[] { "-v", "error", "-y", "-i", input, "-vn", "-c:a", "libvorbis", "-q:a", "4", output })
            {
                start.ArgumentList.Add(argument);
            }
            using Process process = Process.Start(start);
            process.StandardInput.Close();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 && File.Exists(output) ? File.ReadAllBytes(output) : wav;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return wav;
        }
        finally
        {
            File.Delete(input);
            File.Delete(output);
        }
    }
}
