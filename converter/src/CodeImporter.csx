using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UndertaleModLib;
using UndertaleModLib.Compiler;
using UndertaleModLib.Models;

public class CodeImporter
{
    private const int MaxRounds = 6;
    private const int UseModOnly = 2;
    private const string LoadingScreen = "obj_textureloading";
    private const string GlobalScript = "gml_GlobalScript_";

    private static readonly string[] PortOnly = { "gameframe", "steam_", LoadingScreen, "scr_fmod_native" };
    private static readonly Regex GlobalVariable = new Regex(@"^global\.\w+ = .*;$");
    private static readonly Regex RoomChange = new Regex(@"room_goto\((\w+)\)");

    private readonly UndertaleData original;
    private readonly UndertaleData mod;
    private readonly UndertaleData port;
    private readonly PortApk apk;
    private readonly EnumShift enums;
    private readonly FontMaps fonts;
    private readonly ConcurrentDictionary<string, string> originalCode;
    private readonly ConcurrentDictionary<string, string> modCode;
    private readonly ConcurrentDictionary<string, string> portCode;
    private readonly Dictionary<string, string> portNames = new Dictionary<string, string>();
    private readonly Dictionary<string, (UndertaleGameObject Object, EventType Type, uint Subtype)> newEvents = new Dictionary<string, (UndertaleGameObject Object, EventType Type, uint Subtype)>();
    private readonly Dictionary<string, int> attempts = new Dictionary<string, int>();
    private readonly SortedSet<string> missingFunctions = new SortedSet<string>();
    private readonly SortedSet<string> conflicts = new SortedSet<string>();
    private readonly HashSet<string> firstFunctions;

    public IEnumerable<string> Conflicts => conflicts;

    public IEnumerable<string> MissingFunctions => missingFunctions.Where(name => !name.StartsWith("gameframe_"));

    public CodeImporter(UndertaleData original, UndertaleData mod, UndertaleData port, PortApk apk, EnumShift enums, FontMaps fonts,
        ConcurrentDictionary<string, string> originalCode, ConcurrentDictionary<string, string> modCode, ConcurrentDictionary<string, string> portCode)
    {
        this.original = original;
        this.mod = mod;
        this.port = port;
        this.apk = apk;
        this.enums = enums;
        this.fonts = fonts;
        this.originalCode = originalCode;
        this.modCode = modCode;
        this.portCode = portCode;
        firstFunctions = port.Functions.Select(function => function.Name.Content).ToHashSet();
    }

    public void MatchEvents()
    {
        foreach (UndertaleGameObject source in mod.GameObjects.Where(source => source != null))
        {
            UndertaleGameObject target = port.GameObjects.ByName(source.Name.Content);
            var modEvents = ListEvents(source, mod);
            var portEvents = ListEvents(target, port);
            var originalEvents = ListEvents(original.GameObjects.ByName(source.Name.Content), original);

            foreach (var item in modEvents)
            {
                string name = item.Value.Name.Content;
                if (portEvents.TryGetValue(item.Key, out UndertaleCode code))
                {
                    portNames[name] = code.Name.Content;
                }
                else if (!originalEvents.ContainsKey(item.Key))
                {
                    newEvents[name] = (target, item.Key.Type, item.Key.Subtype);
                }
            }
            foreach (var key in originalEvents.Keys.Where(key => !modEvents.ContainsKey(key) && portEvents.ContainsKey(key)))
            {
                var events = target.Events[(int)key.Type];
                events.Remove(events.First(item => item.EventSubtype == key.Subtype));
            }
        }
    }

    public void Import(List<(UndertaleCode Entry, string Text)> roomCode)
    {
        List<string> changed = modCode
            .Where(code => !code.Key.StartsWith("gml_RoomCC_") && !code.Key.StartsWith("gml_Room_"))
            .Where(code => !originalCode.TryGetValue(code.Key, out string before) || before != code.Value)
            .Where(code => code.Value != null)
            .Select(code => code.Key)
            .OrderBy(name => name)
            .ToList();
        Dictionary<string, string> shiftedPortCode = enums.Moved ? ShiftPortCode(changed) : new Dictionary<string, string>();
        CopyNewGlobals();
        FindMissingFunctions();

        for (int round = 1; ; round++)
        {
            conflicts.Clear();
            var group = new CodeImportGroup(port);
            foreach (var code in shiftedPortCode)
            {
                group.QueueReplace(code.Key, code.Value);
            }
            foreach (string name in changed)
            {
                Queue(group, name);
            }
            foreach (var code in roomCode)
            {
                group.QueueReplace(code.Entry, code.Text);
            }
            if (missingFunctions.Count > 0)
            {
                group.QueueReplace(GlobalScript + "mod_stubs", string.Join("\n", missingFunctions.Select(name => "function " + name + "()\n{\n    return 0;\n}\n")));
            }

            CompileResult result = group.Import(false);
            if (result.Successful && !RemoveUnknownFunctions())
            {
                return;
            }
            if (!result.Successful && (!RetryFailed(result) || round >= MaxRounds))
            {
                throw new ConvertException("The mod's code could not be compiled:\n" + result.PrintAllErrors(true));
            }
        }
    }

    private Dictionary<(EventType Type, uint Subtype), UndertaleCode> ListEvents(UndertaleGameObject source, UndertaleData data)
    {
        var result = new Dictionary<(EventType Type, uint Subtype), UndertaleCode>();
        for (int type = 0; source != null && type < source.Events.Count; type++)
        {
            foreach (var item in source.Events[type])
            {
                UndertaleCode code = item.Actions.FirstOrDefault()?.CodeId;
                uint subtype = item.EventSubtype;
                if (code == null)
                {
                    continue;
                }
                if ((EventType)type == EventType.Collision)
                {
                    string name = subtype < data.GameObjects.Count ? data.GameObjects[(int)subtype]?.Name.Content : null;
                    UndertaleGameObject other = name == null ? null : port.GameObjects.ByName(name);
                    if (other == null)
                    {
                        continue;
                    }
                    subtype = (uint)port.GameObjects.IndexOf(other);
                }
                result[((EventType)type, subtype)] = code;
            }
        }
        return result;
    }

    private string PortName(string name)
    {
        if (portNames.TryGetValue(name, out string mapped))
        {
            return mapped;
        }
        if (portCode.ContainsKey(name))
        {
            return name;
        }
        return portCode.ContainsKey(GlobalScript + name) ? GlobalScript + name : null;
    }

    private static bool IsPortOnly(string name)
    {
        return name.StartsWith("gml_Script_") || PortOnly.Any(name.Contains);
    }

    private void Queue(CodeImportGroup group, string name)
    {
        string target = PortName(name);
        string text = modCode[name];
        if (target != null && originalCode.TryGetValue(name, out string before) && before != null)
        {
            if (!IsPortOnly(name))
            {
                group.QueueReplace(target, MergeWithPort(name, target, before));
            }
            else if (name.Contains(LoadingScreen))
            {
                QueueLoadingScreen(group, name, target, before);
            }
        }
        else if (newEvents.TryGetValue(name, out var item))
        {
            UndertaleCode code = port.Code.ByName(name) ?? UndertaleCode.CreateEmptyEntry(port, name);
            CodeImportGroup.LinkEvent(item.Object, code, item.Type, item.Subtype, action => action());
            group.QueueReplace(code, text);
        }
        else if (name.StartsWith(GlobalScript))
        {
            group.QueueReplace(name, text);
        }
        else
        {
            QueueLegacyScript(group, name, text);
        }
    }

    private string MergeWithPort(string name, string target, string before)
    {
        string text = modCode[name];
        string portText = portCode[target];
        if (portText == before || portText == null)
        {
            return KeepPortFunctions(target, portText, text);
        }

        if (enums.ShiftedCode.TryGetValue(name, out string shifted))
        {
            portText = enums.Apply(portText, before, shifted);
            before = shifted;
        }
        int attempt = attempts.GetValueOrDefault(target);
        if (attempt < UseModOnly)
        {
            text = TextDiff.Merge(before, portText, text, attempt > 0, out bool conflict);
            if (conflict)
            {
                conflicts.Add(name);
            }
        }
        return KeepPortFunctions(target, portText, fonts.Fix(portText, text));
    }

    private static string KeepPortFunctions(string target, string portText, string text)
    {
        if (portText == null || !target.StartsWith(GlobalScript))
        {
            return text;
        }
        var functions = Gml.Functions(text);
        foreach (var function in Gml.Functions(portText).Where(function => !functions.ContainsKey(function.Key)))
        {
            text = text.TrimEnd() + "\n\n" + function.Value + "\n";
        }
        return text;
    }

    private void QueueLoadingScreen(CodeImportGroup group, string name, string target, string before)
    {
        string text = portCode[target];
        string firstRoom = RoomChange.Match(before).Groups[1].Value;
        List<string> modRooms = RoomChange.Matches(modCode[name]).Select(match => match.Groups[1].Value).ToList();
        string newRoom = modRooms.FirstOrDefault(room => room != firstRoom && !char.IsDigit(room[0]));
        if (firstRoom != "" && newRoom != null && !modRooms.Contains(firstRoom))
        {
            text = text.Replace("room_goto(" + firstRoom + ")", "room_goto(" + newRoom + ")");
        }
        if (text != portCode[target] || name.EndsWith("_Create_0"))
        {
            group.QueueReplace(target, text);
        }
    }

    private void QueueLegacyScript(CodeImportGroup group, string name, string text)
    {
        UndertaleCode code = mod.Code.ByName(name);
        UndertaleScript script = mod.Scripts.FirstOrDefault(item => item?.Code == code);
        if (code == null || (script == null && code.ChildEntries.Count == 0))
        {
            return;
        }

        string scriptName = script?.Name.Content ?? name;
        if (code.ChildEntries.Count == 0)
        {
            text = "function " + scriptName + "()\n{\n" + text + "\n}\n";
        }
        else if (!mod.GlobalInitScripts.Any(item => item?.Code == code))
        {
            var functions = Gml.Functions(text);
            text = functions.Count == 0 ? text : string.Join("\n\n", functions.Values) + "\n";
        }
        group.QueueReplace(GlobalScript + scriptName, text);
    }

    private void CopyNewGlobals()
    {
        string name = "gml_Object_" + LoadingScreen + "_Create_0";
        string target = PortName(name);
        if (target == null || !modCode.TryGetValue(name, out string text) || text == null || !originalCode.TryGetValue(name, out string before) || before == null)
        {
            return;
        }
        HashSet<string> known = before.Split('\n').ToHashSet();
        List<string> added = text.Split('\n').Where(line => GlobalVariable.IsMatch(line) && !known.Contains(line)).ToList();
        if (added.Count > 0)
        {
            portCode[target] = string.Join("\n", added) + "\n" + portCode[target];
        }
    }

    private Dictionary<string, string> ShiftPortCode(List<string> changed)
    {
        var result = new Dictionary<string, string>();
        HashSet<string> replaced = changed.Select(PortName).Concat(portNames.Values).ToHashSet();
        foreach (var code in portCode)
        {
            bool fromGame = originalCode.ContainsKey(code.Key) || (code.Key.StartsWith(GlobalScript + "gml_") && originalCode.ContainsKey(code.Key.Substring(GlobalScript.Length)));
            if (code.Value == null || fromGame || replaced.Contains(code.Key) || code.Key.StartsWith("gml_Room"))
            {
                continue;
            }
            string shifted = enums.Apply(code.Value, null, null);
            if (shifted != code.Value)
            {
                result[code.Key] = shifted;
            }
        }
        return result;
    }

    private void FindMissingFunctions()
    {
        port.BuiltinList ??= new BuiltinList(port);
        var functions = port.BuiltinList.Functions;
        HashSet<string> scripts = port.Scripts.Select(script => ShortName(script.Name.Content)).ToHashSet();
        foreach (string name in functions.Keys.Where(name => scripts.Contains(name) || (!name.StartsWith("@@") && !apk.HasFunction(name))).ToList())
        {
            functions.Remove(name);
        }

        HashSet<string> modScripts = mod.Scripts.Where(script => script != null).Select(script => ShortName(script.Name.Content)).ToHashSet();
        scripts.UnionWith(port.Extensions.SelectMany(extension => extension.Files).SelectMany(file => file.Functions).Select(function => function.Name.Content));
        foreach (string name in mod.Functions.Select(function => function.Name.Content))
        {
            bool available = scripts.Contains(name) || modScripts.Contains(name) || apk.Symbols.Contains(name)
                || (apk.SymbolEndings.Contains(name) && functions.ContainsKey(name));
            if (!available && !name.StartsWith("@@") && !name.StartsWith("gml_"))
            {
                missingFunctions.Add(name);
                functions.Remove(name);
            }
        }
    }

    private bool RemoveUnknownFunctions()
    {
        HashSet<string> extensionFunctions = mod.Extensions.SelectMany(extension => extension.Files).SelectMany(file => file.Functions).Select(function => function.Name.Content).ToHashSet();
        List<string> unknown = port.Functions
            .Select(function => function.Name.Content)
            .Where(name => !firstFunctions.Contains(name) && !name.StartsWith("gml_Script_"))
            .Where(name => extensionFunctions.Contains(name) || name.StartsWith("steam_") || !port.BuiltinList.Functions.ContainsKey(name))
            .ToList();
        foreach (string name in unknown)
        {
            missingFunctions.Add(name);
            port.BuiltinList.Functions.Remove(name);
            port.Functions.Remove(port.Functions.ByName(name));
        }
        return unknown.Count > 0;
    }

    private bool RetryFailed(CompileResult result)
    {
        bool retry = false;
        foreach (string name in result.Errors.Select(error => error.Code?.Name.Content).Where(name => name != null && portCode.ContainsKey(name)).Distinct())
        {
            attempts[name] = attempts.GetValueOrDefault(name) + 1;
            retry |= attempts[name] <= UseModOnly;
        }
        return retry;
    }

    private static string ShortName(string name)
    {
        return name.StartsWith("gml_Script_") ? name.Substring("gml_Script_".Length) : name;
    }
}
