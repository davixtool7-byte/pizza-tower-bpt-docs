using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UndertaleModLib;
using UndertaleModLib.Models;

public class Converter
{
    private const int NamedReferences = 5000;

    private readonly string apkPath;
    private readonly string originalPath;

    public List<string> Warnings { get; } = new List<string>();

    public Converter(string apkPath, string originalPath)
    {
        this.apkPath = apkPath;
        this.originalPath = originalPath;
    }

    public void Convert(string modPath, string outputPath, string name)
    {
        using var file = new ModFile(modPath);
        var apk = new PortApk(apkPath);
        Task<UndertaleData> loading = Task.Run(() => Load(File.ReadAllBytes(originalPath)));
        UndertaleData mod = file.Load(originalPath);
        UndertaleData original = loading.Result;
        UndertaleData port = Load(apk.Game);
        CheckMod(original, mod);

        byte[] game = Build(original, mod, port, apk, file.Folder);
        Save(outputPath, name, apk.Game, game, Path.Combine(file.Folder, "lang"));
    }

    private static UndertaleData Load(byte[] data)
    {
        return UndertaleIO.Read(new MemoryStream(data), (warning, important) => { }, message => { });
    }

    private static void CheckMod(UndertaleData original, UndertaleData mod)
    {
        if (mod.IsYYC())
        {
            throw new ConvertException("This is a YYC mod. It has no readable code, so it can't be converted.");
        }

        int total = original.Sprites.Count + original.GameObjects.Count + original.Rooms.Count;
        int missing = CountMissing(original.Sprites, mod.Sprites) + CountMissing(original.GameObjects, mod.GameObjects) + CountMissing(original.Rooms, mod.Rooms);
        if (missing * 10 > total)
        {
            throw new ConvertException("This is a game rebuilt from scratch, not a mod of the original, so it can't be converted.");
        }
    }

    private static int CountMissing<T>(IList<T> original, IList<T> mod) where T : UndertaleNamedResource
    {
        HashSet<string> names = mod.Where(asset => asset != null).Select(asset => asset.Name.Content).ToHashSet();
        return original.Count(asset => asset != null && !names.Contains(asset.Name.Content));
    }

    private byte[] Build(UndertaleData original, UndertaleData mod, UndertaleData port, PortApk apk, string folder)
    {
        ModCode.RepairMethodReferences(mod);
        var fonts = new FontMaps(port);
        var originalCode = Gml.Decompile(original);
        var modCode = Gml.Decompile(mod);
        var portCode = Gml.Decompile(port);
        ModCode.RemoveLiveEditor(modCode);
        foreach (string code in portCode.Keys.ToList())
        {
            portCode[code] = Gml.UnmarkEnums(portCode[code]);
        }

        var names = new AssetNames(original, mod, port);
        names.FindReferences(originalCode, portCode, MatchRoomCode(original, port));
        if (names.ReferenceCount < NamedReferences)
        {
            throw new ConvertException("This APK is too old for the converter. Use the latest version of the port.");
        }

        var enums = new EnumShift();
        enums.FindContexts(originalCode, names);
        enums.Compare(originalCode, modCode);
        names.LearnContexts(originalCode, enums);

        Dictionary<string, string> modRoomCode = MatchRoomCode(mod, original);
        Parallel.ForEach(modCode.Keys.ToList(), code =>
        {
            string originalName = code.StartsWith("gml_RoomCC_") ? modRoomCode.GetValueOrDefault(code) : code;
            if (modCode[code] != null)
            {
                bool known = originalName != null && originalCode.TryGetValue(originalName, out string before) && before != null;
                modCode[code] = Gml.UnmarkEnums(known ? names.NameModCode(originalName, originalCode[originalName], modCode[code]) : names.NameByContext(modCode[code]));
            }
        });
        foreach (var texts in new[] { originalCode, enums.ShiftedCode })
        {
            Parallel.ForEach(texts.Keys.ToList(), code => texts[code] = Gml.UnmarkEnums(names.NameOriginalCode(code, texts[code])));
        }

        var assets = new AssetCopier(original, mod, port);
        assets.AddObjects();
        var importer = new CodeImporter(original, mod, port, apk, enums, fonts, originalCode, modCode, portCode);
        importer.MatchEvents();
        assets.CopySprites();
        assets.CopyTilesets();
        assets.WriteTextures();
        assets.CopySounds(folder);
        assets.CopyShaders();
        assets.CopyObjectSettings();
        var rooms = new RoomCopier(original, mod, port, assets, originalCode, modCode);
        rooms.Copy();
        importer.Import(rooms.Code);

        if (importer.Conflicts.Any())
        {
            Warnings.Add("The mod and the port both change this code. The mod's version was used: " + string.Join(", ", importer.Conflicts));
        }
        if (importer.MissingFunctions.Any())
        {
            Warnings.Add("These functions don't exist on Android and were left empty: " + string.Join(", ", importer.MissingFunctions));
        }

        var output = new MemoryStream(apk.Game.Length);
        UndertaleIO.Write(output, port, message => { });
        return output.ToArray();
    }

    private static Dictionary<string, string> MatchRoomCode(UndertaleData from, UndertaleData to)
    {
        var targets = ListRoomCode(to);
        var result = new Dictionary<string, string>();
        foreach (var code in ListRoomCode(from))
        {
            if (targets.TryGetValue(code.Key, out Queue<string> names))
            {
                while (code.Value.Count > 0 && names.Count > 0)
                {
                    result[code.Value.Dequeue()] = names.Dequeue();
                }
            }
        }
        return result;
    }

    private static Dictionary<string, Queue<string>> ListRoomCode(UndertaleData data)
    {
        var result = new Dictionary<string, Queue<string>>();

        void Add(UndertaleRoom room, UndertaleRoom.GameObject instance, UndertaleCode code, string type)
        {
            if (code == null)
            {
                return;
            }
            string key = $"{room.Name.Content}/{instance.ObjectDefinition?.Name.Content}@{instance.X},{instance.Y}/{type}";
            if (!result.TryGetValue(key, out Queue<string> names))
            {
                names = new Queue<string>();
                result[key] = names;
            }
            names.Enqueue(code.Name.Content);
        }

        foreach (UndertaleRoom room in data.Rooms.Where(room => room != null))
        {
            foreach (var instance in room.GameObjects)
            {
                Add(room, instance, instance.CreationCode, "create");
                Add(room, instance, instance.PreCreateCode, "precreate");
            }
        }
        return result;
    }

    private void Save(string path, string name, byte[] before, byte[] after, string langFolder)
    {
        File.Delete(path);
        using var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
        string info = $"name={name}\nbase={Crc32(before):x8}\ncrc={Crc32(after):x8}\nsize={after.Length}\n";
        AddFile(zip, "mod.ini", Encoding.UTF8.GetBytes(info));
        AddFile(zip, "game.vcdiff", Vcdiff.Create(before, after));
        if (!Directory.Exists(langFolder))
        {
            return;
        }

        string originalLang = Path.Combine(Path.GetDirectoryName(originalPath), "lang");
        foreach (string file in Directory.GetFiles(langFolder, "*.txt"))
        {
            byte[] text = File.ReadAllBytes(file);
            string originalFile = Path.Combine(originalLang, Path.GetFileName(file));
            if (!File.Exists(originalFile) || !File.ReadAllBytes(originalFile).SequenceEqual(text))
            {
                AddFile(zip, "lang/" + Path.GetFileName(file), text);
            }
        }
    }

    private static void AddFile(ZipArchive zip, string name, byte[] data)
    {
        using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        stream.Write(data);
    }

    private static uint Crc32(byte[] data)
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint value = i;
            for (int bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            }
            table[i] = value;
        }

        uint crc = uint.MaxValue;
        foreach (byte value in data)
        {
            crc = table[(crc ^ value) & 255] ^ (crc >> 8);
        }
        return ~crc;
    }
}
