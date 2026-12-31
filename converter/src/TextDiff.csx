using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

public struct Change
{
    public int OldStart;
    public int OldEnd;
    public int NewStart;
    public int NewEnd;
}

public static class TextDiff
{
    private static readonly Regex Value = new Regex(@"(?<![\w.])(?:true|false|(?:E__m?)?\d+)(?![\w.])");
    private static readonly Regex Identifier = new Regex(@"[A-Za-z_]\w*");
    private static readonly Regex StringLiteral = new Regex("\"[^\"\n]*\"");

    public static List<Change> Compare(string[] before, string[] after)
    {
        int prefix = 0;
        while (prefix < before.Length && prefix < after.Length && before[prefix] == after[prefix])
        {
            prefix++;
        }
        int suffix = 0;
        while (suffix < before.Length - prefix && suffix < after.Length - prefix && before[^(suffix + 1)] == after[^(suffix + 1)])
        {
            suffix++;
        }

        int rows = before.Length - prefix - suffix;
        int columns = after.Length - prefix - suffix;
        var common = new int[rows + 1, columns + 1];
        for (int i = rows - 1; i >= 0; i--)
        {
            for (int j = columns - 1; j >= 0; j--)
            {
                common[i, j] = before[prefix + i] == after[prefix + j]
                    ? common[i + 1, j + 1] + 1
                    : Math.Max(common[i + 1, j], common[i, j + 1]);
            }
        }

        bool Matches(int row, int column) => row < rows && column < columns && before[prefix + row] == after[prefix + column];

        var changes = new List<Change>();
        int x = 0;
        int y = 0;
        while (x < rows || y < columns)
        {
            if (Matches(x, y))
            {
                x++;
                y++;
                continue;
            }

            var change = new Change { OldStart = prefix + x, NewStart = prefix + y };
            while ((x < rows || y < columns) && !Matches(x, y))
            {
                if (y >= columns || (x < rows && common[x + 1, y] >= common[x, y + 1]))
                {
                    x++;
                }
                else
                {
                    y++;
                }
            }
            change.OldEnd = prefix + x;
            change.NewEnd = prefix + y;
            changes.Add(change);
        }
        return changes;
    }

    public static int[] MatchLines(string[] before, string[] after)
    {
        var matches = new int[after.Length];
        int x = 0;
        int y = 0;
        foreach (Change change in Compare(before.Select(HideValues).ToArray(), after.Select(HideValues).ToArray()))
        {
            while (x < change.OldStart)
            {
                matches[y++] = x++;
            }
            while (y < change.NewEnd)
            {
                matches[y++] = -1;
            }
            x = change.OldEnd;
        }
        while (y < after.Length)
        {
            matches[y++] = x++;
        }
        return matches;
    }

    public static string Merge(string original, string port, string mod, bool modFirst, out bool conflict)
    {
        conflict = false;
        string[] originalLines = original.Split('\n');
        string[] portLines = port.Split('\n');
        string[] modLines = mod.Split('\n');
        List<Change> portChanges = Compare(originalLines, portLines);
        List<Change> modChanges = Compare(originalLines, modLines);

        var result = new List<string>();
        int line = 0;
        int portNext = 0;
        int modNext = 0;
        while (portNext < portChanges.Count || modNext < modChanges.Count)
        {
            int start = Math.Min(StartOf(portChanges, portNext), StartOf(modChanges, modNext));
            int end = start;
            int portFirst = portNext;
            int modFirstChange = modNext;
            result.AddRange(originalLines[line..start]);
            while (Extend(portChanges, ref portNext, start, ref end) | Extend(modChanges, ref modNext, start, ref end))
            {
            }

            string[] fromOriginal = originalLines[start..end];
            string[] fromPort = Side(portChanges, portFirst, portNext, start, end, originalLines, portLines);
            string[] fromMod = Side(modChanges, modFirstChange, modNext, start, end, originalLines, modLines);
            line = end;

            if (portFirst == portNext)
            {
                result.AddRange(fromMod);
            }
            else if (modFirstChange == modNext || fromPort.SequenceEqual(fromMod))
            {
                result.AddRange(fromPort);
            }
            else if (fromOriginal.All(string.IsNullOrWhiteSpace))
            {
                result.AddRange(modFirst ? fromMod : fromPort);
                result.AddRange(modFirst ? fromPort : fromMod);
            }
            else if (HasNewNames(fromPort, original + "\n" + mod))
            {
                result.AddRange(fromPort);
            }
            else
            {
                conflict = true;
                result.AddRange(fromMod);
            }
        }
        result.AddRange(originalLines[line..]);
        return string.Join("\n", result);
    }

    private static string HideValues(string line)
    {
        return Value.Replace(line, "#");
    }

    private static int StartOf(List<Change> changes, int index)
    {
        return index < changes.Count ? changes[index].OldStart : int.MaxValue;
    }

    private static bool Extend(List<Change> changes, ref int next, int start, ref int end)
    {
        int at = StartOf(changes, next);
        if (at >= end && at != start)
        {
            return false;
        }
        end = Math.Max(end, changes[next].OldEnd);
        next++;
        return true;
    }

    private static string[] Side(List<Change> changes, int first, int next, int start, int end, string[] original, string[] changed)
    {
        if (first == next)
        {
            return original[start..end];
        }
        int from = changes[first].NewStart - (changes[first].OldStart - start);
        int to = changes[next - 1].NewEnd + (end - changes[next - 1].OldEnd);
        return changed[from..to];
    }

    private static bool HasNewNames(string[] lines, string knownCode)
    {
        HashSet<string> known = Identifier.Matches(knownCode).Select(match => match.Value).ToHashSet();
        known.Add("self");
        string code = StringLiteral.Replace(string.Join("\n", lines), "");
        return Identifier.Matches(code).Any(match => !known.Contains(match.Value));
    }
}
