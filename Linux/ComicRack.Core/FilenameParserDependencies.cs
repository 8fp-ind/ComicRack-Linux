using System.Globalization;

// Minimal native adapters for the original ComicNameInfo parser.
// These are not the full upstream EngineConfiguration or text extensions.
namespace cYo.Projects.ComicRack.Engine
{
    internal sealed class EngineConfiguration
    {
        public static EngineConfiguration Default { get; } = new();
        public string OfValues { get; } = "of,von,de";
        public bool LegacyFilenameParser { get; } = false;
    }
}
namespace cYo.Common.Text
{
    internal static class ParserTextExtensions
    {
        public static IEnumerable<string> TrimStrings(this IEnumerable<string> values) =>
            values.Select(value => value.Trim());
        public static string ToListString(this IEnumerable<string> values, string separator) =>
            string.Join(separator, values);
        public static string CutOff(this string value, params char[] separators)
        {
            var index = value.IndexOfAny(separators);
            return index < 0 ? value : value[..index];
        }
        public static bool IsNumber(this string value) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        public static bool TryParse(this string value, out float result, bool invariant) =>
            float.TryParse(value, NumberStyles.Float,
                invariant ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture, out result);
    }
}
