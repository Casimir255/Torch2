using System.Text.Json;
using System.Xml;

namespace IgniteWebUI.Services.Files
{
    /// <summary>A mistake in a file that keeps programs from reading it.</summary>
    public sealed record TextMistake(int Line, string Message);

    /// <summary>Checks the files whose kind has fixed rules, before they are saved.</summary>
    public static class TextCheck
    {
        /// <summary>Returns the first mistake, or null when there is none or the kind isn't known.</summary>
        public static TextMistake? Find(string fileName, string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null; // An empty file may be on purpose.

            var type = Path.GetExtension(fileName).ToLowerInvariant();
            if (type is ".xml" or ".sbc" or ".sbx" or ".sbl" || text.AsSpan().TrimStart().StartsWith("<"))
                return FindInXml(text);
            return type == ".json" ? FindInJson(text) : null;
        }

        private static TextMistake? FindInXml(string text)
        {
            try
            {
                // Read from text, because many mods write an encoding at the top that isn't the file's real one.
                using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
                while (reader.Read())
                {
                }

                return null;
            }
            catch (XmlException ex)
            {
                return new TextMistake(Math.Max(1, ex.LineNumber), WithoutPosition(ex.Message, " Line "));
            }
        }

        private static TextMistake? FindInJson(string text)
        {
            try
            {
                using var _ = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                return null;
            }
            catch (JsonException ex)
            {
                return new TextMistake((int)(ex.LineNumber ?? 0) + 1, WithoutPosition(ex.Message, " LineNumber:"));
            }
        }

        private static string WithoutPosition(string message, string position) =>
            message.LastIndexOf(position, StringComparison.Ordinal) is var end and > 0 ? message[..end] : message;
    }
}
