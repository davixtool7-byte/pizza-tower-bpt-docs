using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UndertaleModLib;
using UndertaleModLib.Models;

public class FontMaps
{
    private static readonly Regex FontLine = new Regex(@"^(\s*)([\w.]+) = (font_add_sprite_ext|tdp_font_add)\((\w+), ""((?:[^""\\]|\\.)*)""(.*)$");

    private readonly UndertaleData port;
    private readonly Dictionary<string, List<UndertaleTexturePageItem>> originalFrames = new Dictionary<string, List<UndertaleTexturePageItem>>();

    public FontMaps(UndertaleData port)
    {
        this.port = port;
        foreach (UndertaleSprite sprite in port.Sprites.Where(sprite => sprite != null && sprite.Name.Content.Contains("font")))
        {
            originalFrames[sprite.Name.Content] = Frames(sprite);
        }
    }

    public string Fix(string portCode, string mergedCode)
    {
        if (!portCode.Contains("font_add_sprite_ext("))
        {
            return mergedCode;
        }

        var portFonts = new Dictionary<string, Match>();
        foreach (Match match in portCode.Split('\n').Select(line => FontLine.Match(line)).Where(match => match.Success))
        {
            portFonts[match.Groups[2].Value] = match;
        }

        string[] lines = mergedCode.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            Match font = FontLine.Match(lines[i]);
            if (!font.Success || !portFonts.TryGetValue(font.Groups[2].Value, out Match portFont) || font.Groups[4].Value != portFont.Groups[4].Value)
            {
                continue;
            }

            UndertaleSprite sprite = port.Sprites.ByName(font.Groups[4].Value);
            string map = font.Groups[5].Value;
            string portMap = portFont.Groups[5].Value;
            if (sprite != null && map != portMap)
            {
                map = ChooseMap(sprite, map, portMap);
                lines[i] = $"{font.Groups[1].Value}{font.Groups[2].Value} = {font.Groups[3].Value}({font.Groups[4].Value}, \"{map}\"{font.Groups[6].Value}";
            }
        }
        return string.Join("\n", lines);
    }

    private static List<UndertaleTexturePageItem> Frames(UndertaleSprite sprite)
    {
        return sprite.Textures.Select(frame => frame.Texture).ToList();
    }

    private static int CountLetters(string map)
    {
        return new StringInfo(Regex.Replace(map, @"\\(.)", "$1")).LengthInTextElements;
    }

    private string ChooseMap(UndertaleSprite sprite, string map, string portMap)
    {
        if (!originalFrames.TryGetValue(sprite.Name.Content, out var frames) || Frames(sprite).SequenceEqual(frames))
        {
            return portMap;
        }
        if (!portMap.EndsWith("/") || map.Contains('/'))
        {
            return map;
        }

        int letters = CountLetters(map);
        if (letters == sprite.Textures.Count)
        {
            sprite.Textures.Add(new UndertaleSprite.TextureEntry { Texture = frames.Last() });
        }
        return letters + 1 == sprite.Textures.Count ? map + "/" : map;
    }
}
