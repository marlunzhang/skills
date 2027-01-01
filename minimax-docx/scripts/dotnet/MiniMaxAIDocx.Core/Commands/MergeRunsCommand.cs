using System.CommandLine;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using MiniMaxAIDocx.Core.OpenXml;

namespace MiniMaxAIDocx.Core.Commands;

public static class MergeRunsCommand
{
    private static bool IsTargetWordPart(string fullName)
    {
        if (!fullName.StartsWith("word/", StringComparison.OrdinalIgnoreCase) ||
            !fullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            return false;
        var file = fullName[5..];
        if (file.Contains('/')) return false;
        return file.Equals("document.xml", StringComparison.OrdinalIgnoreCase)
            || file.StartsWith("header", StringComparison.OrdinalIgnoreCase)
            || file.StartsWith("footer", StringComparison.OrdinalIgnoreCase)
            || file.Equals("footnotes.xml", StringComparison.OrdinalIgnoreCase)
            || file.Equals("endnotes.xml", StringComparison.OrdinalIgnoreCase)
            || file.Equals("comments.xml", StringComparison.OrdinalIgnoreCase);
    }

    public static Command Create()
    {
        var inputOption = new Option<string>("--input") { Description = "DOCX file to optimize", Required = true };
        var outputOption = new Option<string>("--output") { Description = "Output path (default: overwrite input)" };
        var dryRunOption = new Option<bool>("--dry-run") { Description = "Report without modifying" };

        var cmd = new Command("merge-runs", "Merge strictly adjacent runs with identical formatting")
        {
            inputOption, outputOption, dryRunOption
        };

        cmd.SetAction((parseResult) =>
        {
            var input = parseResult.GetValue(inputOption)!;
            var output = parseResult.GetValue(outputOption) ?? input;
            var dryRun = parseResult.GetValue(dryRunOption);

            if (!File.Exists(input))
            {
                Console.Error.WriteLine($"File not found: {input}");
                Environment.ExitCode = 1;
                return;
            }

            if (dryRun)
            {
                try
                {
                    using var zip = ZipFile.OpenRead(input);
                    var entry = zip.GetEntry("word/document.xml");
                    if (entry == null)
                    {
                        Console.Error.WriteLine("Not a valid DOCX: missing word/document.xml");
                        Environment.ExitCode = 1;
                        return;
                    }

                    int originalRuns = 0, mergedRuns = 0;
                    foreach (var partEntry in zip.Entries.Where(e => IsTargetWordPart(e.FullName)).ToList())
                    {
                        XDocument partDoc;
                        using (var stream = partEntry.Open())
                            partDoc = XDocument.Load(stream);
                        var partResult = RunMerger.MergeRuns(partDoc);
                        originalRuns += partResult.OriginalRunCount;
                        mergedRuns += partResult.MergedRunCount;
                    }
                    var reduction = originalRuns > 0
                        ? (originalRuns - mergedRuns) * 100.0 / originalRuns
                        : 0;
                    Console.WriteLine($"Original runs: {originalRuns}");
                    Console.WriteLine($"After merge:   {mergedRuns}");
                    Console.WriteLine($"Reduction:     {reduction:F1}%");
                }
                catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"Not a valid DOCX: {ex.Message}");
                    Environment.ExitCode = 1;
                }
                return;
            }

            var tempPath = Path.GetTempFileName();
            try
            {
                File.Copy(input, tempPath, true);

                int originalRuns = 0, mergedRuns = 0;
                bool changed;
                using (var zip = ZipFile.Open(tempPath, ZipArchiveMode.Update))
                {
                    if (zip.GetEntry("word/document.xml") == null)
                    {
                        Console.Error.WriteLine("Not a valid DOCX: missing word/document.xml");
                        Environment.ExitCode = 1;
                        return;
                    }

                    var targetNames = zip.Entries
                        .Where(e => IsTargetWordPart(e.FullName))
                        .Select(e => e.FullName)
                        .ToList();
                    changed = false;
                    foreach (var entryName in targetNames)
                    {
                        var entry = zip.GetEntry(entryName);
                        if (entry == null) continue;

                        XDocument doc;
                        using (var stream = entry.Open())
                            doc = XDocument.Load(stream);

                        var mergeResult = RunMerger.MergeRuns(doc);
                        originalRuns += mergeResult.OriginalRunCount;
                        mergedRuns += mergeResult.MergedRunCount;

                        if (mergeResult.MergedRunCount < mergeResult.OriginalRunCount)
                        {
                            changed = true;
                            entry.Delete();
                            var newEntry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                            using var outStream = newEntry.Open();
                            using var writer = XmlWriter.Create(outStream, new XmlWriterSettings
                            {
                                Encoding = new UTF8Encoding(false),
                                Indent = false,
                                OmitXmlDeclaration = false
                            });
                            doc.Save(writer);
                        }
                    }
                }

                var reduction = originalRuns > 0
                    ? (originalRuns - mergedRuns) * 100.0 / originalRuns
                    : 0;

                var fullInput = Path.GetFullPath(input);
                var fullOutput = Path.GetFullPath(output);
                var pathCmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (changed || !string.Equals(fullInput, fullOutput, pathCmp))
                {
                    var outputDir = Path.GetDirectoryName(fullOutput);
                    if (!string.IsNullOrEmpty(outputDir))
                        Directory.CreateDirectory(outputDir);
                    File.Copy(changed ? tempPath : fullInput, fullOutput, true);
                }

                Console.WriteLine($"Original runs: {originalRuns}");
                Console.WriteLine($"After merge:   {mergedRuns}");
                Console.WriteLine($"Reduction:     {reduction:F1}%");
                Console.WriteLine($"Written to:    {output}");
            }
            catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Not a valid DOCX: {ex.Message}");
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
}
