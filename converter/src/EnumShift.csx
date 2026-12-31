using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

public class EnumShift
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<int, ConcurrentDictionary<int, int>>> contexts = new ConcurrentDictionary<string, ConcurrentDictionary<int, ConcurrentDictionary<int, int>>>();
    private readonly ConcurrentDictionary<string, string> shiftedCode = new ConcurrentDictionary<string, string>();
    private int moved;

    public bool Moved => moved > 0;

    public ConcurrentDictionary<string, string> ShiftedCode => shiftedCode;

    public bool HasContext(string context)
    {
        return contexts.ContainsKey(context);
    }

    public void FindContexts(IDictionary<string, string> originalCode, AssetNames assets)
    {
        Parallel.ForEach(originalCode.Values.Where(HasEnum), code =>
        {
            foreach (string line in code.Split('\n').Where(HasEnum))
            {
                List<string> tokens = Gml.Tokenize(line);
                for (int i = 0; i < tokens.Count; i++)
                {
                    if (!tokens[i].StartsWith(Gml.EnumPrefix))
                    {
                        continue;
                    }
                    string context = Gml.ContextOf(tokens, i);
                    if (context.Length > 1 && context != "case" && !assets.KnowsContext(context))
                    {
                        contexts.TryAdd(context, new ConcurrentDictionary<int, ConcurrentDictionary<int, int>>());
                    }
                }
            }
        });
    }

    public void Compare(IDictionary<string, string> originalCode, IDictionary<string, string> modCode)
    {
        Parallel.ForEach(modCode, code =>
        {
            if (code.Value == null || !originalCode.TryGetValue(code.Key, out string original) || !HasEnum(original))
            {
                return;
            }
            string shifted = Align(original, code.Value);
            if (original != code.Value)
            {
                shiftedCode[code.Key] = shifted;
            }
        });
    }

    public string Apply(string portCode, string originalCode, string shifted)
    {
        string[] lines = portCode.Split('\n');
        string[] originalLines = originalCode?.Split('\n');
        string[] shiftedLines = shifted?.Split('\n');
        int[] matches = originalLines == null ? null : TextDiff.MatchLines(originalLines, lines);
        for (int line = 0; line < lines.Length; line++)
        {
            List<string> tokens = Gml.Tokenize(lines[line]);
            List<string> before = null;
            List<string> after = null;
            if (matches != null && matches[line] >= 0)
            {
                before = Gml.Tokenize(originalLines[matches[line]]);
                after = Gml.Tokenize(shiftedLines[matches[line]]);
                if (before.Count != tokens.Count || after.Count != tokens.Count)
                {
                    before = null;
                }
            }

            for (int i = 0; i < tokens.Count; i++)
            {
                if (int.TryParse(tokens[i], out int value))
                {
                    tokens[i] = before != null && before[i] == tokens[i] ? after[i] : Shift(Gml.ContextOf(tokens, i), value).ToString();
                }
            }
            lines[line] = string.Concat(tokens);
        }
        return string.Join("\n", lines);
    }

    private static bool HasEnum(string code)
    {
        return code != null && code.Contains(Gml.EnumPrefix);
    }

    private static int EnumValue(string token)
    {
        return token.StartsWith(Gml.EnumPrefix) && int.TryParse(token.Substring(Gml.EnumPrefix.Length), out int value) ? value : -1;
    }

    private string Align(string original, string mod)
    {
        string[] before = original.Split('\n');
        string[] after = mod.Split('\n');
        int[] matches = TextDiff.MatchLines(before, after);
        for (int line = 0; line < after.Length; line++)
        {
            if (matches[line] < 0 || !HasEnum(before[matches[line]]))
            {
                continue;
            }
            List<string> tokens = Gml.Tokenize(before[matches[line]]);
            List<string> modTokens = Gml.Tokenize(after[line]);
            if (tokens.Count != modTokens.Count)
            {
                continue;
            }

            for (int i = 0; i < tokens.Count; i++)
            {
                int value = EnumValue(tokens[i]);
                int modValue = EnumValue(modTokens[i]);
                if (value < 0 || (modValue < 0 && (!int.TryParse(modTokens[i], out modValue) || modValue < 0)))
                {
                    continue;
                }
                if (contexts.TryGetValue(Gml.ContextOf(tokens, i), out var seen))
                {
                    seen.GetOrAdd(value, key => new ConcurrentDictionary<int, int>()).AddOrUpdate(modValue, 1, (key, count) => count + 1);
                }
                if (value != modValue)
                {
                    tokens[i] = Gml.EnumPrefix + modValue;
                    Interlocked.Increment(ref moved);
                }
            }
            before[matches[line]] = string.Concat(tokens);
        }
        return string.Join("\n", before);
    }

    private int Shift(string context, int value)
    {
        if (context.Length < 3 || context.Contains('(') || !contexts.TryGetValue(context, out var seen) || seen.IsEmpty)
        {
            return value;
        }

        int MostSeen(int key) => seen[key].OrderByDescending(pair => pair.Value).First().Key;

        if (seen.ContainsKey(value))
        {
            return MostSeen(value);
        }
        int below = seen.Keys.Where(key => key < value).DefaultIfEmpty(-1).Max();
        int above = seen.Keys.Where(key => key > value).DefaultIfEmpty(-1).Min();
        if (below < 0 || above < 0)
        {
            return value;
        }
        int shift = MostSeen(below) - below;
        return MostSeen(above) - above == shift ? value + shift : value;
    }
}
