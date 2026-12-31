using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UndertaleModLib;
using UndertaleModLib.Models;

public static class ModCode
{
    private const int CodeAddressSize = 4;

    private static readonly Regex LiveEditor = new Regex(@"GMLive|^gml_Object_obj_gmlive_");
    private static readonly Regex FunctionHeader = new Regex(@"(?m)^function (\w+)\(");

    public static void RepairMethodReferences(UndertaleData mod)
    {
        foreach (UndertaleCode code in mod.Code.Where(code => code != null && code.ParentEntry == null && code.ChildEntries.Count > 0))
        {
            uint address = 0;
            var instructions = code.Instructions;
            for (int i = 0; i < instructions.Count; i++)
            {
                if (IsBrokenMethod(instructions, i))
                {
                    UndertaleCode child = code.ChildEntries
                        .Where(entry => entry.Offset / CodeAddressSize < address)
                        .OrderByDescending(entry => entry.Offset)
                        .FirstOrDefault();
                    if (child != null)
                    {
                        instructions[i].ValueFunction = FindOrAddFunction(mod, child.Name.Content);
                    }
                }
                address += instructions[i].CalculateInstructionSize();
            }
        }
    }

    public static void RemoveLiveEditor(ConcurrentDictionary<string, string> code)
    {
        foreach (string name in code.Keys.Where(name => LiveEditor.IsMatch(name)).ToList())
        {
            if (code[name] == null)
            {
                continue;
            }

            IEnumerable<string> functions = FunctionHeader.Matches(code[name])
                .Select(match => match.Groups[1].Value)
                .Distinct()
                .Select(function => "function " + function + "()\n{\n    return false;\n}\n");
            string text = name.StartsWith("gml_Object_") ? "" : string.Join("\n", functions);
            code[name] = text == "" ? "exit;\n" : text;
        }
    }

    private static bool IsBrokenMethod(IList<UndertaleInstruction> instructions, int index)
    {
        UndertaleInstruction push = instructions[index];
        return push.Kind == UndertaleInstruction.Opcode.Push
            && push.Type1 == UndertaleInstruction.DataType.Int32
            && push.ValueFunction == null
            && index + 4 < instructions.Count
            && instructions[index + 1].Kind == UndertaleInstruction.Opcode.Conv
            && instructions[index + 4].Kind == UndertaleInstruction.Opcode.Call
            && instructions[index + 4].ValueFunction?.Name.Content == "method";
    }

    private static UndertaleFunction FindOrAddFunction(UndertaleData mod, string name)
    {
        UndertaleFunction function = mod.Functions.ByName(name);
        if (function == null)
        {
            function = new UndertaleFunction { Name = mod.Strings.MakeString(name) };
            mod.Functions.Add(function);
        }
        return function;
    }
}
