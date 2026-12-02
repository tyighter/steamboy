using System.Globalization;
using System.Text;
namespace FakeSteam.Presentation;
internal static class LibrarySearch
{
    internal static string Key(string value)=>new(value.Normalize(NormalizationForm.FormD).Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark&&char.IsLetterOrDigit(c)).Select(char.ToUpperInvariant).ToArray());
    internal static bool Matches(string value,string query){var key=Key(value);return query.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(word=>key.Contains(Key(word),StringComparison.Ordinal));}
}
