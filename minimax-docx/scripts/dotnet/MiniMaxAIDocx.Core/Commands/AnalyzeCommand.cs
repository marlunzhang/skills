using System.CommandLine;
using System.IO.Compression;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace MiniMaxAIDocx.Core.Commands;

public static class AnalyzeCommand
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace WP = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    public static Command Create()
    {
        var inputOption = new Option<string>("--input") { Description = "DOCX file to analyze", Required = true };
        var stylesOnlyOption = new Option<bool>("--styles-only") { Description = "List all styles (built-in and custom) with id, type, name, and basedOn" };
        var jsonOption = new Option<bool>("--json") { Description = "Output as JSON" };

        var cmd = new Command("analyze", "Analyze document structure and styles")
        {
            inputOption, stylesOnlyOption, jsonOption
        };

        cmd.SetAction((parseResult) =>
        {
            var input = parseResult.GetValue(inputOption)!;
            var stylesOnly = parseResult.GetValue(stylesOnlyOption);
            var asJson = parseResult.GetValue(jsonOption);

            if (!File.Exists(input))
            {
                Console.Error.WriteLine($"File not found: {input}");
                Environment.ExitCode = 1;
                return;
            }

            try
            {
                using var zip = ZipFile.OpenRead(input);
                var docEntry = zip.GetEntry("word/document.xml");
                if (docEntry == null)
                {
                    Console.Error.WriteLine("Not a valid DOCX");
                    Environment.ExitCode = 1;
                    return;
                }

                XDocument doc;
                using (var stream = docEntry.Open())
                    doc = XDocument.Load(stream);

                var body = doc.Root?.Element(W + "body");
                if (body == null)
                {
                    Console.Error.WriteLine("Not a valid DOCX: missing w:body");
                    Environment.ExitCode = 1;
                    return;
                }

            // Sections
            var sections = body.Descendants(W + "sectPr").ToList();
            var sectionBreaks = sections.Select(s => (string?)s.Element(W + "type")?.Attribute(W + "val") ?? "nextPage").ToList();

            // Styles (resolve styles part via document.xml.rels when available)
            var allStyles = new List<object>();
            var styleNames = new List<string>();
            var styleLines = new List<string>();
            var headingStyleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stylesEntry = FindStylesEntry(zip);
            if (stylesEntry != null)
            {
                using var stream = stylesEntry.Open();
                var stylesDoc = XDocument.Load(stream);
                foreach (var s in stylesDoc.Descendants(W + "style"))
                {
                    var id = (string?)s.Attribute(W + "styleId") ?? "";
                    if (id == "") continue;
                    var type = (string?)s.Attribute(W + "type") ?? "";
                    var name = (string?)s.Element(W + "name")?.Attribute(W + "val") ?? "";
                    var basedOn = (string?)s.Element(W + "basedOn")?.Attribute(W + "val") ?? "";
                    var isDefault = IsOnOffTrue((string?)s.Attribute(W + "default"));
                    var isCustom = IsOnOffTrue((string?)s.Attribute(W + "customStyle"));
                    if (type == "paragraph" && IsHeadingStyle(id, name))
                        headingStyleIds.Add(id);
                    if (isCustom) styleNames.Add(id);
                    allStyles.Add(new { id, type, name, basedOn, isDefault, isCustom });
                    var meta = new List<string>();
                    if (type != "") meta.Add(type);
                    if (isDefault) meta.Add("default");
                    if (basedOn != "") meta.Add($"basedOn: {basedOn}");
                    if (name != "") meta.Add($"name: \"{name}\"");
                    if (isCustom) meta.Add("custom");
                    styleLines.Add($"  {id}  ({string.Join(", ", meta)})");
                }
            }

            // Headings (supports both HeadingN and localized numeric styleIds via w:name="heading N")
            var headings = new List<(string Style, string Text)>();
            foreach (var p in body.Descendants(W + "p"))
            {
                var style = (string?)p.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val");
                if (style != null && (headingStyleIds.Contains(style) || IsHeadingStyle(style, null)))
                {
                    var text = ExtractOwnParagraphText(p);
                    headings.Add((style, text));
                }
            }

            // Tables
            var tables = body.Descendants(W + "tbl").Select(tbl => new
            {
                rows = tbl.Elements(W + "tr").Count(),
                cols = tbl.Elements(W + "tr").FirstOrDefault()?.Elements(W + "tc").Count() ?? 0
            }).ToList();

            // Images
            var images = body.Descendants(W + "drawing").Count();

            // Headers/footers
            var headerRefs = sections.SelectMany(s => s.Elements(W + "headerReference")).Count();
            var footerRefs = sections.SelectMany(s => s.Elements(W + "footerReference")).Count();

            // Paragraphs and word count (exclude nested textbox text from outer paragraph; count CJK chars individually)
            var paragraphs = body.Descendants(W + "p").ToList();
            var allText = string.Join(" ", paragraphs.Select(ExtractOwnParagraphText));
            var wordCount = EstimateWordCount(allText);

            // XML file sizes
            var fileSizes = zip.Entries
                .Where(e => e.FullName.StartsWith("word/") && e.FullName.EndsWith(".xml"))
                .Select(e => new { file = e.FullName, size = e.Length })
                .OrderByDescending(e => e.size)
                .ToList();

            if (stylesOnly)
            {
                if (asJson)
                {
                    Console.WriteLine(JsonSerializer.Serialize(new { styles = allStyles }, new JsonSerializerOptions { WriteIndented = true }));
                }
                else
                {
                    Console.WriteLine($"Styles:         {allStyles.Count}");
                    foreach (var line in styleLines)
                        Console.WriteLine(line);
                }
                return;
            }

            var headingObjects = headings.Select(h => new { style = h.Style, text = h.Text }).ToList();
            var analysis = new
            {
                sections = new { count = sections.Count, breakTypes = sectionBreaks },
                headings = headingObjects,
                tables = new { count = tables.Count, details = tables },
                images,
                headerFooter = new { headers = headerRefs, footers = footerRefs },
                paragraphs = paragraphs.Count,
                estimatedWordCount = wordCount,
                xmlFileSizes = fileSizes,
                customStyles = new { count = styleNames.Count, names = styleNames },
                styles = allStyles
            };

            if (asJson)
            {
                Console.WriteLine(JsonSerializer.Serialize(analysis, new JsonSerializerOptions { WriteIndented = true }));
            }
            else
            {
                Console.WriteLine($"Sections:       {sections.Count} ({string.Join(", ", sectionBreaks)})");
                Console.WriteLine($"Headings:       {headings.Count}");
                foreach (var h in headings)
                    Console.WriteLine($"  [{h.Style}] {h.Text}");
                Console.WriteLine($"Tables:         {tables.Count}");
                foreach (var t in tables)
                    Console.WriteLine($"  {t.rows} rows x {t.cols} cols");
                Console.WriteLine($"Images:         {images}");
                Console.WriteLine($"Headers:        {headerRefs}");
                Console.WriteLine($"Footers:        {footerRefs}");
                Console.WriteLine($"Paragraphs:     {paragraphs.Count}");
                Console.WriteLine($"Word count:     ~{wordCount}");
                Console.WriteLine($"Styles:         {allStyles.Count} ({styleNames.Count} custom)");
                foreach (var s in styleNames)
                    Console.WriteLine($"  {s}");
                Console.WriteLine("XML file sizes:");
                foreach (var f in fileSizes)
                    Console.WriteLine($"  {f.file}: {f.size:N0} bytes");
            }
            }
            catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Error analyzing DOCX: {ex.Message}");
                Environment.ExitCode = 1;
            }
        });

        return cmd;
    }

    private static bool IsOnOffTrue(string? val) =>
        val != null && (val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase) || val.Equals("on", StringComparison.OrdinalIgnoreCase));

    private static bool IsHeadingStyle(string styleId, string? styleName)
    {
        if (styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(styleId.AsSpan(7), out var idLvl) && idLvl is >= 1 and <= 9)
            return true;

        return !string.IsNullOrEmpty(styleName)
            && styleName.StartsWith("heading ", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(styleName.AsSpan(8).Trim(), out var nameLvl) && nameLvl is >= 1 and <= 9;
    }

    private static string ExtractOwnParagraphText(XElement p)
    {
        // Avoid double-counting text inside nested textbox paragraphs (w:txbxContent//w:p)
        var sb = new System.Text.StringBuilder();
        foreach (var t in p.Descendants(W + "t"))
        {
            if (t.Ancestors(W + "p").FirstOrDefault() == p)
                sb.Append(t.Value);
        }
        return sb.ToString();
    }

    private static int EstimateWordCount(string text)
    {
        int cjkCount = 0;
        var nonCjk = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
        {
            if ((c >= 0x4E00 && c <= 0x9FFF) || (c >= 0x3400 && c <= 0x4DBF) ||
                (c >= 0x3040 && c <= 0x30FF) || (c >= 0xAC00 && c <= 0xD7AF))
            {
                cjkCount++;
                nonCjk.Append(' ');
            }
            else
            {
                nonCjk.Append(c);
            }
        }
        var latinWords = nonCjk.ToString()
            .Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Length;
        return cjkCount + latinWords;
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
}
