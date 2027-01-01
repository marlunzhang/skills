using System.IO.Compression;
using System.Xml.Linq;

namespace MiniMaxAIDocx.Core.Validation;

public class BusinessRuleValidator
{
    private sealed record ContentTypeIndex(HashSet<string> Overrides, HashSet<string> Defaults);

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static readonly XNamespace W15 = "http://schemas.microsoft.com/office/word/2012/wordml";
    private static readonly XNamespace W16CID = "http://schemas.microsoft.com/office/word/2016/wordml/cid";
    private static readonly XNamespace W16CEX = "http://schemas.microsoft.com/office/word/2018/wordml/cex";

    private const int MinMarginDxa = 360;    // 0.25 inch
    private const int MaxMarginDxa = 4320;   // 3 inches
    private const int MinBodyFontHps = 16;   // 8pt
    private const int MaxBodyFontHps = 144;  // 72pt
    private const int MinHeadingFontHps = 20;  // 10pt
    private const int MaxHeadingFontHps = 192; // 96pt

    public ValidationResult Validate(string docxPath)
    {
        var result = new ValidationResult();

        if (!File.Exists(docxPath))
        {
            result.Errors.Add(Error($"DOCX file not found: {docxPath}"));
            return result;
        }

        try
        {
            using var zip = ZipFile.OpenRead(docxPath);
            var docEntry = zip.GetEntry("word/document.xml");
            if (docEntry == null)
            {
                result.Errors.Add(Error("Missing word/document.xml"));
                return result;
            }

            var doc = LoadXml(docEntry);
            var body = doc.Root?.Element(W + "body");
            if (body == null)
            {
                result.Errors.Add(Error("Document has no body element"));
                return result;
            }

            var headingLevels = BuildHeadingLevelMap(zip);
            ValidateMargins(body, result);
            ValidateFontSizes(body, headingLevels, result);
            ValidateHeadingHierarchy(body, headingLevels, result);
            ValidateTableColumnWidths(body, result);
            var contentTypes = LoadContentTypes(zip, result);
            ValidateRelationships(zip, doc, result, contentTypes);
            ValidateComments(zip, doc, result);
        }
        catch (Exception ex)
        {
            result.Errors.Add(Error($"Cannot validate DOCX business rules: {ex.Message}"));
        }

        return result;
    }

    private void ValidateMargins(XElement body, ValidationResult result)
    {
        foreach (var sectPr in body.Descendants(W + "sectPr"))
        {
            var pgMar = sectPr.Element(W + "pgMar");
            if (pgMar == null) continue;

            foreach (var attr in new[] { "top", "bottom", "left", "right" })
            {
                var val = (string?)pgMar.Attribute(W + attr);
                if (val != null && int.TryParse(val, out var dxa))
                {
                    var absDxa = Math.Abs(dxa);
                    if (absDxa < MinMarginDxa)
                        result.Errors.Add(Error($"Margin '{attr}' is {absDxa} DXA ({absDxa / 1440.0:F2}\"), below minimum {MinMarginDxa} DXA"));
                    if (absDxa > MaxMarginDxa)
                        result.Warnings.Add(Warning($"Margin '{attr}' is {absDxa} DXA ({absDxa / 1440.0:F2}\"), above maximum {MaxMarginDxa} DXA"));
                }
            }
        }
    }

    private void ValidateFontSizes(XElement body, Dictionary<string, int> headingLevels, ValidationResult result)
    {
        foreach (var p in body.Descendants(W + "p"))
        {
            var pStyle = p.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val")?.Value;
            bool isHeading = pStyle != null && GetHeadingLevel(pStyle, headingLevels) > 0;

            // Only inspect direct runs (and direct hyperlink runs) of this paragraph so nested
            // textbox paragraphs are validated against their own style rather than outer headings.
            var runs = p.Elements(W + "r")
                .Concat(p.Elements(W + "hyperlink").Elements(W + "r"));

            foreach (var run in runs)
            {
                var rPr = run.Element(W + "rPr");
                var val = (string?)rPr?.Element(W + "sz")?.Attribute(W + "val");
                if (val != null && int.TryParse(val, out var hps))
                {
                    int min = isHeading ? MinHeadingFontHps : MinBodyFontHps;
                    int max = isHeading ? MaxHeadingFontHps : MaxBodyFontHps;
                    if (hps < min || hps > max)
                        result.Warnings.Add(Warning($"Font size {hps / 2.0}pt is outside {(isHeading ? "heading" : "body")} range ({min / 2}-{max / 2}pt)"));
                }
            }
        }
    }

    private void ValidateHeadingHierarchy(XElement body, Dictionary<string, int> headingLevels, ValidationResult result)
    {
        int lastLevel = 0;
        foreach (var p in body.Descendants(W + "p"))
        {
            var pStyle = p.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val")?.Value;
            if (pStyle == null) continue;

            int level = GetHeadingLevel(pStyle, headingLevels);

            if (level > 0)
            {
                if (lastLevel == 0 && level > 1)
                    result.Warnings.Add(Warning($"Document starts with Heading{level} without Heading1"));
                else if (lastLevel > 0 && level > lastLevel + 1)
                    result.Warnings.Add(Warning($"Heading level skips from {lastLevel} to {level} (missing Heading{lastLevel + 1})"));
                lastLevel = level;
            }
        }
    }

    private void ValidateTableColumnWidths(XElement body, ValidationResult result)
    {
        // Map each top-level table to its owning section's sectPr (pPr/sectPr ends the section).
        var tableSections = new List<(XElement Table, XElement? SectPr)>();
        var pendingTables = new List<XElement>();
        foreach (var child in body.Elements())
        {
            if (child.Name == W + "tbl")
            {
                pendingTables.Add(child);
            }
            else if (child.Name == W + "p")
            {
                var pSect = child.Element(W + "pPr")?.Element(W + "sectPr");
                if (pSect != null)
                {
                    foreach (var t in pendingTables) tableSections.Add((t, pSect));
                    pendingTables.Clear();
                }
            }
        }
        var finalSectPr = body.Element(W + "sectPr");
        foreach (var t in pendingTables) tableSections.Add((t, finalSectPr));

        int tableIndex = 0;
        foreach (var (tbl, sectPr) in tableSections)
        {
            tableIndex++;
            if (sectPr == null) continue;

            var pgSz = sectPr.Element(W + "pgSz");
            var pgMar = sectPr.Element(W + "pgMar");
            if (pgSz == null || pgMar == null) continue;

            if (!int.TryParse((string?)pgSz.Attribute(W + "w"), out var pageWidth)) continue;
            int.TryParse((string?)pgMar.Attribute(W + "left"), out var marginLeft);
            int.TryParse((string?)pgMar.Attribute(W + "right"), out var marginRight);
            var contentWidth = pageWidth - marginLeft - marginRight;
            if (contentWidth <= 0) continue;

            var firstRow = tbl.Element(W + "tr");
            if (firstRow == null) continue;

            int totalWidth = 0;
            bool skipTable = false;
            foreach (var tc in firstRow.Elements(W + "tc"))
            {
                var tcW = tc.Element(W + "tcPr")?.Element(W + "tcW");
                if (tcW == null)
                {
                    skipTable = true;
                    break;
                }
                var wType = (string?)tcW.Attribute(W + "type");
                if (wType != null && !string.Equals(wType, "dxa", StringComparison.OrdinalIgnoreCase))
                {
                    skipTable = true;
                    break;
                }
                var w = (string?)tcW.Attribute(W + "w");
                if (w != null && int.TryParse(w, out var cellWidth))
                    totalWidth += cellWidth;
                else
                {
                    skipTable = true;
                    break;
                }
            }

            if (!skipTable && totalWidth > 0)
            {
                var tolerance = contentWidth * 0.02;
                if (Math.Abs(totalWidth - contentWidth) > tolerance)
                    result.Warnings.Add(Warning($"Table {tableIndex}: column widths sum to {totalWidth} DXA but content width is {contentWidth} DXA"));
            }
        }
    }

    private static ContentTypeIndex LoadContentTypes(ZipArchive zip, ValidationResult result)
    {
        var overrides = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var defaults = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entry = zip.GetEntry("[Content_Types].xml");
        if (entry == null)
        {
            result.Errors.Add(Error("Missing [Content_Types].xml"));
            return new ContentTypeIndex(overrides, defaults);
        }

        var root = LoadXml(entry).Root;
        if (root == null)
        {
            result.Errors.Add(Error("Empty [Content_Types].xml"));
            return new ContentTypeIndex(overrides, defaults);
        }

        var ns = root.Name.Namespace;
        foreach (var o in root.Elements(ns + "Override"))
        {
            var partName = (string?)o.Attribute("PartName");
            if (!string.IsNullOrEmpty(partName))
                overrides.Add("/" + partName.TrimStart('/'));
        }
        foreach (var d in root.Elements(ns + "Default"))
        {
            var ext = (string?)d.Attribute("Extension");
            if (!string.IsNullOrEmpty(ext))
                defaults.Add(ext.TrimStart('.'));
        }
        return new ContentTypeIndex(overrides, defaults);
    }

    private void ValidateRelationships(ZipArchive zip, XDocument doc, ValidationResult result, ContentTypeIndex contentTypes)
    {
        ValidatePartRelationships(zip, "word/document.xml", "word/_rels/document.xml.rels", doc, result, contentTypes);

        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.StartsWith("word/", StringComparison.OrdinalIgnoreCase) ||
                !entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                continue;

            var fileName = entry.FullName[5..];
            if (fileName.Contains('/')) continue;
            bool checkPart = fileName.StartsWith("header", StringComparison.OrdinalIgnoreCase)
                || fileName.StartsWith("footer", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("footnotes.xml", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("endnotes.xml", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("comments.xml", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("numbering.xml", StringComparison.OrdinalIgnoreCase);
            if (!checkPart) continue;

            var partDoc = LoadXml(entry);
            var relsPath = $"word/_rels/{fileName}.rels";
            ValidatePartRelationships(zip, entry.FullName, relsPath, partDoc, result, contentTypes);
        }
    }

    private static void ValidatePartRelationships(
        ZipArchive zip, string partName, string relsPath, XDocument partDoc,
        ValidationResult result, ContentTypeIndex contentTypes)
    {
        var definedIds = new HashSet<string>();
        var relsEntry = zip.GetEntry(relsPath);
        if (relsEntry != null)
        {
            var relDoc = LoadXml(relsEntry);
            var ns = relDoc.Root?.Name.Namespace ?? XNamespace.None;
            foreach (var rel in relDoc.Descendants(ns + "Relationship"))
            {
                var id = (string?)rel.Attribute("Id");
                var type = (string?)rel.Attribute("Type");
                var target = (string?)rel.Attribute("Target");
                var targetMode = (string?)rel.Attribute("TargetMode");
                // Document-level parts such as styles/theme/settings are implicit
                // (referenced by relationship type, not by an r:id in XML).
                if (id != null && !IsImplicitRelationship(type)) definedIds.Add(id);

                if (string.IsNullOrEmpty(target))
                {
                    if (id != null)
                        result.Errors.Add(Error($"Relationship Id='{id}' in {relsPath} has no Target"));
                    continue;
                }
                if (string.Equals(targetMode, "External", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Uri.TryCreate(target, UriKind.Absolute, out var abs) && !abs.IsFile)
                    continue;

                var targetPart = ResolveTargetPartName(partName, target);
                if (targetPart == null || zip.GetEntry(targetPart) == null)
                {
                    result.Errors.Add(Error($"Relationship Id='{id}' in {relsPath} targets missing part '{target}'"));
                    continue;
                }

                var ext = Path.GetExtension(targetPart).TrimStart('.');
                var hasOverride = contentTypes.Overrides.Contains("/" + targetPart);
                var hasDefault = ext.Length > 0 && contentTypes.Defaults.Contains(ext);
                if (!hasOverride && !hasDefault)
                {
                    result.Errors.Add(Error(
                        $"Part '{targetPart}' referenced by relationship Id='{id}' has no matching content type in [Content_Types].xml"));
                }
            }
        }

        var referencedIds = new HashSet<string>();
        XName[] relAttrs = [R + "id", R + "embed", R + "link", R + "dm", R + "lo", R + "qs", R + "cs"];
        foreach (var el in partDoc.Descendants())
        {
            foreach (var attrName in relAttrs)
            {
                var rid = (string?)el.Attribute(attrName);
                if (rid != null) referencedIds.Add(rid);
            }
        }

        foreach (var id in referencedIds.Except(definedIds))
            result.Errors.Add(Error($"Reference r:id='{id}' in {partName} has no matching relationship in {relsPath}"));

        foreach (var id in definedIds.Except(referencedIds))
            result.Warnings.Add(Warning($"Orphaned relationship in {relsPath}: Id='{id}' is defined but never referenced by {partName}"));
    }

    private static string? ResolveTargetPartName(string sourcePart, string target)
    {
        var normalized = Uri.UnescapeDataString(target.Replace('\\', '/'));
        var segments = new List<string>();
        if (!normalized.StartsWith('/') && sourcePart.Contains('/'))
        {
            var baseDir = sourcePart[..sourcePart.LastIndexOf('/')];
            segments.AddRange(baseDir.Split('/', StringSplitOptions.RemoveEmptyEntries));
        }

        foreach (var segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".") continue;
            if (segment == "..")
            {
                if (segments.Count == 0) return null;
                segments.RemoveAt(segments.Count - 1);
            }
            else
            {
                segments.Add(segment);
            }
        }

        return segments.Count == 0 ? null : string.Join("/", segments);
    }

    private static bool IsImplicitRelationship(string? relationshipType)
    {
        if (string.IsNullOrEmpty(relationshipType)) return false;
        var slash = relationshipType.LastIndexOf('/');
        var suffix = slash >= 0 ? relationshipType[(slash + 1)..] : relationshipType;
        return suffix is "styles" or "stylesWithEffects" or "theme" or "settings"
            or "fontTable" or "webSettings" or "numbering" or "footnotes" or "endnotes"
            or "comments" or "commentsExtended" or "commentsIds" or "commentsExtensible"
            or "people" or "glossaryDocument" or "customXml" or "customXmlProps"
            or "attachedTemplate";
    }

    private void ValidateComments(ZipArchive zip, XDocument mainDoc, ValidationResult result)
    {
        var commentFiles = new[] { "word/comments.xml", "word/commentsExtended.xml", "word/commentsIds.xml", "word/commentsExtensible.xml" };
        var existing = commentFiles.Where(f => zip.GetEntry(f) != null).ToList();

        if (existing.Count > 0 && existing.Count < 4)
        {
            var missing = commentFiles.Except(existing);
            result.Warnings.Add(Warning($"Comments partially present. Missing: {string.Join(", ", missing)}"));
        }

        if (zip.GetEntry("word/comments.xml") is not { } commentsEntry)
            return;

        var commentsDoc = LoadXml(commentsEntry);
        var commentElements = commentsDoc.Descendants(W + "comment").ToList();
        var commentIds = commentElements
            .Select(c => (string?)c.Attribute(W + "id"))
            .Where(id => !string.IsNullOrEmpty(id))
            .ToHashSet(StringComparer.Ordinal);

        var commentParaIds = commentElements
            .Select(c => (string?)c.Elements(W + "p").LastOrDefault()?.Attribute(W14 + "paraId"))
            .Where(id => !string.IsNullOrEmpty(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Verify document.xml comment references and range markers resolve and pair cleanly.
        var rangeStarts = mainDoc.Descendants(W + "commentRangeStart")
            .Select(el => (string?)el.Attribute(W + "id"))
            .Where(id => !string.IsNullOrEmpty(id))
            .ToHashSet(StringComparer.Ordinal);
        var rangeEnds = mainDoc.Descendants(W + "commentRangeEnd")
            .Select(el => (string?)el.Attribute(W + "id"))
            .Where(id => !string.IsNullOrEmpty(id))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var id in rangeStarts.Except(commentIds, StringComparer.Ordinal))
            result.Errors.Add(Error($"commentRangeStart w:id='{id}' in word/document.xml has no matching entry in word/comments.xml"));
        foreach (var id in rangeEnds.Except(commentIds, StringComparer.Ordinal))
            result.Errors.Add(Error($"commentRangeEnd w:id='{id}' in word/document.xml has no matching entry in word/comments.xml"));
        foreach (var id in rangeStarts.Except(rangeEnds, StringComparer.Ordinal))
            result.Warnings.Add(Warning($"Unpaired commentRangeStart w:id='{id}' in word/document.xml (missing commentRangeEnd)"));
        foreach (var id in rangeEnds.Except(rangeStarts, StringComparer.Ordinal))
            result.Warnings.Add(Warning($"Unpaired commentRangeEnd w:id='{id}' in word/document.xml (missing commentRangeStart)"));

        foreach (var cr in mainDoc.Descendants(W + "commentReference"))
        {
            var id = (string?)cr.Attribute(W + "id");
            if (!string.IsNullOrEmpty(id) && !commentIds.Contains(id))
                result.Errors.Add(Error($"commentReference w:id='{id}' in word/document.xml has no matching entry in word/comments.xml"));
        }

        if (zip.GetEntry("word/commentsExtended.xml") is { } extEntry)
        {
            var extDoc = LoadXml(extEntry);
            var extParaIds = extDoc.Descendants(W15 + "commentEx")
                .Select(c => (string?)c.Attribute(W15 + "paraId"))
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (commentIds.Count > 0 && extParaIds.Count == 0)
            {
                result.Warnings.Add(Warning("comments.xml has entries but commentsExtended.xml has none"));
            }
            else
            {
                foreach (var pid in commentParaIds.Except(extParaIds, StringComparer.OrdinalIgnoreCase))
                    result.Warnings.Add(Warning($"Comment paraId '{pid}' in comments.xml is missing from commentsExtended.xml"));
            }
        }

        HashSet<string>? durableIdsInIdsPart = null;
        if (zip.GetEntry("word/commentsIds.xml") is { } idsEntry)
        {
            var idsDoc = LoadXml(idsEntry);
            var cidParaIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            durableIdsInIdsPart = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var cid in idsDoc.Descendants(W16CID + "commentId"))
            {
                var pid = (string?)cid.Attribute(W16CID + "paraId");
                var did = (string?)cid.Attribute(W16CID + "durableId");
                if (!string.IsNullOrEmpty(pid)) cidParaIds.Add(pid);
                if (!string.IsNullOrEmpty(did)) durableIdsInIdsPart.Add(did);
            }

            foreach (var pid in commentParaIds.Except(cidParaIds, StringComparer.OrdinalIgnoreCase))
                result.Warnings.Add(Warning($"Comment paraId '{pid}' in comments.xml is missing from commentsIds.xml"));
        }

        if (durableIdsInIdsPart != null && zip.GetEntry("word/commentsExtensible.xml") is { } cexEntry)
        {
            var cexDoc = LoadXml(cexEntry);
            var cexDurableIds = cexDoc.Descendants(W16CEX + "commentExtensible")
                .Select(c => (string?)c.Attribute(W16CEX + "durableId"))
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var did in durableIdsInIdsPart.Except(cexDurableIds, StringComparer.OrdinalIgnoreCase))
                result.Warnings.Add(Warning($"Comment durableId '{did}' in commentsIds.xml is missing from commentsExtensible.xml"));
        }
    }

    private static Dictionary<string, int> BuildHeadingLevelMap(ZipArchive zip)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var stylesEntry = FindStylesEntry(zip);
        if (stylesEntry == null) return map;

        var stylesDoc = LoadXml(stylesEntry);
        foreach (var s in stylesDoc.Descendants(W + "style"))
        {
            if ((string?)s.Attribute(W + "type") != "paragraph") continue;
            var id = (string?)s.Attribute(W + "styleId");
            if (string.IsNullOrEmpty(id)) continue;
            var name = (string?)s.Element(W + "name")?.Attribute(W + "val");
            var level = ParseHeadingLevel(id, name);
            if (level > 0) map[id] = level;
        }
        return map;
    }

    private static int GetHeadingLevel(string styleId, Dictionary<string, int> map) =>
        map.TryGetValue(styleId, out var lvl) ? lvl : ParseHeadingLevel(styleId, null);

    private static int ParseHeadingLevel(string styleId, string? styleName)
    {
        if (styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(styleId.AsSpan(7), out var idLevel) && idLevel is >= 1 and <= 9)
            return idLevel;

        if (!string.IsNullOrEmpty(styleName) &&
            styleName.StartsWith("heading ", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(styleName.AsSpan(8).Trim(), out var nameLevel) && nameLevel is >= 1 and <= 9)
            return nameLevel;

        return 0;
    }

    private static ZipArchiveEntry? FindStylesEntry(ZipArchive zip)
    {
        var relsEntry = zip.GetEntry("word/_rels/document.xml.rels");
        if (relsEntry != null)
        {
            var relDoc = LoadXml(relsEntry);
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

    private static XDocument LoadXml(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static ValidationError Error(string msg) => new() { Message = msg, Severity = "Error" };
    private static ValidationError Warning(string msg) => new() { Message = msg, Severity = "Warning" };
}
