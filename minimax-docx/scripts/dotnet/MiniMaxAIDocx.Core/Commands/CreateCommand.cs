using System.CommandLine;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using MiniMaxAIDocx.Core.OpenXml;
using MiniMaxAIDocx.Core.Typography;

namespace MiniMaxAIDocx.Core.Commands;

/// <summary>
/// Scenario A: Create a new DOCX document from scratch with proper styles, sections,
/// headers/footers, and typography defaults.
/// </summary>
public static class CreateCommand
{
    public static Command Create()
    {
        var outputOption = new Option<string>("--output") { Description = "Output DOCX file path", Required = true };
        var typeOption = new Option<string>("--type") { Description = "Document type: report, letter, memo, academic" };
        typeOption.DefaultValueFactory = _ => "report";
        var titleOption = new Option<string>("--title") { Description = "Document title" };
        var authorOption = new Option<string>("--author") { Description = "Document author" };
        var pageSizeOption = new Option<string>("--page-size") { Description = "Page size: letter, a4, legal, a3, a5" };
        pageSizeOption.DefaultValueFactory = _ => "letter";
        var marginsOption = new Option<string>("--margins") { Description = "Margin preset: standard, narrow, wide" };
        marginsOption.DefaultValueFactory = _ => "standard";
        var headerTextOption = new Option<string>("--header") { Description = "Header text" };
        var footerTextOption = new Option<string>("--footer") { Description = "Footer text" };
        var pageNumbersOption = new Option<bool>("--page-numbers") { Description = "Add page numbers in footer" };
        var tocOption = new Option<bool>("--toc") { Description = "Insert table of contents placeholder" };
        var contentJsonOption = new Option<string>("--content-json") { Description = "Path to JSON file describing document content" };

        var cmd = new Command("create", "Create a new DOCX document from scratch")
        {
            outputOption, typeOption, titleOption, authorOption, pageSizeOption,
            marginsOption, headerTextOption, footerTextOption, pageNumbersOption,
            tocOption, contentJsonOption
        };

        cmd.SetAction((parseResult) =>
        {
            var output = parseResult.GetValue(outputOption)!;
            var docType = parseResult.GetValue(typeOption) ?? "report";
            var title = parseResult.GetValue(titleOption);
            var author = parseResult.GetValue(authorOption);
            var pageSizeName = parseResult.GetValue(pageSizeOption) ?? "letter";
            var marginsName = parseResult.GetValue(marginsOption) ?? "standard";
            var headerText = parseResult.GetValue(headerTextOption);
            var footerText = parseResult.GetValue(footerTextOption);
            var pageNumbers = parseResult.GetValue(pageNumbersOption);
            var tocPlaceholder = parseResult.GetValue(tocOption);
            var contentJson = parseResult.GetValue(contentJsonOption);

            var fontConfig = GetFontConfig(docType);
            var pageSize = GetPageSizeConfig(pageSizeName);
            var margins = GetMargins(marginsName);

            using var contentDoc = LoadContentJson(contentJson, out var contentError);
            if (contentError != null)
            {
                Console.Error.WriteLine(contentError);
                Environment.ExitCode = 1;
                return;
            }

            var outputDir = Path.GetDirectoryName(Path.GetFullPath(output));
            if (!string.IsNullOrEmpty(outputDir))
                Directory.CreateDirectory(outputDir);

            using var doc = WordprocessingDocument.Create(output, WordprocessingDocumentType.Document);
            var mainPart = doc.AddMainDocumentPart();
            mainPart.Document = new Document(new Body());
            var body = mainPart.Document.Body!;

            // Add styles part with defaults
            AddDefaultStyles(mainPart, fontConfig);

            // Add header if requested
            HeaderReference? headerReference = null;
            if (!string.IsNullOrEmpty(headerText))
            {
                var headerPart = mainPart.AddNewPart<HeaderPart>();
                headerPart.Header = new Header(
                    new Paragraph(new Run(new Text(headerText) { Space = SpaceProcessingModeValues.Preserve })));
                var headerRefId = mainPart.GetIdOfPart(headerPart);
                headerReference = new HeaderReference
                {
                    Type = HeaderFooterValues.Default,
                    Id = headerRefId
                };
            }

            // Add footer if requested
            FooterReference? footerReference = null;
            if (!string.IsNullOrEmpty(footerText) || pageNumbers)
            {
                var footerPart = mainPart.AddNewPart<FooterPart>();
                var footerParagraph = new Paragraph();

                if (!string.IsNullOrEmpty(footerText))
                {
                    footerParagraph.Append(new Run(new Text(footerText) { Space = SpaceProcessingModeValues.Preserve }));
                }

                if (pageNumbers)
                {
                    if (!string.IsNullOrEmpty(footerText))
                        footerParagraph.Append(new Run(new Text(" — ") { Space = SpaceProcessingModeValues.Preserve }));

                    footerParagraph.Append(new Run(
                        new FieldChar { FieldCharType = FieldCharValues.Begin }));
                    footerParagraph.Append(new Run(
                        new FieldCode(" PAGE ") { Space = SpaceProcessingModeValues.Preserve }));
                    footerParagraph.Append(new Run(
                        new FieldChar { FieldCharType = FieldCharValues.Separate }));
                    footerParagraph.Append(new Run(new Text("1")));
                    footerParagraph.Append(new Run(
                        new FieldChar { FieldCharType = FieldCharValues.End }));
                }

                footerPart.Footer = new Footer(footerParagraph);
                var footerRefId = mainPart.GetIdOfPart(footerPart);
                footerReference = new FooterReference
                {
                    Type = HeaderFooterValues.Default,
                    Id = footerRefId
                };
            }

            // Add section properties in schema order:
            // headerReference/footerReference must precede pgSz/pgMar.
            var sectPr = new SectionProperties();
            if (headerReference != null) sectPr.Append(headerReference);
            if (footerReference != null) sectPr.Append(footerReference);
            sectPr.Append(new DocumentFormat.OpenXml.Wordprocessing.PageSize
            {
                Width = (UInt32Value)(uint)pageSize.WidthDxa,
                Height = (UInt32Value)(uint)pageSize.HeightDxa
            });
            sectPr.Append(new PageMargin
            {
                Top = margins.TopDxa,
                Bottom = margins.BottomDxa,
                Left = (UInt32Value)(uint)margins.LeftDxa,
                Right = (UInt32Value)(uint)margins.RightDxa
            });

            // Title
            if (!string.IsNullOrEmpty(title))
            {
                var titlePara = new Paragraph(
                    new ParagraphProperties(new ParagraphStyleId { Val = "Title" }),
                    new Run(new Text(title) { Space = SpaceProcessingModeValues.Preserve }));
                body.Append(titlePara);
            }

            // Author subtitle
            if (!string.IsNullOrEmpty(author))
            {
                var authorPara = new Paragraph(
                    new ParagraphProperties(new ParagraphStyleId { Val = "Subtitle" }),
                    new Run(new Text(author) { Space = SpaceProcessingModeValues.Preserve }));
                body.Append(authorPara);
            }

            // TOC placeholder
            if (tocPlaceholder)
            {
                body.Append(new Paragraph(
                    new ParagraphProperties(new ParagraphStyleId { Val = "TOCHeading" }),
                    new Run(new Text("Table of Contents"))));

                // Insert TOC field
                var tocPara = new Paragraph();
                tocPara.Append(new Run(new FieldChar { FieldCharType = FieldCharValues.Begin }));
                tocPara.Append(new Run(new FieldCode(" TOC \\o \"1-3\" \\h \\z \\u ") { Space = SpaceProcessingModeValues.Preserve }));
                tocPara.Append(new Run(new FieldChar { FieldCharType = FieldCharValues.Separate }));
                tocPara.Append(new Run(new Text("Update this field to generate table of contents.")));
                tocPara.Append(new Run(new FieldChar { FieldCharType = FieldCharValues.End }));
                body.Append(tocPara);

                // Page break after TOC
                body.Append(new Paragraph(new Run(new Break { Type = BreakValues.Page })));

                // Ask Word to refresh fields (TOC, PAGE) when the file is opened.
                var settingsPart = mainPart.AddNewPart<DocumentSettingsPart>();
                settingsPart.Settings = new Settings(new UpdateFieldsOnOpen { Val = true });
            }

            // Content from JSON (if provided)
            if (contentDoc != null)
                AddContentFromJson(body, contentDoc.RootElement);

            // Ensure body has at least one paragraph
            if (!body.Elements<Paragraph>().Any())
            {
                body.Append(new Paragraph());
            }

            // sectPr must be the last child of body
            body.Append(sectPr);

            mainPart.Document.Save();
            Console.WriteLine($"Created {docType} document: {output}");
        });

        return cmd;
    }

    private static FontConfig GetFontConfig(string docType)
    {
        switch (docType.ToLowerInvariant())
        {
            case "report": return FontDefaults.Report;
            case "letter": return FontDefaults.Letter;
            case "memo": return FontDefaults.Memo;
            case "academic": return FontDefaults.Academic;
            default:
                Console.Error.WriteLine($"Warning: unknown --type '{docType}', falling back to 'report'.");
                return FontDefaults.Report;
        }
    }

    private static Typography.PageSize GetPageSizeConfig(string name)
    {
        switch (name.ToLowerInvariant())
        {
            case "letter": return PageSizes.Letter;
            case "a4": return PageSizes.A4;
            case "legal": return PageSizes.Legal;
            case "a3": return PageSizes.A3;
            case "a5": return PageSizes.A5;
            default:
                Console.Error.WriteLine($"Warning: unknown --page-size '{name}', falling back to 'letter'.");
                return PageSizes.Letter;
        }
    }

    private static MarginConfig GetMargins(string name)
    {
        switch (name.ToLowerInvariant())
        {
            case "standard": return PageSizes.StandardMargins;
            case "narrow": return PageSizes.NarrowMargins;
            case "wide": return PageSizes.WideMargins;
            default:
                Console.Error.WriteLine($"Warning: unknown --margins '{name}', falling back to 'standard'.");
                return PageSizes.StandardMargins;
        }
    }

    private static void AddDefaultStyles(MainDocumentPart mainPart, FontConfig fontConfig)
    {
        var stylesPart = mainPart.AddNewPart<StyleDefinitionsPart>();
        var styles = new Styles();
        var lineSpacing = ((int)Math.Round(fontConfig.LineSpacing * 240)).ToString();

        // Document defaults (font slots for Latin/CJK/complex scripts + CJK language)
        styles.Append(new DocDefaults(
            new RunPropertiesDefault(
                new RunPropertiesBaseStyle(
                    new RunFonts
                    {
                        Ascii = fontConfig.BodyFont,
                        HighAnsi = fontConfig.BodyFont,
                        EastAsia = fontConfig.BodyEastAsia,
                        ComplexScript = "Arial"
                    },
                    new FontSize { Val = UnitConverter.FontSizeToSz(fontConfig.BodySize) },
                    new FontSizeComplexScript { Val = UnitConverter.FontSizeToSz(fontConfig.BodySize) },
                    new Languages { Val = "en-US", EastAsia = "zh-CN", Bidi = "ar-SA" })),
            new ParagraphPropertiesDefault(
                new ParagraphPropertiesBaseStyle(
                    new WidowControl(),
                    new SpacingBetweenLines
                    {
                        Before = "0",
                        After = "160",
                        Line = lineSpacing,
                        LineRule = LineSpacingRuleValues.Auto
                    }))));

        // Normal style
        styles.Append(new Style(
            new StyleName { Val = "Normal" },
            new PrimaryStyle(),
            new StyleParagraphProperties(
                new WidowControl(),
                new SpacingBetweenLines
                {
                    Before = "0",
                    After = "160",
                    Line = lineSpacing,
                    LineRule = LineSpacingRuleValues.Auto
                }),
            new StyleRunProperties(
                new RunFonts
                {
                    Ascii = fontConfig.BodyFont,
                    HighAnsi = fontConfig.BodyFont,
                    EastAsia = fontConfig.BodyEastAsia,
                    ComplexScript = "Arial"
                },
                new FontSize { Val = UnitConverter.FontSizeToSz(fontConfig.BodySize) },
                new FontSizeComplexScript { Val = UnitConverter.FontSizeToSz(fontConfig.BodySize) },
                new Languages { Val = "en-US", EastAsia = "zh-CN", Bidi = "ar-SA" }))
        { Type = StyleValues.Paragraph, StyleId = "Normal", Default = true });

        // Heading styles 1-6
        double[] headingSizes = [fontConfig.Heading1Size, fontConfig.Heading2Size, fontConfig.Heading3Size,
                                 fontConfig.Heading4Size, fontConfig.Heading5Size, fontConfig.Heading6Size];
        for (int i = 0; i < 6; i++)
        {
            var level = i + 1;
            var headingStyle = new Style(
                new StyleName { Val = $"heading {level}" },
                new BasedOn { Val = "Normal" },
                new NextParagraphStyle { Val = "Normal" },
                new PrimaryStyle(),
                new StyleParagraphProperties(
                    new KeepNext(),
                    new KeepLines(),
                    new SpacingBetweenLines { Before = "240", After = "120" },
                    new OutlineLevel { Val = i }),
                new StyleRunProperties(
                    new RunFonts
                    {
                        Ascii = fontConfig.HeadingFont,
                        HighAnsi = fontConfig.HeadingFont,
                        EastAsia = fontConfig.HeadingEastAsia,
                        ComplexScript = "Arial"
                    },
                    new Bold(),
                    new Color { Val = fontConfig.HeadingColor },
                    new FontSize { Val = UnitConverter.FontSizeToSz(headingSizes[i]) },
                    new FontSizeComplexScript { Val = UnitConverter.FontSizeToSz(headingSizes[i]) }))
            { Type = StyleValues.Paragraph, StyleId = $"Heading{level}" };
            styles.Append(headingStyle);
        }

        // Title style
        styles.Append(new Style(
            new StyleName { Val = "Title" },
            new BasedOn { Val = "Normal" },
            new NextParagraphStyle { Val = "Normal" },
            new PrimaryStyle(),
            new StyleParagraphProperties(
                new SpacingBetweenLines { After = "300" },
                new Justification { Val = JustificationValues.Center }),
            new StyleRunProperties(
                new RunFonts
                {
                    Ascii = fontConfig.HeadingFont,
                    HighAnsi = fontConfig.HeadingFont,
                    EastAsia = fontConfig.HeadingEastAsia,
                    ComplexScript = "Arial"
                },
                new Color { Val = fontConfig.HeadingColor },
                new FontSize { Val = UnitConverter.FontSizeToSz(fontConfig.Heading1Size + 6) },
                new FontSizeComplexScript { Val = UnitConverter.FontSizeToSz(fontConfig.Heading1Size + 6) }))
        { Type = StyleValues.Paragraph, StyleId = "Title" });

        // Subtitle style
        styles.Append(new Style(
            new StyleName { Val = "Subtitle" },
            new BasedOn { Val = "Normal" },
            new NextParagraphStyle { Val = "Normal" },
            new StyleParagraphProperties(
                new SpacingBetweenLines { After = "200" },
                new Justification { Val = JustificationValues.Center }),
            new StyleRunProperties(
                new Color { Val = "5A5A5A" },
                new FontSize { Val = UnitConverter.FontSizeToSz(fontConfig.BodySize + 2) }))
        { Type = StyleValues.Paragraph, StyleId = "Subtitle" });

        // TOC Heading style (referenced by --toc)
        styles.Append(new Style(
            new StyleName { Val = "TOC Heading" },
            new BasedOn { Val = "Heading1" },
            new NextParagraphStyle { Val = "Normal" },
            new UIPriority { Val = 39 },
            new SemiHidden(),
            new UnhideWhenUsed(),
            new StyleParagraphProperties(
                new OutlineLevel { Val = 9 }))
        { Type = StyleValues.Paragraph, StyleId = "TOCHeading" });

        stylesPart.Styles = styles;
        stylesPart.Styles.Save();
    }

    private static JsonDocument? LoadContentJson(string? path, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(path)) return null;
        if (!File.Exists(path))
        {
            error = $"Error: content JSON file not found: {path}";
            return null;
        }
        try
        {
            var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                doc.Dispose();
                error = "Error: content JSON root must be an array of blocks, e.g. " +
                        "[{\"type\":\"heading\",\"text\":\"...\",\"level\":1},{\"type\":\"paragraph\",\"text\":\"...\"}]";
                return null;
            }
            return doc;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            error = $"Error: failed to read content JSON: {ex.Message}";
            return null;
        }
    }

    private static void AddContentFromJson(Body body, JsonElement root)
    {
        foreach (var element in root.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object) continue;

            var type = element.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
                ? typeEl.GetString() ?? "paragraph"
                : "paragraph";
            var text = element.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String
                ? textEl.GetString() ?? ""
                : "";

            switch (type.ToLowerInvariant())
            {
                case "heading":
                    int level = 1;
                    if (element.TryGetProperty("level", out var lvl) && lvl.ValueKind == JsonValueKind.Number)
                    {
                        if (lvl.TryGetInt32(out var parsedLevel))
                            level = parsedLevel;
                        else
                            Console.Error.WriteLine($"Warning: heading level '{lvl.GetRawText()}' is not a valid integer, defaulting to 1.");
                    }
                    else if (element.TryGetProperty("level", out var nonNumericLevel) && nonNumericLevel.ValueKind != JsonValueKind.Number)
                    {
                        Console.Error.WriteLine($"Warning: heading level '{nonNumericLevel.GetRawText()}' is not a number, defaulting to 1.");
                    }
                    level = Math.Clamp(level, 1, 6);
                    body.Append(new Paragraph(
                        new ParagraphProperties(new ParagraphStyleId { Val = $"Heading{level}" }),
                        new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve })));
                    break;

                case "paragraph":
                    body.Append(new Paragraph(
                        new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve })));
                    break;

                case "pagebreak":
                    body.Append(new Paragraph(new Run(new Break { Type = BreakValues.Page })));
                    break;

                default:
                    Console.Error.WriteLine($"Warning: unsupported content block type '{type}' skipped");
                    break;
            }
        }
    }
}
