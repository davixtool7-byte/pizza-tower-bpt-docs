using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UndertaleModLib;
using UndertaleModLib.Decompiler;
using Underanalyzer.Decompiler;

public static class Gml
{
    public const string EnumPrefix = "E__";

    private static readonly Dictionary<string, string> RenamedVariables = new Dictionary<string, string>
    {
        { "player_id", "parry_player_id" },
        { @"global\.spr_gamepadbuttons", "global.gamepad_buttons_sprite" }
    };

    private static readonly Regex TokenPattern = new Regex(@"[""](?:[^""\\]|\\.)*[""]|[A-Za-z_]\w*|\d+(?:\.\d+)?|\s+|.", RegexOptions.Singleline);
    private static readonly Regex UnknownEnum = new Regex(@"UnknownEnum\.Value_(m?)(\d+)");
    private static readonly Regex MarkedEnum = new Regex(@"\bE__(m?)(\d+)\b");
    private static readonly Regex FunctionHeader = new Regex(@"^function (\w+)\(");

    public static List<string> Tokenize(string code)
    {
        return TokenPattern.Matches(code).Select(match => match.Value).ToList();
    }

    public static ConcurrentDictionary<string, string> Decompile(UndertaleData data)
    {
        var result = new ConcurrentDictionary<string, string>();
        var settings = new DecompileSettings();
        var globals = new GlobalDecompileContext(data);
        globals.PrepareForCompilation();

        Parallel.ForEach(data.Code.Where(code => code != null && code.ParentEntry == null), code =>
        {
            try
            {
                result[code.Name.Content] = MarkEnums(new DecompileContext(globals, code, settings).DecompileToString());
            }
            catch (Exception)
            {
                result[code.Name.Content] = null;
            }
        });
        return result;
    }

    public static string UnmarkEnums(string code)
    {
        return code == null ? null : MarkedEnum.Replace(code, match => (match.Groups[1].Value == "m" ? "-" : "") + match.Groups[2].Value);
    }

    public static bool IsNegative(List<string> tokens, int index)
    {
        int previous = PreviousToken(tokens, index);
        return previous >= 0 && tokens[previous] == "-";
    }

    public static string ContextOf(List<string> tokens, int index)
    {
        int depth = 0;
        int end = index;
        for (int i = index - 1; i >= 0 && index - i <= 400; i--)
        {
            string token = tokens[i];
            if (token == ")" || token == "]")
            {
                depth++;
            }
            else if (token == "(" || token == "[")
            {
                if (depth > 0)
                {
                    depth--;
                    continue;
                }
                int name = PreviousToken(tokens, i);
                if (name >= 0 && (char.IsLetter(tokens[name][0]) || tokens[name][0] == '_'))
                {
                    return tokens[name] + "(" + CountCommas(tokens, i + 1, end);
                }
                end = i;
            }
            else if (depth > 0)
            {
                continue;
            }
            else if (token == "=")
            {
                int name = i - 1;
                while (name >= 0 && (string.IsNullOrWhiteSpace(tokens[name]) || "=!<>+-*/|&".Contains(tokens[name])))
                {
                    name--;
                }
                if (name >= 0)
                {
                    return tokens[name];
                }
            }
            else if (token == ";" || token == "{" || token == "}")
            {
                return "";
            }
            else if (token == "case")
            {
                return token;
            }
        }
        return "";
    }

    public static Dictionary<string, string> Functions(string code)
    {
        var functions = new Dictionary<string, string>();
        string[] lines = code.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            Match header = FunctionHeader.Match(lines[i]);
            if (!header.Success)
            {
                continue;
            }

            int end = i;
            while (end < lines.Length - 1 && lines[end] != "}")
            {
                end++;
            }
            functions[header.Groups[1].Value] = string.Join("\n", lines[i..(end + 1)]);
            i = end;
        }
        return functions;
    }

    private static string MarkEnums(string code)
    {
        code = code.Replace("\r", "");
        foreach (var variable in RenamedVariables)
        {
            code = Regex.Replace(code, @"\b" + variable.Key + @"\b", variable.Value);
        }
        int declaration = code.LastIndexOf("\nenum UnknownEnum");
        if (declaration >= 0)
        {
            code = code.Substring(0, declaration).TrimEnd() + "\n";
        }
        return UnknownEnum.Replace(code, EnumPrefix + "$1$2");
    }

    private static int PreviousToken(List<string> tokens, int index)
    {
        do
        {
            index--;
        }
        while (index >= 0 && string.IsNullOrWhiteSpace(tokens[index]));
        return index;
    }

    private static int CountCommas(List<string> tokens, int start, int end)
    {
        int depth = 0;
        int commas = 0;
        for (int i = start; i < end; i++)
        {
            if (tokens[i] == "(" || tokens[i] == "[")
            {
                depth++;
            }
            else if (tokens[i] == ")" || tokens[i] == "]")
            {
                depth--;
            }
            else if (tokens[i] == "," && depth == 0)
            {
                commas++;
            }
        }
        return commas;
    }
}
