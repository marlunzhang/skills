using System.CommandLine;
using System.Text.Json;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using MiniMaxAIDocx.Core.OpenXml;

namespace MiniMaxAIDocx.Core.Commands;

/// <summary>
/// Scenario C: Apply formatting from a template DOCX to a source DOCX.
/// Copies styles, theme, numbering, headers/footers, and section properties
/// from the template while preserving all content from the source.
/// Supports automatic/manual styleId mapping and optional direct-format cleanup.
/// </summary>
public static class ApplyTemplateCommand
{
    private record StyleMeta(string Id, string Type, string Name, bool IsDefault);

    public static Command Create()
    {
        var inputOpt = new Option<string>("--input") { Description = "Source DOCX (content to keep)", Required = true };
        var templateOpt = new Option<string>("--template") { Description = "Template DOCX (formatting to apply)", Required = true };
        var outputOpt = new Option<string>("--output") { Description = "Output DOCX file path", Required = true };
        var applyStylesOpt = new Option<bool>("--apply-styles") { Description = "Copy styles.xml from template" };
        applyStylesOpt.DefaultValueFactory = _ => true;
        var applyThemeOpt = new Option<bool>("--apply-theme") { Description = "Copy theme from template" };
        applyThemeOpt.DefaultValueFactory = _ => true;
        var applyNumberingOpt = new Option<bool>("--apply-numbering") { Description = "Copy numbering.xml from template" };
        applyNumberingOpt.DefaultValueFactory = _ => true;
        var applyHeadersFootersOpt = new Option<bool>("--apply-headers-footers") { Description = "Copy headers/footers from template" };
        applyHeadersFootersOpt.DefaultValueFactory = _ => true;
        var applySectionsOpt = new Option<bool>("--apply-sections") { Description = "Apply section properties from template" };
        applySectionsOpt.DefaultValueFactory = _ => true;
        var mapStylesOpt = new Option<bool>("--map-styles") { Description = "Auto-map source styleIds to template styleIds by exact ID and w:name" };
        mapStylesOpt.DefaultValueFactory = _ => true;
        var styleMapOpt = new Option<string>("--style-map") { Description = "Optional JSON file mapping source styleIds to template styleIds (overrides auto-mapping)" };
        var stripDirectFormattingOpt = new Option<bool>("--strip-direct-formatting") { Description = "Strip inline rPr/pPr direct formatting and cell shading while preserving w:eastAsia fonts" };

        var cmd = new Command("apply-template", "Apply template formatting to a DOCX")
        {
            inputOpt, templateOpt, outputOpt, applyStylesOpt, applyThemeOpt,
            applyNumberingOpt, applyHeadersFootersOpt, applySectionsOpt,
            mapStylesOpt, styleMapOpt, stripDirectFormattingOpt
        };

        cmd.SetAction((parseResult) =>
        {
            var inputPath = parseResult.GetValue(inputOpt)!;
            var templatePath = parseResult.GetValue(templateOpt)!;
            var outputPath = parseResult.GetValue(outputOpt)!;
            var applyStyles = parseResult.GetValue(applyStylesOpt);
            var applyTheme = parseResult.GetValue(applyThemeOpt);
            var applyNumbering = parseResult.GetValue(applyNumberingOpt);
            var applyHeadersFooters = parseResult.GetValue(applyHeadersFootersOpt);
            var applySections = parseResult.GetValue(applySectionsOpt);
            var mapStyles = parseResult.GetValue(mapStylesOpt);
            var styleMapPath = parseResult.GetValue(styleMapOpt);
            var stripDirectFormatting = parseResult.GetValue(stripDirectFormattingOpt);

            if (!File.Exists(inputPath)) { Console.Error.WriteLine($"Input file not found: {inputPath}"); Environment.ExitCode = 1; return; }
            if (!File.Exists(templatePath)) { Console.Error.WriteLine($"Template file not found: {templatePath}"); Environment.ExitCode = 1; return; }

            Dictionary<string, string>? manualMap = null;
            if (!string.IsNullOrEmpty(styleMapPath))
            {
                if (!File.Exists(styleMapPath))
                {
                    Console.Error.WriteLine($"Style map file not found: {styleMapPath}");
                    Environment.ExitCode = 1;
                    return;
                }
                try
                {
                    manualMap = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(styleMapPath)) ?? new();
                }
                catch (JsonException ex)
                {
                    Console.Error.WriteLine($"Invalid style map JSON: {ex.Message}");
                    Environment.ExitCode = 1;
                    return;
                }
            }

            var fullInput = Path.GetFullPath(inputPath);
            var fullTemplate = Path.GetFullPath(templatePath);
            var fullOutput = Path.GetFullPath(outputPath);

            // Process into a temp file first so errors never corrupt/create output,
            // Linux case-distinct paths (a.docx -> A.docx) work, and --template == --output never locks.
            var tempPath = Path.Combine(Path.GetTempPath(), $"minimax-docx-{Guid.NewGuid():N}.docx");
            try
            {
                File.Copy(fullInput, tempPath, overwrite: true);

                using (var output = WordprocessingDocument.Open(tempPath, true))
                using (var template = WordprocessingDocument.Open(fullTemplate, false))
                {
                    var outputMain = output.MainDocumentPart;
                    var templateMain = template.MainDocumentPart;
                    if (outputMain == null || templateMain == null)
                    {
                        Console.Error.WriteLine("Invalid document: missing main document part.");
                        Environment.ExitCode = 1;
                        return;
                    }

                    // Capture source styles BEFORE CopyStyles overwrites outputMain.StyleDefinitionsPart.
                    var sourceStyles = ExtractStyleMeta(outputMain.StyleDefinitionsPart);
                    var templateStyles = ExtractStyleMeta(templateMain.StyleDefinitionsPart);

                    int appliedCount = 0;
                    bool stylesCopied = false;

                    if (applyStyles)
                    {
                        if (CopyStyles(templateMain, outputMain))
                        {
                            stylesCopied = true;
                            appliedCount++;
                            Console.WriteLine("  Applied: styles");
                        }
                    }

                    if ((stylesCopied && mapStyles) || manualMap != null)
                    {
                        var targetStyles = stylesCopied ? templateStyles : sourceStyles;
                        if (!stylesCopied && manualMap != null)
                            Console.Error.WriteLine("[WARN] --apply-styles false: template styles are not copied; --style-map targets must already exist in the output's styles.");
                        if (targetStyles.Count == 0)
                        {
                            Console.Error.WriteLine(stylesCopied
                                ? "[WARN] Template has no styles part; skipped style mapping."
                                : "[WARN] Output document has no styles part; skipped style mapping.");
                        }
                        else
                        {
                            var remapCount = ApplyStyleMapping(
                                outputMain, sourceStyles, targetStyles, manualMap,
                                autoMap: stylesCopied && mapStyles,
                                includeHeadersFooters: !applyHeadersFooters,
                                targetLabel: stylesCopied ? "template" : "output");
                            if (remapCount > 0)
                                Console.WriteLine($"  Mapped: {remapCount} style reference(s)");
                        }
                    }

                    if (stripDirectFormatting)
                    {
                        var (rPrCleaned, pPrCleaned, tcShdRemoved) = StripDirectFormatting(outputMain);
                        Console.WriteLine($"  Cleaned direct formatting: {rPrCleaned} rPr, {pPrCleaned} pPr, {tcShdRemoved} tcShd");
                    }

                    if (applyTheme)
                    {
                        if (CopyTheme(templateMain, outputMain))
                        {
                            appliedCount++;
                            Console.WriteLine("  Applied: theme");
                        }
                    }

                    if (applyNumbering)
                    {
                        if (CopyNumbering(templateMain, outputMain))
                        {
                            appliedCount++;
                            Console.WriteLine("  Applied: numbering");
                        }
                    }

                    if (applyHeadersFooters)
                    {
                        if (CopyHeadersAndFooters(templateMain, outputMain))
                        {
                            appliedCount++;
                            Console.WriteLine("  Applied: headers/footers");
                            WarnUndefinedHeaderFooterStyles(outputMain, stylesCopied ? templateStyles : sourceStyles);
                        }
                    }

                    if (applySections)
                    {
                        CopySectionProperties(templateMain, outputMain);
                        appliedCount++;
                        Console.WriteLine("  Applied: section properties");
                    }

                    outputMain.Document?.Save();

                    var outputDir = Path.GetDirectoryName(fullOutput);
                    if (!string.IsNullOrEmpty(outputDir))
                        Directory.CreateDirectory(outputDir);
                }

                File.Copy(tempPath, fullOutput, overwrite: true);
                Console.WriteLine($"Applied template formatting to {outputPath}");
            }
            catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or XmlException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Failed to apply template: {ex.Message}");
                Environment.ExitCode = 1;
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
        });

        return cmd;
    }

    private static List<StyleMeta> ExtractStyleMeta(StyleDefinitionsPart? stylesPart)
    {
        var result = new List<StyleMeta>();
        var styles = stylesPart?.Styles;
        if (styles == null) return result;

        foreach (var s in styles.Elements<Style>())
        {
            var id = s.StyleId?.Value;
            if (string.IsNullOrEmpty(id)) continue;
            var type = s.Type?.InnerText?.ToLowerInvariant() ?? "";
            var name = s.StyleName?.Val?.Value ?? "";
            var isDefault = s.Default?.Value == true;
            result.Add(new StyleMeta(id, type, name, isDefault));
        }

        return result;
    }

    private static int ApplyStyleMapping(
        MainDocumentPart outputMain,
        List<StyleMeta> sourceStyles,
        List<StyleMeta> targetStyles,
        Dictionary<string, string>? manualMap,
        bool autoMap,
        bool includeHeadersFooters,
        string targetLabel)
    {
        var body = outputMain.Document?.Body;
        if (body == null) return 0;

        var srcById = new Dictionary<string, StyleMeta>(StringComparer.Ordinal);
        foreach (var s in sourceStyles)
            srcById.TryAdd(s.Id, s);

        var tplIdsByType = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var tplByTypeAndName = new Dictionary<(string Type, string Name), string>();
        var tplAllIds = new HashSet<string>(StringComparer.Ordinal);
        string? tplDefaultParaId = null;

        foreach (var t in targetStyles)
        {
            tplAllIds.Add(t.Id);
            if (!tplIdsByType.TryGetValue(t.Type, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                tplIdsByType[t.Type] = set;
            }
            set.Add(t.Id);

            if (!string.IsNullOrEmpty(t.Name))
                tplByTypeAndName.TryAdd((t.Type, t.Name.ToLowerInvariant()), t.Id);

            if (t.Type == "paragraph" && t.IsDefault)
                tplDefaultParaId ??= t.Id;
        }

        var resolvedCache = new Dictionary<(string Type, string SrcId), string?>();
        var loggedRemaps = new Dictionary<(string Type, string SrcId), string>();
        var warnedUnmapped = new HashSet<(string Type, string SrcId)>();

        string? ResolveTarget(string styleType, string srcId)
        {
            var cacheKey = (styleType, srcId);
            if (resolvedCache.TryGetValue(cacheKey, out var cached))
                return cached;

            string? target = null;

            // 0. Explicit override from --style-map
            if (manualMap != null && manualMap.TryGetValue(srcId, out var manualTarget))
            {
                if (tplIdsByType.TryGetValue(styleType, out var typeSet) && typeSet.Contains(manualTarget))
                {
                    target = manualTarget;
                }
                else
                {
                    Console.Error.WriteLine($"[WARN] Manual style map '{srcId}' -> '{manualTarget}' ({styleType}) target not found in {targetLabel}.");
                }
            }

            // 1. Exact styleId match within the same style type
            if (target == null && tplIdsByType.TryGetValue(styleType, out var exactSet) && exactSet.Contains(srcId))
            {
                target = srcId;
            }

            // 2. Case-insensitive w:name match within the same style type (auto-mapping only)
            if (target == null && autoMap)
            {
                var candidateNames = new List<string>();
                if (srcById.TryGetValue(srcId, out var srcMeta) && !string.IsNullOrEmpty(srcMeta.Name))
                    candidateNames.Add(srcMeta.Name);

                var normalizedAlias = NormalizeBuiltInStyleName(srcId);
                if (!string.IsNullOrEmpty(normalizedAlias))
                    candidateNames.Add(normalizedAlias);

                foreach (var candidateName in candidateNames)
                {
                    if (tplByTypeAndName.TryGetValue((styleType, candidateName.ToLowerInvariant()), out var byName))
                    {
                        target = byName;
                        break;
                    }
                }
            }

            // 3. Fallback for unmapped paragraph styles (auto-mapping only): target's default paragraph style
            if (target == null && autoMap && styleType == "paragraph" && tplDefaultParaId != null)
            {
                if (warnedUnmapped.Add(cacheKey))
                    Console.Error.WriteLine($"[WARN] Style '{srcId}' ({styleType}) has no match in template; falling back to '{tplDefaultParaId}'.");
                target = tplDefaultParaId;
            }
            else if (target == null && autoMap && !tplAllIds.Contains(srcId) && warnedUnmapped.Add(cacheKey))
            {
                Console.Error.WriteLine($"[WARN] Style '{srcId}' ({styleType}) has no match in template; left unchanged.");
            }

            resolvedCache[cacheKey] = target;
            if (target != null && !string.Equals(target, srcId, StringComparison.Ordinal))
                loggedRemaps[cacheKey] = target;

            return target;
        }

        int remapped = 0;

        var roots = new List<(OpenXmlElement Root, Action? Save)> { (body, null) };
        if (outputMain.FootnotesPart?.Footnotes is { } footnotes)
            roots.Add((footnotes, () => footnotes.Save()));
        if (outputMain.EndnotesPart?.Endnotes is { } endnotes)
            roots.Add((endnotes, () => endnotes.Save()));
        if (outputMain.WordprocessingCommentsPart?.Comments is { } comments)
            roots.Add((comments, () => comments.Save()));
        if (includeHeadersFooters)
        {
            foreach (var hp in outputMain.HeaderParts)
                if (hp.Header is { } hdr) roots.Add((hdr, () => hdr.Save()));
            foreach (var fp in outputMain.FooterParts)
                if (fp.Footer is { } ftr) roots.Add((ftr, () => ftr.Save()));
        }

        foreach (var (root, save) in roots)
        {
            int rootRemapped = 0;
            foreach (var pStyle in root.Descendants<ParagraphStyleId>())
            {
                var srcId = pStyle.Val?.Value;
                if (string.IsNullOrEmpty(srcId)) continue;
                var target = ResolveTarget("paragraph", srcId);
                if (target != null && !string.Equals(target, srcId, StringComparison.Ordinal))
                {
                    pStyle.Val = target;
                    rootRemapped++;
                }
            }

            foreach (var rStyle in root.Descendants<RunStyle>())
            {
                var srcId = rStyle.Val?.Value;
                if (string.IsNullOrEmpty(srcId)) continue;
                var target = ResolveTarget("character", srcId);
                if (target != null && !string.Equals(target, srcId, StringComparison.Ordinal))
                {
                    rStyle.Val = target;
                    rootRemapped++;
                }
            }

            foreach (var tblStyle in root.Descendants<TableStyle>())
            {
                var srcId = tblStyle.Val?.Value;
                if (string.IsNullOrEmpty(srcId)) continue;
                var target = ResolveTarget("table", srcId);
                if (target != null && !string.Equals(target, srcId, StringComparison.Ordinal))
                {
                    tblStyle.Val = target;
                    rootRemapped++;
                }
            }

            if (rootRemapped > 0)
            {
                remapped += rootRemapped;
                save?.Invoke();
            }
        }

        foreach (var (key, target) in loggedRemaps)
        {
            Console.WriteLine($"    {key.SrcId} -> {target} ({key.Type})");
        }

        return remapped;
    }

    private static string? NormalizeBuiltInStyleName(string styleId)
    {
        if (styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(styleId.AsSpan(7), out var level))
        {
            return $"heading {level}";
        }
        return styleId switch
        {
            "Normal" => "Normal",
            "Title" => "Title",
            "Subtitle" => "Subtitle",
            "TOCHeading" => "TOC Heading",
            "Caption" => "caption",
            "TableGrid" => "Table Grid",
            "TableNormal" => "Normal Table",
            "ListBullet" => "List Bullet",
            "ListNumber" => "List Number",
            _ => null
        };
    }

    private static (int RPrCleaned, int PPrCleaned, int TcShdRemoved) StripDirectFormatting(MainDocumentPart outputMain)
    {
        var body = outputMain.Document?.Body;
        if (body == null) return (0, 0, 0);

        int rPrCleaned = 0;
        int pPrCleaned = 0;
        int tcShdRemoved = 0;

        const string mathNs = "http://schemas.openxmlformats.org/officeDocument/2006/math";

        static bool IsProtectedContainer(OpenXmlElement el)
        {
            var cur = el.Parent;
            while (cur != null)
            {
                if (cur is Drawing or Picture || cur.NamespaceUri == mathNs) return true;
                cur = cur.Parent;
            }
            return false;
        }

        static bool StripRunPropsElement(OpenXmlCompositeElement rPr)
        {
            bool modified = false;

            var rFonts = rPr.GetFirstChild<RunFonts>();
            if (rFonts != null)
            {
                if (rFonts.Ascii != null || rFonts.HighAnsi != null || rFonts.ComplexScript != null ||
                    rFonts.AsciiTheme != null || rFonts.HighAnsiTheme != null || rFonts.ComplexScriptTheme != null ||
                    rFonts.Hint != null)
                {
                    rFonts.Ascii = null;
                    rFonts.HighAnsi = null;
                    rFonts.ComplexScript = null;
                    rFonts.AsciiTheme = null;
                    rFonts.HighAnsiTheme = null;
                    rFonts.ComplexScriptTheme = null;
                    rFonts.Hint = null;
                    modified = true;
                }

                if (rFonts.EastAsia == null && rFonts.EastAsiaTheme == null)
                {
                    rFonts.Remove();
                    modified = true;
                }
            }

            foreach (var child in rPr.ChildElements.ToList())
            {
                if (child is FontSize or FontSizeComplexScript or Color or Highlight or Shading
                    or Bold or BoldComplexScript or Italic or ItalicComplexScript
                    or Underline or Spacing)
                {
                    child.Remove();
                    modified = true;
                }
            }

            return modified;
        }

        void ProcessRoot(OpenXmlElement root)
        {
            // Clean inline run formatting while keeping w:eastAsia fonts, vertAlign, drawings, VML pict, and math runs.
            foreach (var rPr in root.Descendants<RunProperties>().ToList())
            {
                if (IsProtectedContainer(rPr)) continue;

                if (StripRunPropsElement(rPr)) rPrCleaned++;
                if (!rPr.HasChildren) rPr.Remove();
            }

            // Clean inline paragraph formatting while keeping pStyle, sectPr, numPr, keep/widow/outline/CJK rules,
            // and preserving paragraph-mark revisions (w:ins/w:del/w:moveFrom/w:moveTo/w14:conflict*), rPrChange, eastAsia, and vertAlign.
            foreach (var pPr in root.Descendants<ParagraphProperties>().ToList())
            {
                if (IsProtectedContainer(pPr)) continue;

                bool modified = false;
                foreach (var child in pPr.ChildElements.ToList())
                {
                    if (child is ParagraphBorders or Shading or SpacingBetweenLines
                        or Justification or Tabs)
                    {
                        child.Remove();
                        modified = true;
                    }
                    else if (child is ParagraphMarkRunProperties pmRPr)
                    {
                        if (StripRunPropsElement(pmRPr))
                            modified = true;
                        if (!pmRPr.HasChildren)
                            pmRPr.Remove();
                    }
                }

                if (modified) pPrCleaned++;
                if (!pPr.HasChildren) pPr.Remove();
            }

            // Remove inline cell shading so template table styles take effect; keep borders/widths/merges.
            foreach (var tcPr in root.Descendants<TableCellProperties>().ToList())
            {
                if (IsProtectedContainer(tcPr)) continue;

                foreach (var shd in tcPr.Elements<Shading>().ToList())
                {
                    shd.Remove();
                    tcShdRemoved++;
                }
            }
        }

        var roots = new List<(OpenXmlElement Root, Action? Save)> { (body, null) };
        if (outputMain.FootnotesPart?.Footnotes is { } footnotes)
            roots.Add((footnotes, () => footnotes.Save()));
        if (outputMain.EndnotesPart?.Endnotes is { } endnotes)
            roots.Add((endnotes, () => endnotes.Save()));
        if (outputMain.WordprocessingCommentsPart?.Comments is { } comments)
            roots.Add((comments, () => comments.Save()));
        foreach (var hp in outputMain.HeaderParts)
            if (hp.Header is { } header) roots.Add((header, () => header.Save()));
        foreach (var fp in outputMain.FooterParts)
            if (fp.Footer is { } footer) roots.Add((footer, () => footer.Save()));

        foreach (var (root, save) in roots)
        {
            int before = rPrCleaned + pPrCleaned + tcShdRemoved;
            ProcessRoot(root);
            if (rPrCleaned + pPrCleaned + tcShdRemoved > before)
                save?.Invoke();
        }

        return (rPrCleaned, pPrCleaned, tcShdRemoved);
    }

    /// <summary>
    /// Replaces the output's StyleDefinitionsPart with the template's version.
    /// </summary>
    private static bool CopyStyles(MainDocumentPart template, MainDocumentPart output)
    {
        var templateStyles = template.StyleDefinitionsPart;
        if (templateStyles == null) return false;

        var outputStyles = output.StyleDefinitionsPart ?? output.AddNewPart<StyleDefinitionsPart>();
        CopyPartContent(templateStyles, outputStyles);
        return true;
    }

    /// <summary>
    /// Replaces the output's ThemePart with the template's version.
    /// </summary>
    private static bool CopyTheme(MainDocumentPart template, MainDocumentPart output)
    {
        var templateTheme = template.ThemePart;
        if (templateTheme == null) return false;

        var outputTheme = output.ThemePart ?? output.AddNewPart<ThemePart>();
        CopyPartContent(templateTheme, outputTheme);
        return true;
    }

    /// <summary>
    /// Copies numbering definitions from template and warns if any numIds
    /// referenced by the document body are absent from the template definitions.
    /// </summary>
    private static bool CopyNumbering(MainDocumentPart template, MainDocumentPart output)
    {
        var templateNumbering = template.NumberingDefinitionsPart;
        if (templateNumbering == null) return false;

        var templateNumIds = templateNumbering.Numbering?.Elements<NumberingInstance>()
            .Select(n => n.NumberID?.Value)
            .Where(id => id.HasValue)
            .Select(id => id!.Value.ToString())
            .ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);

        var referencedNumIds = new HashSet<string>(StringComparer.Ordinal);
        var body = output.Document?.Body;
        if (body != null)
        {
            foreach (var numId in body.Descendants<NumberingId>())
            {
                if (numId.Val?.Value != null)
                    referencedNumIds.Add(numId.Val.Value.ToString());
            }
        }

        var outputNumbering = output.NumberingDefinitionsPart ?? output.AddNewPart<NumberingDefinitionsPart>();
        CopyPartContent(templateNumbering, outputNumbering);

        var missingNumIds = referencedNumIds.Except(templateNumIds).ToList();
        if (missingNumIds.Count > 0)
        {
            Console.Error.WriteLine($"[WARN] Document references numId(s) [{string.Join(", ", missingNumIds)}] not present in template numbering.xml; lists may need manual numId remapping.");
        }
        return true;
    }

    private static void CopyPartContent(OpenXmlPart source, OpenXmlPart target)
    {
        using var sourceStream = source.GetStream(FileMode.Open, FileAccess.Read);
        target.FeedData(sourceStream);

        // Replace the target part's relationships so references in the newly copied XML
        // (for example, numbering picture bullets) resolve to template parts.
        foreach (var child in target.Parts.Select(p => p.OpenXmlPart).ToList())
            target.DeletePart(child);
        foreach (var rel in target.ExternalRelationships.ToList())
            target.DeleteExternalRelationship(rel);
        foreach (var rel in target.HyperlinkRelationships.ToList())
            target.DeleteReferenceRelationship(rel.Id);
        CopyPartRelationships(source, target);
    }

    /// <summary>
    /// Copies headers and footers from the template, remapping relationship IDs.
    /// </summary>
    private static bool CopyHeadersAndFooters(MainDocumentPart template, MainDocumentPart output)
    {
        var outputBody = output.Document?.Body;
        if (outputBody == null) return false;

        var templateBody = template.Document?.Body;
        if (templateBody == null) return false;

        var templateSections = templateBody.Descendants<SectionProperties>().ToList();
        if (templateSections.Count > 1)
            Console.Error.WriteLine($"[WARN] Template has {templateSections.Count} sections; copying headers/footers from the final section only. Use C# directly (C-2 Base-Replace) for multi-section templates.");

        var templateFinalSectPr = templateSections.LastOrDefault();
        if (templateFinalSectPr == null) return false;

        var templateHeaderRefs = templateFinalSectPr.Elements<HeaderReference>().ToList();
        var templateFooterRefs = templateFinalSectPr.Elements<FooterReference>().ToList();
        if (templateHeaderRefs.Count == 0 && templateFooterRefs.Count == 0) return false;
        bool replaceHeaders = templateHeaderRefs.Count > 0;
        bool replaceFooters = templateFooterRefs.Count > 0;

        var outputSections = outputBody.Descendants<SectionProperties>().ToList();
        if (outputSections.Count > 1)
            Console.Error.WriteLine($"[WARN] Source document has {outputSections.Count} sections; replacing headers/footers on the final section only and keeping intermediate section references.");

        var outputFinalSectPr = outputSections.LastOrDefault();
        if (outputFinalSectPr == null)
        {
            outputFinalSectPr = new SectionProperties();
            outputBody.Append(outputFinalSectPr);
        }

        // Remove only the reference types the template actually defines; preserve the
        // other type (for example, keep source page-number footers when the template
        // only defines a header).
        if (replaceHeaders)
            foreach (var hr in outputFinalSectPr.Elements<HeaderReference>().ToList())
                hr.Remove();
        if (replaceFooters)
            foreach (var fr in outputFinalSectPr.Elements<FooterReference>().ToList())
                fr.Remove();

        // Delete replaced header/footer parts that are no longer referenced by any section
        var stillReferencedIds = outputBody.Descendants<SectionProperties>()
            .SelectMany(s => s.Elements<HeaderReference>().Select(h => h.Id?.Value)
                .Concat(s.Elements<FooterReference>().Select(f => f.Id?.Value)))
            .Where(id => !string.IsNullOrEmpty(id))
            .ToHashSet(StringComparer.Ordinal);

        if (replaceHeaders)
        {
            foreach (var hp in output.HeaderParts.ToList())
            {
                if (!stillReferencedIds.Contains(output.GetIdOfPart(hp)))
                    output.DeletePart(hp);
            }
        }
        if (replaceFooters)
        {
            foreach (var fp in output.FooterParts.ToList())
            {
                if (!stillReferencedIds.Contains(output.GetIdOfPart(fp)))
                    output.DeletePart(fp);
            }
        }

        // Ensure titlePg is present when first-page headers/footers are copied
        // (also needed when --apply-sections false skipped CopySectionProperties).
        bool needsTitlePage = templateFinalSectPr.GetFirstChild<TitlePage>() != null
            || templateHeaderRefs.Any(r => r.Type?.Value == HeaderFooterValues.First)
            || templateFooterRefs.Any(r => r.Type?.Value == HeaderFooterValues.First);
        if (needsTitlePage && outputFinalSectPr.GetFirstChild<TitlePage>() == null)
        {
            var titlePage = new TitlePage();
            var successor = outputFinalSectPr.ChildElements.FirstOrDefault(e =>
                e.LocalName is "textDirection" or "bidi" or "rtlGutter" or "docGrid"
                    or "printerSettings" or "footnoteColumns" or "sectPrChange");
            if (successor != null)
                outputFinalSectPr.InsertBefore(titlePage, successor);
            else
                outputFinalSectPr.Append(titlePage);
        }

        // Copy headers in original order. CT_SectPr requires all header references
        // before footer references.
        foreach (var headerRef in templateHeaderRefs)
        {
            if (string.IsNullOrEmpty(headerRef.Id?.Value)) continue;
            if (!template.TryGetPartById(headerRef.Id.Value, out var rawHeaderPart) || rawHeaderPart is not HeaderPart templateHeaderPart)
            {
                Console.Error.WriteLine($"[WARN] Template header reference '{headerRef.Id.Value}' not found; skipped.");
                continue;
            }

            var newHeaderPart = output.AddNewPart<HeaderPart>();
            using (var stream = templateHeaderPart.GetStream(FileMode.Open, FileAccess.Read))
            {
                newHeaderPart.FeedData(stream);
            }

            CopyPartRelationships(templateHeaderPart, newHeaderPart);

            var newRef = new HeaderReference
            {
                Type = headerRef.Type,
                Id = output.GetIdOfPart(newHeaderPart)
            };
            var firstNonHeader = outputFinalSectPr.ChildElements
                .FirstOrDefault(e => e is not HeaderReference);
            if (firstNonHeader != null)
                outputFinalSectPr.InsertBefore(newRef, firstNonHeader);
            else
                outputFinalSectPr.Append(newRef);
        }

        // Copy footers in original order right after header references
        foreach (var footerRef in templateFooterRefs)
        {
            if (string.IsNullOrEmpty(footerRef.Id?.Value)) continue;
            if (!template.TryGetPartById(footerRef.Id.Value, out var rawFooterPart) || rawFooterPart is not FooterPart templateFooterPart)
            {
                Console.Error.WriteLine($"[WARN] Template footer reference '{footerRef.Id.Value}' not found; skipped.");
                continue;
            }

            var newFooterPart = output.AddNewPart<FooterPart>();
            using (var stream = templateFooterPart.GetStream(FileMode.Open, FileAccess.Read))
            {
                newFooterPart.FeedData(stream);
            }

            CopyPartRelationships(templateFooterPart, newFooterPart);

            var newRef = new FooterReference
            {
                Type = footerRef.Type,
                Id = output.GetIdOfPart(newFooterPart)
            };
            var firstNonRef = outputFinalSectPr.ChildElements
                .FirstOrDefault(e => e is not HeaderReference && e is not FooterReference);
            if (firstNonRef != null)
                outputFinalSectPr.InsertBefore(newRef, firstNonRef);
            else
                outputFinalSectPr.Append(newRef);
        }

        // Preserve even/odd header-footer setting if enabled in template settings.xml
        if (template.DocumentSettingsPart?.Settings?.GetFirstChild<EvenAndOddHeaders>() != null)
        {
            var outSettingsPart = output.DocumentSettingsPart ?? output.AddNewPart<DocumentSettingsPart>();
            outSettingsPart.Settings ??= new Settings();
            if (outSettingsPart.Settings.GetFirstChild<EvenAndOddHeaders>() == null)
            {
                ElementOrder.InsertSettingsChild(outSettingsPart.Settings, new EvenAndOddHeaders());
                outSettingsPart.Settings.Save();
            }
        }

        return true;
    }

    private static void WarnUndefinedHeaderFooterStyles(
        MainDocumentPart outputMain,
        List<StyleMeta> outputStyles)
    {
        var defined = outputStyles
            .Select(s => s.Id)
            .ToHashSet(StringComparer.Ordinal);
        var missing = new HashSet<string>(StringComparer.Ordinal);

        void Scan(OpenXmlElement root)
        {
            foreach (var e in root.Descendants<ParagraphStyleId>())
                if (!string.IsNullOrEmpty(e.Val?.Value) && !defined.Contains(e.Val.Value))
                    missing.Add(e.Val.Value);
            foreach (var e in root.Descendants<RunStyle>())
                if (!string.IsNullOrEmpty(e.Val?.Value) && !defined.Contains(e.Val.Value))
                    missing.Add(e.Val.Value);
            foreach (var e in root.Descendants<TableStyle>())
                if (!string.IsNullOrEmpty(e.Val?.Value) && !defined.Contains(e.Val.Value))
                    missing.Add(e.Val.Value);
        }

        foreach (var hp in outputMain.HeaderParts)
            if (hp.Header != null) Scan(hp.Header);
        foreach (var fp in outputMain.FooterParts)
            if (fp.Footer != null) Scan(fp.Footer);

        if (missing.Count > 0)
        {
            Console.Error.WriteLine(
                $"[WARN] Copied headers/footers reference style(s) not defined in output styles: {string.Join(", ", missing.OrderBy(x => x, StringComparer.Ordinal))}");
        }
    }

    /// <summary>
    /// Copies sub-relationships (hyperlinks, external links, images) from a source part to a target part.
    /// </summary>
    private static void CopyPartRelationships(OpenXmlPart source, OpenXmlPart target)
    {
        foreach (var hrel in source.HyperlinkRelationships)
        {
            target.AddHyperlinkRelationship(hrel.Uri, hrel.IsExternal, hrel.Id);
        }

        foreach (var rel in source.ExternalRelationships)
        {
            target.AddExternalRelationship(rel.RelationshipType, rel.Uri, rel.Id);
        }

        foreach (var childPart in source.Parts)
        {
            try
            {
                var contentType = childPart.OpenXmlPart.ContentType;
                if (contentType.StartsWith("image/"))
                {
                    var newChild = target.AddNewPart<ImagePart>(contentType, childPart.RelationshipId);
                    using var stream = childPart.OpenXmlPart.GetStream(FileMode.Open, FileAccess.Read);
                    newChild.FeedData(stream);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[WARN] Skipped non-image embedded part: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Copies page size, margins, columns, and document grid from template section properties.
    /// </summary>
    private static void CopySectionProperties(MainDocumentPart template, MainDocumentPart output)
    {
        var templateBody = template.Document?.Body;
        var outputBody = output.Document?.Body;
        if (templateBody == null || outputBody == null) return;

        var templateSectPr = templateBody.Descendants<SectionProperties>().LastOrDefault();
        if (templateSectPr == null) return;

        var outputSectPr = outputBody.Descendants<SectionProperties>().LastOrDefault();
        if (outputSectPr == null)
        {
            outputSectPr = new SectionProperties();
            outputBody.Append(outputSectPr);
        }

        CopySectionChild<PageSize>(templateSectPr, outputSectPr, removeIfAbsent: false);
        CopySectionChild<PageMargin>(templateSectPr, outputSectPr, removeIfAbsent: false);
        CopySectionChild<PageBorders>(templateSectPr, outputSectPr, removeIfAbsent: true);
        CopySectionChild<Columns>(templateSectPr, outputSectPr, removeIfAbsent: true);
        CopySectionChild<TitlePage>(templateSectPr, outputSectPr, removeIfAbsent: true);
        CopySectionChild<DocGrid>(templateSectPr, outputSectPr, removeIfAbsent: true);
    }

    private static void CopySectionChild<T>(SectionProperties source, SectionProperties target, bool removeIfAbsent) where T : OpenXmlElement
    {
        var sourceElement = source.GetFirstChild<T>();
        if (sourceElement == null)
        {
            if (removeIfAbsent)
                target.GetFirstChild<T>()?.Remove();
            return;
        }

        target.GetFirstChild<T>()?.Remove();
        var clone = sourceElement.CloneNode(true);
        var orderIndex = Array.IndexOf(ElementOrder.SectPrChildOrder, typeof(T).Name);

        OpenXmlElement? insertBefore = null;
        if (orderIndex >= 0)
        {
            foreach (var child in target.ChildElements)
            {
                var childIndex = Array.IndexOf(ElementOrder.SectPrChildOrder, child.GetType().Name);
                if (childIndex > orderIndex)
                {
                    insertBefore = child;
                    break;
                }
            }
        }

        if (insertBefore != null)
            target.InsertBefore(clone, insertBefore);
        else
            target.Append(clone);
    }
}
