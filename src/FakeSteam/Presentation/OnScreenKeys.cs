using FakeSteam.Windows;

namespace FakeSteam.Presentation;

internal static class OnScreenKeys
{
    internal const int Columns = 10;
    internal static readonly string[] Qwerty = "1234567890qwertyuiopasdfghjkl\0zxcvbnm\0\0\0"
        .Select(key => key == '\0' ? "" : key.ToString()).ToArray();

    internal static int Move(IReadOnlyList<string> keys, int index, PadAction action)
    {
        var column = index % Columns;
        if (action is PadAction.Previous or PadAction.Next)
        {
            var next = index + (action == PadAction.Next ? 1 : -1);
            return next >= 0 && next < keys.Count && next / Columns == index / Columns && keys[next].Length > 0
                ? next : index;
        }
        if (action is not (PadAction.Up or PadAction.Down)) return index;
        var row = (index / Columns + (action == PadAction.Down ? 1 : -1)) * Columns;
        if (row < 0 || row >= keys.Count) return index;
        var candidate = Math.Min(row + column, keys.Count - 1);
        while (candidate > row && keys[candidate].Length == 0) candidate--;
        return candidate;
    }
}
