using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UndertaleModLib;
using UndertaleModLib.Models;

public class AssetNames
{
    private const int NotAnAsset = -1;
    private const int Unknown = -2;
    private const int ScriptKind = 7;

    private static readonly string[] SpriteContexts =
    {
        "bgsprite", "gate_sprite", "sprite_index", "mask_index", "sprite", "spr", "idlespr", "walkspr", "stunfallspr", "scaredspr",
        "ragespr", "grabbedspr", "recoveryspr", "turnspr", "flyingspr", "landspr", "fallspr", "spr_dead", "spr_throw", "spr_intro",
        "sprite_exists(0", "tdp_font_add(0", "font_add_sprite_ext(0", "font_add_sprite(0", "sprite_get_number(0",
        "draw_sprite(0", "draw_sprite_ext(0", "draw_sprite_stretched(0", "draw_sprite_part(0"
    };

    private static readonly string[] ObjectContexts =
    {
        "content", "objectID", "object_index", "instance_exists(0", "instance_destroy(0", "instance_number(0", "instance_create(2",
        "instance_create_layer(3", "instance_create_depth(3", "place_meeting(2", "instance_place(2", "instance_nearest(2", "collision_line(4"
    };

    private static readonly string[] RoomContexts =
    {
        "targetRoom", "targetRoom2", "room", "room_goto(0", "backtohubroom", "leveltorestart", "lastroom"
    };

    private readonly string[][] original;
    private readonly string[][] mod;
    private readonly HashSet<string> names;
    private readonly Dictionary<string, int> kinds = new Dictionary<string, int>();
    private readonly ConcurrentDictionary<string, Dictionary<(int Line, int Token), int>> references = new ConcurrentDictionary<string, Dictionary<(int Line, int Token), int>>();

    public int ReferenceCount => references.Sum(code => code.Value.Count(reference => reference.Value >= 0));

    public AssetNames(UndertaleData originalData, UndertaleData modData, UndertaleData portData)
    {
        original = ListNames(originalData);
        mod = ListNames(modData);
        names = original.Take(ScriptKind).Concat(ListNames(portData).Take(ScriptKind)).SelectMany(list => list).Where(name => name != "").ToHashSet();
        AddContexts(SpriteContexts, 0);
        AddContexts(ObjectContexts, 1);
        AddContexts(RoomContexts, 2);
    }

    public bool KnowsContext(string context)
    {
        return kinds.ContainsKey(context);
    }

    public void FindReferences(IDictionary<string, string> originalCode, IDictionary<string, string> portCode, Dictionary<string, string> roomCode)
    {
        Parallel.ForEach(originalCode, code =>
        {
            string portName = code.Key;
            if (code.Key.StartsWith("gml_RoomCC_"))
            {
                portName = roomCode.GetValueOrDefault(code.Key);
            }
            else if (!portCode.ContainsKey(code.Key))
            {
                portName = "gml_GlobalScript_" + code.Key;
            }

            if (code.Value != null && portName != null && portCode.TryGetValue(portName, out string portText) && portText != null)
            {
                references[code.Key] = CompareNumbers(code.Value.Split('\n'), portText.Split('\n'));
            }
        });
    }

    public void LearnContexts(IDictionary<string, string> originalCode, EnumShift enums)
    {
        var found = new ConcurrentDictionary<string, int[]>();
        Parallel.ForEach(references, code =>
        {
            string[] lines = originalCode[code.Key].Split('\n');
            foreach (var line in code.Value.GroupBy(reference => reference.Key.Line))
            {
                List<string> tokens = Gml.Tokenize(lines[line.Key]);
                foreach (var reference in line)
                {
                    int token = reference.Key.Token;
                    bool plain = reference.Value == NotAnAsset;
                    if (plain && (Gml.IsNegative(tokens, token) || int.Parse(tokens[token]) < 2))
                    {
                        continue;
                    }
                    string context = Gml.ContextOf(tokens, token);
                    if (context != "")
                    {
                        int[] totals = found.GetOrAdd(context, key => new int[original.Length + 1]);
                        Interlocked.Increment(ref totals[plain ? original.Length : reference.Value]);
                    }
                }
            }
        });

        foreach (var context in found)
        {
            int[] totals = context.Value;
            int kind = Array.IndexOf(totals, totals.Max());
            bool certain = totals[kind] >= 2 && totals[kind] * 10 >= totals.Sum() * 9;
            if (kind < original.Length && certain && !enums.HasContext(context.Key))
            {
                kinds.TryAdd(context.Key, kind);
            }
        }
    }

    public string NameModCode(string originalName, string originalCode, string modCode)
    {
        references.TryGetValue(originalName, out var known);
        string[] before = originalCode.Split('\n');
        string[] after = RemoveScriptPrefix(modCode).Split('\n');
        int[] matches = TextDiff.MatchLines(before, after);
        for (int line = 0; line < after.Length; line++)
        {
            if (!after[line].Any(char.IsDigit))
            {
                continue;
            }

            List<string> tokens = Gml.Tokenize(after[line]);
            List<string> previous = matches[line] >= 0 ? Gml.Tokenize(before[matches[line]]) : null;
            if (previous == null || previous.Count != tokens.Count)
            {
                after[line] = NameByContext(after[line]);
                continue;
            }

            for (int i = 0; i < tokens.Count; i++)
            {
                if (!int.TryParse(tokens[i], out int value))
                {
                    continue;
                }
                if ((value == 1 && previous[i] == "true") || (value == 0 && previous[i] == "false"))
                {
                    tokens[i] = previous[i];
                    continue;
                }

                int kind = Unknown;
                if (known != null && char.IsDigit(previous[i][0]) && known.TryGetValue((matches[line], i), out int knownKind))
                {
                    kind = knownKind;
                }
                if (kind == Unknown && !previous[i].StartsWith(Gml.EnumPrefix))
                {
                    kind = KindByContext(tokens, i, value);
                }
                if (kind >= 0)
                {
                    tokens[i] = ModName(kind, value) ?? tokens[i];
                }
            }
            after[line] = string.Concat(tokens);
        }
        return string.Join("\n", after);
    }

    public string NameByContext(string code)
    {
        List<string> tokens = Gml.Tokenize(RemoveScriptPrefix(code));
        for (int i = 0; i < tokens.Count; i++)
        {
            if (char.IsDigit(tokens[i][0]) && int.TryParse(tokens[i], out int value))
            {
                int kind = KindByContext(tokens, i, value);
                if (kind >= 0)
                {
                    tokens[i] = ModName(kind, value) ?? tokens[i];
                }
            }
        }
        return string.Concat(tokens);
    }

    public string NameOriginalCode(string name, string code)
    {
        if (code == null || !references.TryGetValue(name, out var known))
        {
            return code;
        }

        string[] lines = code.Split('\n');
        foreach (var line in known.Where(reference => reference.Value >= 0).GroupBy(reference => reference.Key.Line))
        {
            List<string> tokens = Gml.Tokenize(lines[line.Key]);
            foreach (var reference in line)
            {
                string[] list = original[reference.Value];
                if (int.TryParse(tokens[reference.Key.Token], out int value) && value < list.Length)
                {
                    tokens[reference.Key.Token] = list[value];
                }
            }
            lines[line.Key] = string.Concat(tokens);
        }
        return string.Join("\n", lines);
    }

    private static string RemoveScriptPrefix(string code)
    {
        return Regex.Replace(code, @"\bgml_Script_(\w+)", "$1");
    }

    private static string[][] ListNames(UndertaleData data)
    {
        return new[]
        {
            ListNames(data.Sprites),
            ListNames(data.GameObjects),
            ListNames(data.Rooms),
            ListNames(data.Sounds),
            ListNames(data.Backgrounds),
            ListNames(data.Fonts),
            ListNames(data.Shaders),
            ListNames(data.Scripts)
        };
    }

    private static string[] ListNames<T>(IList<T> assets) where T : UndertaleNamedResource
    {
        return assets.Select(asset => asset?.Name?.Content ?? "").ToArray();
    }

    private void AddContexts(string[] contexts, int kind)
    {
        foreach (string context in contexts)
        {
            kinds[context] = kind;
        }
    }

    private Dictionary<(int Line, int Token), int> CompareNumbers(string[] before, string[] after)
    {
        var result = new Dictionary<(int Line, int Token), int>();
        int x = 0;
        int y = 0;

        void CompareLine()
        {
            List<string> tokens = Gml.Tokenize(before[x]);
            List<string> portTokens = Gml.Tokenize(after[y]);
            for (int i = 0; i < tokens.Count && tokens.Count == portTokens.Count; i++)
            {
                if (int.TryParse(tokens[i], out int value))
                {
                    result[(x, i)] = char.IsDigit(portTokens[i][0]) ? NotAnAsset : KindOf(value, portTokens[i]);
                }
            }
            x++;
            y++;
        }

        foreach (Change change in TextDiff.Compare(before.Select(HideAssets).ToArray(), after.Select(HideAssets).ToArray()))
        {
            while (x < change.OldStart)
            {
                CompareLine();
            }
            x = change.OldEnd;
            y = change.NewEnd;
        }
        while (x < before.Length && y < after.Length)
        {
            CompareLine();
        }
        return result;
    }

    private string HideAssets(string line)
    {
        return string.Concat(Gml.Tokenize(line).Select(token => IsValue(token) ? "#" : token));
    }

    private bool IsValue(string token)
    {
        return char.IsDigit(token[0]) || token == "true" || token == "false" || token.StartsWith(Gml.EnumPrefix) || names.Contains(token);
    }

    private int KindOf(int index, string name)
    {
        for (int kind = 0; kind < ScriptKind; kind++)
        {
            if (index < original[kind].Length && original[kind][index] == name)
            {
                return kind;
            }
        }
        return NotAnAsset;
    }

    private int KindByContext(List<string> tokens, int index, int value)
    {
        if (value < 2 || Gml.IsNegative(tokens, index))
        {
            return NotAnAsset;
        }
        string context = Gml.ContextOf(tokens, index);
        if (context == "" || (value < 200 && IsVague(context)))
        {
            return NotAnAsset;
        }
        return kinds.TryGetValue(context, out int kind) ? kind : NotAnAsset;
    }

    private static bool IsVague(string context)
    {
        return context == "case" || context.Length < 3 || !(char.IsLetter(context[0]) || context[0] == '_');
    }

    private string ModName(int kind, int index)
    {
        if (index >= mod[kind].Length || mod[kind][index] == "")
        {
            return null;
        }
        string name = mod[kind][index];
        return name.StartsWith("gml_Script_") ? name.Substring("gml_Script_".Length) : name;
    }
}
