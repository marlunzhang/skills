using System.CommandLine;
using System.IO.Compression;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace MiniMaxAIDocx.Core.Commands;

public static class DiffCommand
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static Command Create()
    {
        var beforeOption = new Option<string>("--before") { Description = "Original DOCX", Required = true };
        var afterOption = new Option<string>("--after") { Description = "Modified DOCX", Required = true };
        var textOnlyOption = new Option<bool>("--text-only") { Description = "Show paragraph text changes only" };
        var jsonOption = new Option<bool>("--json") { Description = "Output as JSON" };

        var cmd = new Command("diff", "Compare two DOCX files")
        {
            beforeOption, afterOption, textOnlyOption, jsonOption
        };

        cmd.SetAction((parseResult) =>
        {
            var before = parseResult.GetValue(beforeOption)!;
            var after = parseResult.GetValue(afterOption)!;
            var textOnly = parseResult.GetValue(textOnlyOption);
            var asJson = parseResult.GetValue(jsonOption);

            if (!File.Exists(before)) { Console.Error.WriteLine($"File not found: {before}"); Environment.ExitCode = 1; return; }
            if (!File.Exists(after)) { Console.Error.WriteLine($"File not found: {after}"); Environment.ExitCode = 1; return; }

            List<string> beforeParas, afterParas;
            HashSet<string> beforeStyles, afterStyles;
            StructureInfo beforeStructure, afterStructure;
            try
            {
                EnsureValidDocx(before);
                EnsureValidDocx(after);
                beforeParas = ExtractParagraphs(before);
                afterParas = ExtractParagraphs(after);
                beforeStyles = ExtractStyleIds(before);
                afterStyles = ExtractStyleIds(after);
                beforeStructure = ExtractStructure(before);
                afterStructure = ExtractStructure(after);
            }
            catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Invalid DOCX: {ex.Message}");
                Environment.ExitCode = 1;
                return;
            }

            // Text diff
            var textChanges = new List<(int Paragraph, string Before, string After)>();
            int maxLen = Math.Max(beforeParas.Count, afterParas.Count);
            int changedParas = 0;
            for (int i = 0; i < maxLen; i++)
            {
                var bText = i < beforeParas.Count ? beforeParas[i] : null;
                var aText = i < afterParas.Count ? afterParas[i] : null;

                if (bText != aText)
                {
                    changedParas++;
                    textChanges.Add((i + 1, bText ?? "(absent)", aText ?? "(absent)"));
                }
            }
            var textChangeObjects = textChanges.Select(tc => new { paragraph = tc.Paragraph, before = tc.Before, after = tc.After }).ToList();

            // Style diff
            var addedStyles = afterStyles.Except(beforeStyles).ToList();
            var removedStyles = beforeStyles.Except(afterStyles).ToList();

            // Structure diff
            var structureChanges = new List<string>();
            if (beforeStructure.Sections != afterStructure.Sections)
                structureChanges.Add($"Sections: {beforeStructure.Sections} -> {afterStructure.Sections}");
            if (beforeStructure.Tables != afterStructure.Tables)
                structureChanges.Add($"Tables: {beforeStructure.Tables} -> {afterStructure.Tables}");
            if (beforeStructure.Images != afterStructure.Images)
                structureChanges.Add($"Images: {beforeStructure.Images} -> {afterStructure.Images}");

            if (textOnly)
            {
                var textResult = new
                {
                    textChanges = textChangeObjects,
                    summary = $"{changedParas} paragraphs changed"
                };

                if (asJson)
                {
                    Console.WriteLine(JsonSerializer.Serialize(textResult, new JsonSerializerOptions { WriteIndented = true }));
                }
                else
                {
                    Console.WriteLine(textResult.summary);
                    if (textChanges.Count > 0)
                    {
                        Console.WriteLine();
                        Console.WriteLine($"Text changes ({textChanges.Count}):");
                        foreach (var tc in textChanges.Take(20))
                            Console.WriteLine($"  P{tc.Paragraph}: \"{tc.Before}\" -> \"{tc.After}\"");
                        if (textChanges.Count > 20)
                            Console.WriteLine($"  ... and {textChanges.Count - 20} more");
                    }
                }
                return;
            }

            var result = new
            {
                textChanges = textChangeObjects,
                styleChanges = new { added = addedStyles, removed = removedStyles },
                structureChanges,
                summary = $"{changedParas} paragraphs changed, {addedStyles.Count + removedStyles.Count} styles modified, {structureChanges.Count} structural changes"
            };

            if (asJson)
            {
                Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            }
            else
            {
                Console.WriteLine(result.summary);
                Console.WriteLine();

                if (textChanges.Count > 0)
                {
                    Console.WriteLine($"Text changes ({textChanges.Count}):");
                    foreach (var tc in textChanges.Take(20))
                        Console.WriteLine($"  P{tc.Paragraph}: \"{tc.Before}\" -> \"{tc.After}\"");
                    if (textChanges.Count > 20)
                        Console.WriteLine($"  ... and {textChanges.Count - 20} more");
                }

                if (addedStyles.Count > 0)
                    Console.WriteLine($"Added styles: {string.Join(", ", addedStyles)}");
                if (removedStyles.Count > 0)
                    Console.WriteLine($"Removed styles: {string.Join(", ", removedStyles)}");

                foreach (var sc in structureChanges)
                    Console.WriteLine($"Structure: {sc}");
            }
        });

        return cmd;
    }

    private static void EnsureValidDocx(string docxPath)
    {
        using var zip = ZipFile.OpenRead(docxPath);
        if (zip.GetEntry("word/document.xml") == null)
            throw new InvalidDataException($"Missing word/document.xml in '{docxPath}'.");
    }

    private static List<string> ExtractParagraphs(string docxPath)
    {
        using var zip = ZipFile.OpenRead(docxPath);
        var entry = zip.GetEntry("word/document.xml");
        if (entry == null) return new();

        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        return doc.Descendants(W + "p")
            .Select(p => string.Concat(p.Descendants(W + "t").Where(t => t.Ancestors(W + "p").FirstOrDefault() == p).Select(t => t.Value)))
            .ToList();
    }

    private static HashSet<string> ExtractStyleIds(string docxPath)
    {
        using var zip = ZipFile.OpenRead(docxPath);
        var entry = FindStylesEntry(zip);
        if (entry == null) return new();

        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        return doc.Descendants(W + "style")
            .Select(s => (string?)s.Attribute(W + "styleId"))
            .Where(id => id != null)
            .ToHashSet()!;
    }

    private static ZipArchiveEntry? FindStylesEntry(ZipArchive zip)
    {
        var relsEntry = zip.GetEntry("word/_rels/document.xml.rels");
        if (relsEntry != null)
        {
            using var stream = relsEntry.Open();
            var relDoc = XDocument.Load(stream);
            foreach (var rel in relDoc.Descendants())
            {
                var type = (string?)rel.Attribute("Type");
                if (type == null || !type.EndsWith("/styles", StringComparison.OrdinalIgnoreCase)) continue;
                var target = (string?)rel.Attribute("Target");
                if (string.IsNullOrEmpty(target)) continue;
                var path = target.Replace('\\', '/').TrimStart('/');
                while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
                if (!path.StartsWith("word/", StringComparison.OrdinalIgnoreCase)) path = "word/" + path;
                var entry = zip.GetEntry(path);
                if (entry != null) return entry;
            }
        }
        return zip.GetEntry("word/styles.xml")
            ?? zip.Entries.FirstOrDefault(e =>
                e.FullName.StartsWith("word/styles", StringComparison.OrdinalIgnoreCase) &&
                e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                !e.FullName.Equals("word/stylesWithEffects.xml", StringComparison.OrdinalIgnoreCase));
    }

    private record StructureInfo(int Sections, int Tables, int Images);

    private static StructureInfo ExtractStructure(string docxPath)
    {
        using var zip = ZipFile.OpenRead(docxPath);
        var entry = zip.GetEntry("word/document.xml");
        if (entry == null) return new(0, 0, 0);

        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        return new(
            doc.Descendants(W + "sectPr").Count(),
            doc.Descendants(W + "tbl").Count(),
            doc.Descendants(W + "drawing").Count()
        );
    }
}
