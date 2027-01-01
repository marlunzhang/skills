using System.CommandLine;
using System.Text.RegularExpressions;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using MiniMaxAIDocx.Core.OpenXml;

namespace MiniMaxAIDocx.Core.Commands;

/// <summary>
/// Scenario B: Surgical content editing operations on existing DOCX files.
/// Preserves all existing formatting and minimizes XML changes.
/// </summary>
public static class EditContentCommand
{
    public static Command Create()
    {
        var cmd = new Command("edit", "Edit existing DOCX content");

        cmd.Add(CreateReplaceTextCommand());
        cmd.Add(CreateFillTableCommand());
        cmd.Add(CreateInsertParagraphCommand());
        cmd.Add(CreateUpdateFieldCommand());
        cmd.Add(CreateListPlaceholdersCommand());
        cmd.Add(CreateFillPlaceholdersCommand());

        return cmd;
    }

    private static Command CreateReplaceTextCommand()
    {
        var inputOpt = new Option<string>("--input") { Description = "Input DOCX file", Required = true };
        var outputOpt = new Option<string>("--output") { Description = "Output file path (defaults to overwriting input)" };
        var searchOpt = new Option<string>("--search") { Description = "Text to search for", Required = true };
        var replaceOpt = new Option<string>("--replace") { Description = "Replacement text", Required = true };
        var regexOpt = new Option<bool>("--regex") { Description = "Treat search as a regex pattern" };
        var headersFootersOpt = new Option<bool>("--include-headers-footers") { Description = "Also replace text inside headers and footers" };

        var cmd = new Command("replace-text", "Replace text while preserving formatting")
        {
            inputOpt, outputOpt, searchOpt, replaceOpt, regexOpt, headersFootersOpt
        };

        cmd.SetAction((parseResult) =>
        {
            var input = parseResult.GetValue(inputOpt)!;
            var output = parseResult.GetValue(outputOpt) ?? input;
            var search = parseResult.GetValue(searchOpt)!;
            var replace = parseResult.GetValue(replaceOpt)!;
            var useRegex = parseResult.GetValue(regexOpt);
            var includeHeadersFooters = parseResult.GetValue(headersFootersOpt);

            if (!File.Exists(input))
            {
                Console.Error.WriteLine($"Input file not found: {input}");
                Environment.ExitCode = 1;
                return;
            }
            if (string.IsNullOrEmpty(search))
            {
                Console.Error.WriteLine("Search pattern cannot be empty.");
                Environment.ExitCode = 1;
                return;
            }

            Regex? compiledRegex = null;
            if (useRegex && !TryCompileRegex(search, out compiledRegex))
                return;

            RunWithTempCopy(input, output, targetPath =>
            {
                using var doc = WordprocessingDocument.Open(targetPath, true);
                var mainPart = doc.MainDocumentPart;
                var body = mainPart?.Document?.Body;
                if (mainPart?.Document == null || body == null)
                {
                    Console.Error.WriteLine("No document body found.");
                    Environment.ExitCode = 1;
                    return false;
                }

                int count = 0;
                foreach (var paragraph in body.Descendants<Paragraph>())
                {
                    count += ReplaceInParagraph(paragraph, search, replace, compiledRegex);
                }

                if (includeHeadersFooters)
                {
                    foreach (var headerPart in mainPart.HeaderParts)
                    {
                        if (headerPart.Header == null) continue;
                        int changed = 0;
                        foreach (var paragraph in headerPart.Header.Descendants<Paragraph>())
                            changed += ReplaceInParagraph(paragraph, search, replace, compiledRegex);
                        if (changed > 0) headerPart.Header.Save();
                        count += changed;
                    }
                    foreach (var footerPart in mainPart.FooterParts)
                    {
                        if (footerPart.Footer == null) continue;
                        int changed = 0;
                        foreach (var paragraph in footerPart.Footer.Descendants<Paragraph>())
                            changed += ReplaceInParagraph(paragraph, search, replace, compiledRegex);
                        if (changed > 0) footerPart.Footer.Save();
                        count += changed;
                    }
                }

                mainPart.Document.Save();
                Console.WriteLine($"Replaced {count} occurrence(s) in {output}");
                return true;
            });
        });

        return cmd;
    }

    private static Command CreateFillTableCommand()
    {
        var inputOpt = new Option<string>("--input") { Description = "Input DOCX file", Required = true };
        var outputOpt = new Option<string>("--output") { Description = "Output file path" };
        var tableIndexOpt = new Option<int>("--table-index") { Description = "Zero-based index of the table to fill" };
        tableIndexOpt.DefaultValueFactory = _ => 0;
        var csvOpt = new Option<string>("--csv") { Description = "CSV file with data to fill", Required = true };
        var appendOpt = new Option<bool>("--append") { Description = "Append rows instead of replacing existing data rows" };
        var noHeaderOpt = new Option<bool>("--no-header") { Description = "Treat all CSV lines as data rows instead of skipping the first line" };

        var cmd = new Command("fill-table", "Fill a table with data from CSV")
        {
            inputOpt, outputOpt, tableIndexOpt, csvOpt, appendOpt, noHeaderOpt
        };

        cmd.SetAction((parseResult) =>
        {
            var input = parseResult.GetValue(inputOpt)!;
            var output = parseResult.GetValue(outputOpt) ?? input;
            var tableIndex = parseResult.GetValue(tableIndexOpt);
            var csvPath = parseResult.GetValue(csvOpt)!;
            var append = parseResult.GetValue(appendOpt);
            var noHeader = parseResult.GetValue(noHeaderOpt);

            if (!File.Exists(input))
            {
                Console.Error.WriteLine($"Input file not found: {input}");
                Environment.ExitCode = 1;
                return;
            }
            if (!File.Exists(csvPath))
            {
                Console.Error.WriteLine($"CSV file not found: {csvPath}");
                Environment.ExitCode = 1;
                return;
            }

            List<string[]> csvRows;
            try
            {
                csvRows = ParseCsv(File.ReadAllText(csvPath));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Failed to read CSV file: {ex.Message}");
                Environment.ExitCode = 1;
                return;
            }
            if (csvRows.Count == 0)
            {
                Console.WriteLine("CSV is empty, nothing to fill.");
                return;
            }
            int startIndex = noHeader ? 0 : 1;
            var dataRows = csvRows.Skip(startIndex).Where(r => r.Any(v => !string.IsNullOrWhiteSpace(v))).ToList();
            if (dataRows.Count == 0)
            {
                Console.Error.WriteLine("Warning: CSV contains no data rows; existing table rows left unchanged.");
                return;
            }

            RunWithTempCopy(input, output, targetPath =>
            {
                using var doc = WordprocessingDocument.Open(targetPath, true);
                var mainPart = doc.MainDocumentPart;
                var body = mainPart?.Document?.Body;
                if (mainPart?.Document == null || body == null)
                {
                    Console.Error.WriteLine("No document body found.");
                    Environment.ExitCode = 1;
                    return false;
                }

                var tables = body.Elements<Table>().ToList();
                if (tableIndex < 0 || tableIndex >= tables.Count)
                {
                    Console.Error.WriteLine($"Table index {tableIndex} out of range (found {tables.Count} tables).");
                    Environment.ExitCode = 1;
                    return false;
                }

                var table = tables[tableIndex];

                // Only treat row 1+ as a data-row template; if table has only a header row (row 0),
                // never clone header shading, TableHeader style, or <w:tblHeader/> onto data rows.
                var existingRows = table.Elements<TableRow>().ToList();
                bool hasDataTemplateRow = existingRows.Count > 1;
                TableRow? templateDataRow = hasDataTemplateRow ? existingRows[1] : null;
                TableRow? headerRow = existingRows.FirstOrDefault();

                TableRowProperties? templateTrPr = null;
                if (templateDataRow?.TableRowProperties != null)
                {
                    templateTrPr = (TableRowProperties)templateDataRow.TableRowProperties.CloneNode(true);
                    foreach (var th in templateTrPr.Elements<TableHeader>().ToList())
                        th.Remove();
                    if (!templateTrPr.HasChildren) templateTrPr = null;
                }

                var templateCells = templateDataRow?.Elements<TableCell>().ToList() ?? new List<TableCell>();
                var headerCells = headerRow?.Elements<TableCell>().ToList() ?? new List<TableCell>();

                if (!append)
                {
                    // Remove all rows except the header row
                    for (int i = existingRows.Count - 1; i >= 1; i--)
                        existingRows[i].Remove();
                }

                int rowsAdded = 0;
                foreach (var values in dataRows)
                {
                    var newRow = new TableRow();
                    if (templateTrPr != null)
                        newRow.Append(templateTrPr.CloneNode(true));

                    for (int c = 0; c < values.Length; c++)
                    {
                        var val = values[c];
                        var cell = new TableCell();
                        var para = new Paragraph();
                        RunProperties? templateRunProps = null;

                        if (hasDataTemplateRow && templateCells.Count > 0)
                        {
                            var templateCell = templateCells[Math.Min(c, templateCells.Count - 1)];
                            if (templateCell.TableCellProperties != null)
                            {
                                var tcPr = (TableCellProperties)templateCell.TableCellProperties.CloneNode(true);
                                // Strip merge properties so data rows do not copy unintended spans/merges.
                                foreach (var span in tcPr.Elements<GridSpan>().ToList()) span.Remove();
                                foreach (var hm in tcPr.Elements<HorizontalMerge>().ToList()) hm.Remove();
                                foreach (var vm in tcPr.Elements<VerticalMerge>().ToList()) vm.Remove();
                                if (tcPr.HasChildren) cell.Append(tcPr);
                            }

                            var templatePara = templateCell.Elements<Paragraph>().FirstOrDefault();
                            if (templatePara?.ParagraphProperties != null)
                                para.Append(templatePara.ParagraphProperties.CloneNode(true));
                            templateRunProps = templatePara?.Elements<Run>().FirstOrDefault()?.RunProperties;
                        }
                        else if (headerCells.Count > 0)
                        {
                            // Header-only table: inherit only column width so data rows align without header formatting.
                            var headerCell = headerCells[Math.Min(c, headerCells.Count - 1)];
                            var headerWidth = headerCell.TableCellProperties?.GetFirstChild<TableCellWidth>();
                            if (headerWidth != null)
                                cell.Append(new TableCellProperties(headerWidth.CloneNode(true)));
                        }

                        var textEl = new Text(val);
                        if (val.Length > 0 && (char.IsWhiteSpace(val[0]) || char.IsWhiteSpace(val[^1])))
                            textEl.Space = SpaceProcessingModeValues.Preserve;
                        var run = templateRunProps != null
                            ? new Run(templateRunProps.CloneNode(true), textEl)
                            : new Run(textEl);
                        para.Append(run);

                        cell.Append(para);
                        newRow.Append(cell);
                    }

                    table.Append(newRow);
                    rowsAdded++;
                }

                mainPart.Document.Save();
                Console.WriteLine($"Added {rowsAdded} rows to table {tableIndex} in {output}");
                return true;
            });
        });

        return cmd;
    }

    private static Command CreateInsertParagraphCommand()
    {
        var inputOpt = new Option<string>("--input") { Description = "Input DOCX file", Required = true };
        var outputOpt = new Option<string>("--output") { Description = "Output file path" };
        var textOpt = new Option<string>("--text") { Description = "Paragraph text", Required = true };
        var styleOpt = new Option<string>("--style") { Description = "Paragraph style (e.g. Heading1, Normal)" };
        var afterOpt = new Option<int>("--after-paragraph") { Description = "Insert after this paragraph index (0-based)" };
        afterOpt.DefaultValueFactory = _ => -1; // -1 = append at end

        var cmd = new Command("insert-paragraph", "Insert a new paragraph")
        {
            inputOpt, outputOpt, textOpt, styleOpt, afterOpt
        };

        cmd.SetAction((parseResult) =>
        {
            var input = parseResult.GetValue(inputOpt)!;
            var output = parseResult.GetValue(outputOpt) ?? input;
            var text = parseResult.GetValue(textOpt)!;
            var style = parseResult.GetValue(styleOpt);
            var afterIndex = parseResult.GetValue(afterOpt);

            if (!File.Exists(input))
            {
                Console.Error.WriteLine($"Input file not found: {input}");
                Environment.ExitCode = 1;
                return;
            }
            RunWithTempCopy(input, output, targetPath =>
            {
                using var doc = WordprocessingDocument.Open(targetPath, true);
                var mainPart = doc.MainDocumentPart;
                var body = mainPart?.Document?.Body;
                if (mainPart?.Document == null || body == null)
                {
                    Console.Error.WriteLine("No document body found.");
                    Environment.ExitCode = 1;
                    return false;
                }

                var newPara = new Paragraph();
                if (!string.IsNullOrEmpty(style))
                    newPara.Append(new ParagraphProperties(new ParagraphStyleId { Val = style }));
                var textEl = new Text(text);
                if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])))
                    textEl.Space = SpaceProcessingModeValues.Preserve;
                newPara.Append(new Run(textEl));

                var paragraphs = body.Elements<Paragraph>().ToList();
                if (afterIndex < -1 || afterIndex >= paragraphs.Count)
                {
                    Console.Error.WriteLine($"--after-paragraph index {afterIndex} out of range (valid: -1 for end, or 0..{Math.Max(0, paragraphs.Count - 1)}).");
                    Environment.ExitCode = 1;
                    return false;
                }
                if (afterIndex >= 0)
                {
                    paragraphs[afterIndex].InsertAfterSelf(newPara);
                }
                else
                {
                    // Insert before sectPr if present, otherwise append
                    var sectPr = body.Elements<SectionProperties>().FirstOrDefault();
                    if (sectPr != null)
                        sectPr.InsertBeforeSelf(newPara);
                    else
                        body.Append(newPara);
                }

                mainPart.Document.Save();
                Console.WriteLine($"Inserted paragraph in {output}");
                return true;
            });
        });

        return cmd;
    }

    private static Command CreateUpdateFieldCommand()
    {
        var inputOpt = new Option<string>("--input") { Description = "Input DOCX file", Required = true };
        var outputOpt = new Option<string>("--output") { Description = "Output file path" };
        var fieldNameOpt = new Option<string>("--field") { Description = "Document property field name (e.g. TITLE, AUTHOR)", Required = true };
        var valueOpt = new Option<string>("--value") { Description = "New field value", Required = true };

        var cmd = new Command("update-field", "Update a document property field value")
        {
            inputOpt, outputOpt, fieldNameOpt, valueOpt
        };

        cmd.SetAction((parseResult) =>
        {
            var input = parseResult.GetValue(inputOpt)!;
            var output = parseResult.GetValue(outputOpt) ?? input;
            var fieldName = parseResult.GetValue(fieldNameOpt)!;
            var value = parseResult.GetValue(valueOpt)!;

            if (!File.Exists(input))
            {
                Console.Error.WriteLine($"Input file not found: {input}");
                Environment.ExitCode = 1;
                return;
            }
            var normalizedField = fieldName.ToUpperInvariant();
            if (normalizedField is not ("TITLE" or "AUTHOR" or "SUBJECT" or "KEYWORDS" or "DESCRIPTION" or "CATEGORY"))
            {
                Console.Error.WriteLine($"Unknown field: {fieldName}. Supported: TITLE, AUTHOR, SUBJECT, KEYWORDS, DESCRIPTION, CATEGORY");
                Environment.ExitCode = 1;
                return;
            }

            RunWithTempCopy(input, output, targetPath =>
            {
                using var doc = WordprocessingDocument.Open(targetPath, true);

                var props = doc.PackageProperties;
                switch (normalizedField)
                {
                    case "TITLE": props.Title = value; break;
                    case "AUTHOR": props.Creator = value; break;
                    case "SUBJECT": props.Subject = value; break;
                    case "KEYWORDS": props.Keywords = value; break;
                    case "DESCRIPTION": props.Description = value; break;
                    case "CATEGORY": props.Category = value; break;
                }

                // Ensure Word refreshes document-property fields on open at the exact CT_Settings slot.
                if (doc.MainDocumentPart is { } mp)
                {
                    var settingsPart = mp.DocumentSettingsPart ?? mp.AddNewPart<DocumentSettingsPart>();
                    settingsPart.Settings ??= new Settings();
                    if (settingsPart.Settings.GetFirstChild<UpdateFieldsOnOpen>() == null)
                    {
                        ElementOrder.InsertSettingsChild(settingsPart.Settings, new UpdateFieldsOnOpen { Val = true });
                        settingsPart.Settings.Save();
                    }
                }

                Console.WriteLine($"Updated {fieldName} to \"{value}\" in {output}");
                return true;
            });
        });

        return cmd;
    }

    private static Command CreateListPlaceholdersCommand()
    {
        var inputOpt = new Option<string>("--input") { Description = "Input DOCX file", Required = true };
        var patternOpt = new Option<string>("--pattern") { Description = "Placeholder pattern (regex)" };
        patternOpt.DefaultValueFactory = _ => @"\{\{(\w+)\}\}"; // {{PLACEHOLDER}}
        var headersFootersOpt = new Option<bool>("--include-headers-footers") { Description = "Also scan headers and footers" };

        var cmd = new Command("list-placeholders", "List all placeholders found in the document")
        {
            inputOpt, patternOpt, headersFootersOpt
        };

        cmd.SetAction((parseResult) =>
        {
            var input = parseResult.GetValue(inputOpt)!;
            var pattern = parseResult.GetValue(patternOpt)!;
            var includeHeadersFooters = parseResult.GetValue(headersFootersOpt);

            if (!File.Exists(input))
            {
                Console.Error.WriteLine($"Input file not found: {input}");
                Environment.ExitCode = 1;
                return;
            }

            if (!TryCompileRegex(pattern, out var regex))
                return;

            try
            {
                using var doc = WordprocessingDocument.Open(input, false);
                var mainPart = doc.MainDocumentPart;
                var body = mainPart?.Document?.Body;
                if (mainPart == null || body == null) { Console.Error.WriteLine("No document body found."); Environment.ExitCode = 1; return; }

                var placeholders = new HashSet<string>();

                IEnumerable<Paragraph> allParagraphs = body.Descendants<Paragraph>();
                if (includeHeadersFooters)
                {
                    foreach (var hp in mainPart.HeaderParts)
                        if (hp.Header != null) allParagraphs = allParagraphs.Concat(hp.Header.Descendants<Paragraph>());
                    foreach (var fp in mainPart.FooterParts)
                        if (fp.Footer != null) allParagraphs = allParagraphs.Concat(fp.Footer.Descendants<Paragraph>());
                }

                // Scan the same contiguous pure-text segments used by fill-placeholders (transparently skipping w:proofErr).
                foreach (var paragraph in allParagraphs)
                {
                    foreach (var segment in CollectContiguousTextRunSegments(paragraph))
                    {
                        var fullText = string.Concat(segment.SelectMany(r => r.Elements<Text>().Select(t => t.Text)));
                        foreach (Match match in regex!.Matches(fullText))
                        {
                            placeholders.Add(match.Value);
                        }
                    }
                }

                if (placeholders.Count == 0)
                {
                    Console.WriteLine("No placeholders found.");
                    return;
                }

                Console.WriteLine($"Found {placeholders.Count} unique placeholder(s):");
                foreach (var p in placeholders.OrderBy(x => x))
                    Console.WriteLine($"  {p}");
            }
            catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or XmlException or IOException or UnauthorizedAccessException or RegexMatchTimeoutException)
            {
                Console.Error.WriteLine($"Failed to read DOCX: {ex.Message}");
                Environment.ExitCode = 1;
            }
        });

        return cmd;
    }

    private static Command CreateFillPlaceholdersCommand()
    {
        var inputOpt = new Option<string>("--input") { Description = "Input DOCX file", Required = true };
        var outputOpt = new Option<string>("--output") { Description = "Output file path" };
        var mappingOpt = new Option<string>("--mapping") { Description = "JSON file mapping placeholder names to values", Required = true };
        var patternOpt = new Option<string>("--pattern") { Description = "Placeholder pattern with capture group for the name" };
        patternOpt.DefaultValueFactory = _ => @"\{\{(\w+)\}\}";
        var headersFootersOpt = new Option<bool>("--include-headers-footers") { Description = "Also fill placeholders inside headers and footers" };

        var cmd = new Command("fill-placeholders", "Replace placeholders with values from a mapping file")
        {
            inputOpt, outputOpt, mappingOpt, patternOpt, headersFootersOpt
        };

        cmd.SetAction((parseResult) =>
        {
            var input = parseResult.GetValue(inputOpt)!;
            var output = parseResult.GetValue(outputOpt) ?? input;
            var mappingPath = parseResult.GetValue(mappingOpt)!;
            var pattern = parseResult.GetValue(patternOpt)!;
            var includeHeadersFooters = parseResult.GetValue(headersFootersOpt);

            if (!File.Exists(input)) { Console.Error.WriteLine($"Input file not found: {input}"); Environment.ExitCode = 1; return; }
            if (!File.Exists(mappingPath)) { Console.Error.WriteLine($"Mapping file not found: {mappingPath}"); Environment.ExitCode = 1; return; }

            Dictionary<string, string> mapping;
            try
            {
                var mappingJson = File.ReadAllText(mappingPath);
                mapping = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(mappingJson) ?? [];
            }
            catch (System.Text.Json.JsonException ex)
            {
                Console.Error.WriteLine($"Invalid mapping JSON: {ex.Message}");
                Environment.ExitCode = 1;
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Failed to read mapping file: {ex.Message}");
                Environment.ExitCode = 1;
                return;
            }

            if (!TryCompileRegex(pattern, out var regex))
                return;

            RunWithTempCopy(input, output, targetPath =>
            {
                using var doc = WordprocessingDocument.Open(targetPath, true);
                var mainPart = doc.MainDocumentPart;
                var body = mainPart?.Document?.Body;
                if (mainPart?.Document == null || body == null)
                {
                    Console.Error.WriteLine("No document body found.");
                    Environment.ExitCode = 1;
                    return false;
                }

                int totalReplacements = 0;

                int FillContainer(OpenXmlElement root)
                {
                    int replaced = 0;
                    foreach (var paragraph in root.Descendants<Paragraph>())
                    {
                        replaced += ReplacePlaceholdersInParagraph(paragraph, regex!, mapping);
                    }
                    return replaced;
                }

                totalReplacements += FillContainer(body);

                if (includeHeadersFooters)
                {
                    foreach (var headerPart in mainPart.HeaderParts)
                    {
                        if (headerPart.Header == null) continue;
                        int changed = FillContainer(headerPart.Header);
                        if (changed > 0) headerPart.Header.Save();
                        totalReplacements += changed;
                    }
                    foreach (var footerPart in mainPart.FooterParts)
                    {
                        if (footerPart.Footer == null) continue;
                        int changed = FillContainer(footerPart.Footer);
                        if (changed > 0) footerPart.Footer.Save();
                        totalReplacements += changed;
                    }
                }

                mainPart.Document.Save();
                Console.WriteLine($"Filled {totalReplacements} placeholder(s) in {output}");
                return true;
            });
        });

        return cmd;
    }

    private static bool TryCompileRegex(string pattern, out Regex? regex)
    {
        try
        {
            regex = new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(5));
            return true;
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine($"Invalid regex pattern '{pattern}': {ex.Message}");
            Environment.ExitCode = 1;
            regex = null;
            return false;
        }
    }

    private static void RunWithTempCopy(string input, string output, Func<string, bool> action)
    {
        var fullInput = Path.GetFullPath(input);
        var fullOutput = Path.GetFullPath(output);
        var tempPath = Path.Combine(Path.GetTempPath(), $"minimax-docx-{Guid.NewGuid():N}.docx");
        try
        {
            File.Copy(fullInput, tempPath, overwrite: true);
            if (!action(tempPath))
                return;

            var outputDir = Path.GetDirectoryName(fullOutput);
            if (!string.IsNullOrEmpty(outputDir))
                Directory.CreateDirectory(outputDir);
            File.Copy(tempPath, fullOutput, overwrite: true);
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or XmlException or IOException or UnauthorizedAccessException or RegexMatchTimeoutException)
        {
            Console.Error.WriteLine($"Failed to edit DOCX: {ex.Message}");
            Environment.ExitCode = 1;
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    /// <summary>
    /// Collects maximal contiguous sequences of pure-text Run elements within a paragraph
    /// (plus inside Hyperlink / SdtContentRun wrappers). Treats zero-width spell/grammar
    /// markers (<c>w:proofErr</c>) as transparent so Word proofing splits never break
    /// matching, while still stopping at bookmarks, comment ranges, tracked changes,
    /// breaks, tabs, drawings, and fields.
    /// </summary>
    private static List<List<Run>> CollectContiguousTextRunSegments(Paragraph paragraph)
    {
        var segments = new List<List<Run>>();

        void ScanContainer(OpenXmlElement container)
        {
            List<Run>? current = null;
            foreach (var child in container.ChildElements)
            {
                if (child is Run run && IsPureTextRun(run))
                {
                    current ??= new List<Run>();
                    current.Add(run);
                }
                else if (child is ProofError)
                {
                    // Transparent Word spell/grammar marker — do not break contiguous text segment.
                    continue;
                }
                else if (child is Run markerRun && IsPageBreakOnlyRun(markerRun))
                {
                    // Transparent Word layout marker run — do not break contiguous text segment.
                    continue;
                }
                else
                {
                    if (current != null)
                    {
                        segments.Add(current);
                        current = null;
                    }

                    if (child is Hyperlink or SdtContentRun)
                    {
                        ScanContainer(child);
                    }
                    else if (child is SdtRun sdtRun && sdtRun.SdtContentRun != null)
                    {
                        ScanContainer(sdtRun.SdtContentRun);
                    }
                }
            }
            if (current != null)
                segments.Add(current);
        }

        ScanContainer(paragraph);
        return segments;
    }

    private static bool IsPureTextRun(Run run)
    {
        bool hasText = false;
        foreach (var child in run.ChildElements)
        {
            if (child is RunProperties) continue;
            if (child is Text) { hasText = true; continue; }
            if (child is LastRenderedPageBreak) continue;
            return false;
        }
        return hasText;
    }

    private static bool IsPageBreakOnlyRun(Run run)
    {
        bool hasMarker = false;
        foreach (var child in run.ChildElements)
        {
            if (child is RunProperties) continue;
            if (child is LastRenderedPageBreak) { hasMarker = true; continue; }
            return false;
        }
        return hasMarker;
    }

    private readonly record struct TextSpan(Run Run, Text TextElement, int Start, int End);

    /// <summary>
    /// Builds character-offset spans across a contiguous pure-text segment and applies
    /// replacements strictly back-to-front in place, preserving each non-overlapping run's
    /// formatting and never mis-firing on regex boundary assertions (^, $, \b).
    /// </summary>
    private static void ApplySpanReplacements(
        List<Run> segment,
        List<(int Start, int Length, string Replacement)> edits)
    {
        if (edits.Count == 0) return;

        var spans = new List<TextSpan>();
        int pos = 0;
        foreach (var run in segment)
        {
            foreach (var t in run.Elements<Text>())
            {
                var len = t.Text.Length;
                spans.Add(new TextSpan(run, t, pos, pos + len));
                pos += len;
            }
        }

        static void SetTextPreservingWhitespace(Text el, string value)
        {
            el.Text = value;
            if (value.Length > 0 && (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1])))
                el.Space = SpaceProcessingModeValues.Preserve;
        }

        // Apply from end to start so earlier match offsets stay exact.
        for (int e = edits.Count - 1; e >= 0; e--)
        {
            var (start, length, replacement) = edits[e];
            var end = start + length;

            int firstIdx = -1;
            int lastIdx = -1;
            for (int i = 0; i < spans.Count; i++)
            {
                var sp = spans[i];
                if (length == 0)
                {
                    if (sp.Start <= start && start <= sp.End)
                    {
                        firstIdx = lastIdx = i;
                        break;
                    }
                }
                else if (sp.End > start && sp.Start < end)
                {
                    if (firstIdx < 0) firstIdx = i;
                    lastIdx = i;
                }
            }
            if (firstIdx < 0) continue;

            if (firstIdx == lastIdx)
            {
                var sp = spans[firstIdx];
                var cur = sp.TextElement.Text;
                var localStart = Math.Clamp(start - sp.Start, 0, cur.Length);
                var localEnd = Math.Clamp(end - sp.Start, localStart, cur.Length);
                var updated = string.Concat(cur.AsSpan(0, localStart), replacement, cur.AsSpan(localEnd));
                SetTextPreservingWhitespace(sp.TextElement, updated);
                spans[firstIdx] = sp with { End = sp.Start + updated.Length };
                continue;
            }

            var first = spans[firstIdx];
            var last = spans[lastIdx];
            var firstText = first.TextElement.Text;
            var lastText = last.TextElement.Text;
            var prefixLen = Math.Clamp(start - first.Start, 0, firstText.Length);
            var suffixStart = Math.Clamp(end - last.Start, 0, lastText.Length);

            var newFirst = string.Concat(firstText.AsSpan(0, prefixLen), replacement);
            var newLast = lastText[suffixStart..];

            SetTextPreservingWhitespace(first.TextElement, newFirst);
            spans[firstIdx] = first with { End = first.Start + newFirst.Length };

            for (int i = firstIdx + 1; i < lastIdx; i++)
            {
                var mid = spans[i];
                if (mid.TextElement.Parent != null)
                    mid.TextElement.Remove();
                if (mid.Run.Parent != null && !mid.Run.Elements().Any(el => el is not RunProperties))
                    mid.Run.Remove();
            }

            if (newLast.Length == 0)
            {
                if (last.TextElement.Parent != null)
                    last.TextElement.Remove();
                if (last.Run.Parent != null && !last.Run.Elements().Any(el => el is not RunProperties))
                    last.Run.Remove();
                spans.RemoveRange(firstIdx + 1, lastIdx - firstIdx);
            }
            else
            {
                SetTextPreservingWhitespace(last.TextElement, newLast);
                spans[lastIdx] = last with { Start = last.Start + suffixStart, End = last.End };
                if (lastIdx - firstIdx - 1 > 0)
                    spans.RemoveRange(firstIdx + 1, lastIdx - firstIdx - 1);
            }

            // Recompute offsets for spans after firstIdx if needed for subsequent earlier edits (only earlier spans remain untouched).
            if (firstIdx + 1 < spans.Count)
            {
                int running = spans[firstIdx].End;
                for (int i = firstIdx + 1; i < spans.Count; i++)
                {
                    var len = spans[i].TextElement.Text.Length;
                    spans[i] = spans[i] with { Start = running, End = running + len };
                    running += len;
                }
            }
        }
    }

    private static int ReplacePlaceholdersInParagraph(
        Paragraph paragraph, Regex pattern, Dictionary<string, string> mapping)
    {
        int total = 0;

        foreach (var segment in CollectContiguousTextRunSegments(paragraph))
        {
            var fullText = string.Concat(segment.SelectMany(r => r.Elements<Text>().Select(t => t.Text)));
            if (string.IsNullOrEmpty(fullText)) continue;

            var edits = new List<(int Start, int Length, string Replacement)>();
            foreach (Match m in pattern.Matches(fullText))
            {
                var key = m.Groups.Count > 1 ? m.Groups[1].Value : m.Value;
                if (mapping.TryGetValue(key, out var val))
                    edits.Add((m.Index, m.Length, val));
            }
            if (edits.Count == 0) continue;

            ApplySpanReplacements(segment, edits);
            total += edits.Count;
        }

        return total;
    }

    /// <summary>
    /// Replaces text within a paragraph while preserving run formatting and never crossing
    /// hyperlinks, bookmarks, comment ranges, breaks, tabs, or drawings.
    /// </summary>
    private static int ReplaceInParagraph(Paragraph paragraph, string search, string replace, Regex? regex)
    {
        if (string.IsNullOrEmpty(search)) return 0;

        int count = 0;

        foreach (var segment in CollectContiguousTextRunSegments(paragraph))
        {
            var fullText = string.Concat(segment.SelectMany(r => r.Elements<Text>().Select(t => t.Text)));
            if (string.IsNullOrEmpty(fullText)) continue;

            var edits = new List<(int Start, int Length, string Replacement)>();
            if (regex == null)
            {
                int idx = 0;
                while ((idx = fullText.IndexOf(search, idx, StringComparison.Ordinal)) != -1)
                {
                    edits.Add((idx, search.Length, replace));
                    idx += search.Length;
                }
            }
            else
            {
                foreach (Match m in regex.Matches(fullText))
                    edits.Add((m.Index, m.Length, m.Result(replace)));
            }

            if (edits.Count == 0) continue;

            ApplySpanReplacements(segment, edits);
            count += edits.Count;
        }

        return count;
    }

    private static List<string[]> ParseCsv(string content)
    {
        // RFC 4180 parser handling quoted fields with embedded commas, escaped quotes (""), and newlines.
        var rows = new List<string[]>();
        var currentRow = new List<string>();
        var currentField = new System.Text.StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < content.Length; i++)
        {
            char c = content[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        currentField.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    currentField.Append(c);
                }
            }
            else if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == ',')
            {
                currentRow.Add(currentField.ToString());
                currentField.Clear();
            }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < content.Length && content[i + 1] == '\n')
                    i++;
                currentRow.Add(currentField.ToString());
                currentField.Clear();
                if (currentRow.Count > 1 || currentRow[0].Length > 0)
                    rows.Add(currentRow.ToArray());
                currentRow.Clear();
            }
            else
            {
                currentField.Append(c);
            }
        }

        if (currentField.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(currentField.ToString());
            rows.Add(currentRow.ToArray());
        }

        return rows;
    }
}
