using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

public class PortApk
{
    private static readonly Regex Word = new Regex(@"^\w+$");

    public byte[] Game { get; }

    public HashSet<string> Symbols { get; } = new HashSet<string>();

    public HashSet<string> SymbolEndings { get; } = new HashSet<string>();

    public PortApk(string path)
    {
        using var zip = new ZipArchive(File.OpenRead(path));
        Game = Read(zip.GetEntry("assets/game.droid"));
        ReadSymbols(Read(zip.Entries.FirstOrDefault(entry => entry.FullName.EndsWith("libyoyo.so"))));
    }

    public bool HasFunction(string name)
    {
        return Symbols.Contains(name) || SymbolEndings.Contains(name);
    }

    private static byte[] Read(ZipArchiveEntry entry)
    {
        if (entry == null)
        {
            throw new ConvertException("The APK in the base folder is not the Pizza Tower port.");
        }
        using var stream = entry.Open();
        var data = new MemoryStream((int)entry.Length);
        stream.CopyTo(data);
        return data.ToArray();
    }

    private void ReadSymbols(byte[] library)
    {
        int start = 0;
        for (int i = 0; i < library.Length; i++)
        {
            if (library[i] != 0)
            {
                continue;
            }

            int length = i - start;
            if (length > 1 && length < 90)
            {
                string text = Encoding.ASCII.GetString(library, start, length);
                if (Word.IsMatch(text))
                {
                    Symbols.Add(text);
                    for (int at = 1; at < text.Length - 2; at++)
                    {
                        if (text[at - 1] == '_')
                        {
                            SymbolEndings.Add(text.Substring(at));
                        }
                    }
                }
            }
            start = i + 1;
        }
    }
}
