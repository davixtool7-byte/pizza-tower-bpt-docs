using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UndertaleModLib;

public class ModFile : IDisposable
{
    private static readonly string[] Extensions = { ".win", ".xdelta", ".vcdiff", ".txt", ".ogg", ".wav", ".png", ".json", ".ini" };

    private string unpacked;

    public string FilePath { get; private set; }

    public string Folder => Path.GetDirectoryName(Path.GetFullPath(FilePath));

    public ModFile(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            throw new ConvertException("File not found: " + path);
        }

        FilePath = path;
        try
        {
            string type = File.Exists(path) ? ReadType(path) : "";
            if (type.StartsWith("Rar"))
            {
                throw new ConvertException("Extract the .rar first and use the extracted folder.");
            }
            if (type.StartsWith("PK"))
            {
                Unpack();
            }
            if (Directory.Exists(FilePath))
            {
                FilePath = FindMod(FilePath);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public UndertaleData Load(string originalPath)
    {
        byte[] data = File.ReadAllBytes(FilePath);
        if (Vcdiff.IsPatch(data))
        {
            try
            {
                data = Vcdiff.Apply(File.ReadAllBytes(originalPath), data);
            }
            catch (NotSupportedException)
            {
                throw new ConvertException("This .xdelta uses secondary compression. Patch the game on PC and convert the new data.win.");
            }
            catch (Exception)
            {
                throw new ConvertException("This .xdelta was not made for the 1.1.28 data.win.");
            }
        }
        try
        {
            return UndertaleIO.Read(new MemoryStream(data), (warning, important) => { }, message => { });
        }
        catch (Exception)
        {
            throw new ConvertException("This file is not a .xdelta or a data.win.");
        }
    }

    public void Dispose()
    {
        if (unpacked != null && Directory.Exists(unpacked))
        {
            Directory.Delete(unpacked, true);
        }
        unpacked = null;
    }

    private static string ReadType(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        return new string(reader.ReadBytes(4).Select(value => (char)value).ToArray());
    }

    private void Unpack()
    {
        unpacked = Path.Combine(Path.GetTempPath(), "ptmod_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(unpacked);
        string root = Path.GetFullPath(unpacked) + Path.DirectorySeparatorChar;

        using var zip = ZipFileOpen(FilePath);
        foreach (var entry in zip.Entries)
        {
            string target = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (entry.Name == "" || !target.StartsWith(root) || !Extensions.Contains(Path.GetExtension(entry.Name).ToLowerInvariant()))
            {
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            using var input = entry.Open();
            using var output = File.Create(target);
            input.CopyTo(output);
        }
        FilePath = unpacked;
    }

    private static ZipArchive ZipFileOpen(string path)
    {
        return new ZipArchive(File.OpenRead(path));
    }

    private static string FindMod(string folder)
    {
        string[] files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
        string game = files
            .Where(file => Path.GetFileName(file).Equals("data.win", StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file.Length)
            .FirstOrDefault();
        if (game != null)
        {
            return game;
        }

        List<string> patches = files
            .Where(file => file.EndsWith(".xdelta", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".vcdiff", StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file)
            .ToList();
        if (patches.Count == 0)
        {
            throw new ConvertException("There is no data.win or .xdelta in this mod.");
        }
        if (patches.Count > 1)
        {
            throw new ConvertException("This mod has more than one patch. Pick one: " + string.Join(", ", patches.Select(Path.GetFileName)));
        }
        return patches[0];
    }
}
