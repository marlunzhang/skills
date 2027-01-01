using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace MiniMaxAIDocx.Core.Validation;

public class GateCheckResult
{
    public bool Passed => Violations.Count == 0;
    public List<string> Violations { get; set; } = new();
}

public class GateCheckValidator
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public GateCheckResult Validate(string outputDocxPath, string templateDocxPath)
    {
        var result = new GateCheckResult();

        if (!File.Exists(outputDocxPath))
        {
            result.Violations.Add($"Output DOCX not found: {outputDocxPath}");
            return result;
        }
        if (!File.Exists(templateDocxPath))
        {
            result.Violations.Add($"Template DOCX not found: {templateDocxPath}");
            return result;
        }
        try
        {
            using var outputProbe = ZipFile.OpenRead(outputDocxPath);
            using var templateProbe = ZipFile.OpenRead(templateDocxPath);
        }
        catch (Exception ex)
        {
            result.Violations.Add($"Cannot open DOCX for gate-check (expected template DOCX, not XSD): {ex.Message}");
            return result;
        }

        try
        {
            var templateStyles = ExtractStyles(templateDocxPath);
            var outputStyles = ExtractStyles(outputDocxPath);
            var templateSections = ExtractSections(templateDocxPath);
            var outputSections = ExtractSections(outputDocxPath);

            // All template styles must exist in output
            foreach (var style in templateStyles)
            {
                if (!outputStyles.Contains(style))
                    result.Violations.Add($"Missing style: '{style}' defined in template but absent from output");
            }

            if (templateSections.Count != outputSections.Count && templateSections.Count > 0)
                result.Violations.Add($"Section count mismatch: template={templateSections.Count} output={outputSections.Count}");

            int sectionsToCompare = Math.Min(templateSections.Count, outputSections.Count);
            for (int i = 0; i < sectionsToCompare; i++)
            {
                var ts = templateSections[i];
                var os = outputSections[i];
                string secLabel = sectionsToCompare > 1 ? $" (section {i + 1})" : "";

                // Page margins must match (including missing margins when template defines them)
                if (ts.Margins != null)
                {
                    if (os.Margins == null)
                    {
                        result.Violations.Add($"Page margins missing in output document{secLabel} (template defines pgMar)");
                    }
                    else
                    {
                        var tm = ts.Margins;
                        var om = os.Margins;
                        if (tm.Top != om.Top || tm.Bottom != om.Bottom || tm.Left != om.Left || tm.Right != om.Right)
                            result.Violations.Add($"Page margins mismatch{secLabel}: template=({tm.Top},{tm.Bottom},{tm.Left},{tm.Right}) output=({om.Top},{om.Bottom},{om.Left},{om.Right})");
                    }
                }

                // Page size must match only when the template explicitly defines pgSz
                if (ts.HasPageSize && (ts.PageWidth != os.PageWidth || ts.PageHeight != os.PageHeight))
                    result.Violations.Add($"Page size mismatch{secLabel}: template=({ts.PageWidth}x{ts.PageHeight}) output=({os.PageWidth}x{os.PageHeight})");
            }

            // Default font slots must match (merges default paragraph style over docDefaults; checks ascii/hAnsi/eastAsia)
            var templateFonts = ExtractDefaultFontSlots(templateDocxPath);
            var outputFonts = ExtractDefaultFontSlots(outputDocxPath);
            foreach (var (slot, expected) in templateFonts)
            {
                if (!outputFonts.TryGetValue(slot, out var actual) || string.IsNullOrEmpty(actual))
                    result.Violations.Add($"Default font '{slot}' missing in output (template='{expected}')");
                else if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    result.Violations.Add($"Default font mismatch for '{slot}': template='{expected}' output='{actual}'");
            }

            // Heading font hierarchy consistency (supports HeadingN and localized numeric styleIds via w:name)
            ValidateHeadingFontHierarchy(outputDocxPath, result);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            result.Violations.Add($"Corrupt DOCX XML during gate-check: {ex.Message}");
        }

        return result;
    }

    private static bool IsOnOffTrue(string? val) =>
        val != null && (val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase) || val.Equals("on", StringComparison.OrdinalIgnoreCase));

    private HashSet<string> ExtractStyles(string docxPath)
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

    /// <summary>
    /// Resolves the styles part from document.xml.rels rather than assuming
    /// the part is always named word/styles.xml (OpenXML SDK may create
    /// word/styles2.xml when a styles part is recreated).
    /// </summary>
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

    private record SectionProps(bool HasPageSize, int PageWidth, int PageHeight, MarginInfo? Margins);
    private record MarginInfo(int Top, int Bottom, int Left, int Right);

    private List<SectionProps> ExtractSections(string docxPath)
    {
        using var zip = ZipFile.OpenRead(docxPath);
        var entry = zip.GetEntry("word/document.xml");
        if (entry == null) return new();
        using var stream = entry.Open();
        var doc = XDocument.Load(stream);

        var sections = new List<SectionProps>();
        foreach (var sectPr in doc.Descendants(W + "sectPr"))
        {
            var pgSz = sectPr.Element(W + "pgSz");
            bool hasPgSz = pgSz != null;
            int pw = 0, ph = 0;
            if (pgSz != null)
            {
                int.TryParse((string?)pgSz.Attribute(W + "w"), out pw);
                int.TryParse((string?)pgSz.Attribute(W + "h"), out ph);
            }

            var pgMar = sectPr.Element(W + "pgMar");
            MarginInfo? margins = null;
            if (pgMar != null)
            {
                int.TryParse((string?)pgMar.Attribute(W + "top"), out var t);
                int.TryParse((string?)pgMar.Attribute(W + "bottom"), out var b);
                int.TryParse((string?)pgMar.Attribute(W + "left"), out var l);
                int.TryParse((string?)pgMar.Attribute(W + "right"), out var r);
                margins = new(t, b, l, r);
            }

            sections.Add(new(hasPgSz, pw, ph, margins));
        }
        return sections;
    }

    private static void MergeFontSlots(Dictionary<string, string> target, XElement? rFonts)
    {
        if (rFonts == null) return;
        var ascii = (string?)rFonts.Attribute(W + "ascii") ?? (string?)rFonts.Attribute(W + "asciiTheme");
        var hAnsi = (string?)rFonts.Attribute(W + "hAnsi") ?? (string?)rFonts.Attribute(W + "hAnsiTheme");
        var eastAsia = (string?)rFonts.Attribute(W + "eastAsia") ?? (string?)rFonts.Attribute(W + "eastAsiaTheme");
        if (!string.IsNullOrEmpty(ascii)) target["ascii"] = ascii;
        if (!string.IsNullOrEmpty(hAnsi)) target["hAnsi"] = hAnsi;
        if (!string.IsNullOrEmpty(eastAsia)) target["eastAsia"] = eastAsia;
    }

    private Dictionary<string, string> ExtractDefaultFontSlots(string docxPath)
    {
        var slots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var zip = ZipFile.OpenRead(docxPath);
        var entry = FindStylesEntry(zip);
        if (entry == null) return slots;

        using var stream = entry.Open();
        var doc = XDocument.Load(stream);

        // Start from docDefaults, then overlay default paragraph style overrides.
        MergeFontSlots(slots, doc.Root?.Element(W + "docDefaults")
            ?.Element(W + "rPrDefault")
            ?.Element(W + "rPr")
            ?.Element(W + "rFonts"));

        var defaultStyle = doc.Descendants(W + "style")
            .FirstOrDefault(s => (string?)s.Attribute(W + "type") == "paragraph"
                && IsOnOffTrue((string?)s.Attribute(W + "default")));
        MergeFontSlots(slots, defaultStyle?.Element(W + "rPr")?.Element(W + "rFonts"));

        return slots;
    }

    private void ValidateHeadingFontHierarchy(string docxPath, GateCheckResult result)
    {
        using var zip = ZipFile.OpenRead(docxPath);
        var entry = FindStylesEntry(zip);
        if (entry == null) return;

        using var stream = entry.Open();
        var doc = XDocument.Load(stream);

        var stylesById = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var style in doc.Descendants(W + "style"))
        {
            var id = (string?)style.Attribute(W + "styleId");
            if (!string.IsNullOrEmpty(id)) stylesById.TryAdd(id, style);
        }

        int? defaultSize = null;
        var docDefaultSz = (string?)doc.Root?.Element(W + "docDefaults")
            ?.Element(W + "rPrDefault")?.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val");
        if (docDefaultSz != null && int.TryParse(docDefaultSz, out var parsedDefaultSz))
            defaultSize = parsedDefaultSz;

        int? ResolveFontSize(string styleId, HashSet<string> visited)
        {
            if (!visited.Add(styleId) || !stylesById.TryGetValue(styleId, out var style))
                return defaultSize;

            var sz = (string?)style.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val");
            if (sz != null && int.TryParse(sz, out var hps))
                return hps;

            var basedOn = (string?)style.Element(W + "basedOn")?.Attribute(W + "val");
            if (!string.IsNullOrEmpty(basedOn))
                return ResolveFontSize(basedOn, visited);

            return defaultSize;
        }

        var headingSizes = new SortedDictionary<int, (string StyleId, int Hps)>();
        foreach (var (id, style) in stylesById)
        {
            if ((string?)style.Attribute(W + "type") != "paragraph") continue;

            int level = ParseHeadingLevel(id, (string?)style.Element(W + "name")?.Attribute(W + "val"));
            if (level <= 0) continue;

            var resolved = ResolveFontSize(id, new HashSet<string>(StringComparer.Ordinal));
            if (resolved.HasValue)
                headingSizes[level] = (id, resolved.Value);
        }

        int prevSize = int.MaxValue;
        foreach (var (level, info) in headingSizes)
        {
            if (info.Hps > prevSize)
                result.Violations.Add($"Heading{level} (styleId='{info.StyleId}', {info.Hps / 2.0:0.#}pt) is larger than a higher-level heading ({prevSize / 2.0:0.#}pt)");
            prevSize = info.Hps;
        }
    }

    private static int ParseHeadingLevel(string styleId, string? styleName)
    {
        if (styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(styleId.AsSpan(7), out var idLevel) && idLevel >= 1 && idLevel <= 9)
        {
            return idLevel;
        }

        if (!string.IsNullOrEmpty(styleName) &&
            styleName.StartsWith("heading ", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(styleName.AsSpan(8).Trim(), out var nameLevel) && nameLevel >= 1 && nameLevel <= 9)
        {
            return nameLevel;
        }

        return 0;
    }
}
