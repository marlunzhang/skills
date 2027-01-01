using System.CommandLine;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using MiniMaxAIDocx.Core.OpenXml;

namespace MiniMaxAIDocx.Core.Commands;

public static class FixOrderCommand
{
    private static bool IsTargetWordprocessingPart(string fullName)
    {
        if (!fullName.StartsWith("word/", StringComparison.OrdinalIgnoreCase) ||
            !fullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            return false;

        var file = fullName[5..];
        if (file.Contains('/')) return false;

        return file.Equals("document.xml", StringComparison.OrdinalIgnoreCase)
            || (file.StartsWith("styles", StringComparison.OrdinalIgnoreCase)
                && !file.Equals("stylesWithEffects.xml", StringComparison.OrdinalIgnoreCase))
            || file.Equals("settings.xml", StringComparison.OrdinalIgnoreCase)
            || file.Equals("footnotes.xml", StringComparison.OrdinalIgnoreCase)
            || file.Equals("endnotes.xml", StringComparison.OrdinalIgnoreCase)
            || file.Equals("comments.xml", StringComparison.OrdinalIgnoreCase)
            || file.StartsWith("header", StringComparison.OrdinalIgnoreCase)
            || file.StartsWith("footer", StringComparison.OrdinalIgnoreCase);
    }

    public static Command Create()
    {
        var inputOption = new Option<string>("--input") { Description = "DOCX file to fix", Required = true };
        var outputOption = new Option<string>("--output") { Description = "Output path (default: overwrite input)" };
        var backupOption = new Option<bool>("--backup") { Description = "Create .bak before modifying", DefaultValueFactory = (_) => true };

        var cmd = new Command("fix-order", "Fix OpenXML element ordering per ISO 29500")
        {
            inputOption, outputOption, backupOption
        };

        cmd.SetAction((parseResult) =>
        {
            var input = parseResult.GetValue(inputOption)!;
            var output = parseResult.GetValue(outputOption) ?? input;
            var backup = parseResult.GetValue(backupOption);

            if (!File.Exists(input))
            {
                Console.Error.WriteLine($"File not found: {input}");
                Environment.ExitCode = 1;
                return;
            }

            var fullInput = Path.GetFullPath(input);
            var fullOutput = Path.GetFullPath(output);
            var pathComparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            var sameFile = string.Equals(fullInput, fullOutput, pathComparison);

            var tempPath = Path.GetTempFileName();
            try
            {
                File.Copy(fullInput, tempPath, true);

                int reorderedCount = 0;
                using (var zip = ZipFile.Open(tempPath, ZipArchiveMode.Update))
                {
                    if (zip.GetEntry("word/document.xml") == null)
                    {
                        Console.Error.WriteLine("Not a valid DOCX");
                        Environment.ExitCode = 1;
                        return;
                    }

                    var targetEntryNames = zip.Entries
                        .Where(e => IsTargetWordprocessingPart(e.FullName))
                        .Select(e => e.FullName)
                        .ToList();

                    foreach (var entryName in targetEntryNames)
                    {
                        var entry = zip.GetEntry(entryName);
                        if (entry == null) continue;

                        XDocument doc;
                        using (var stream = entry.Open())
                            doc = XDocument.Load(stream);

                        int partChanges = 0;
                        foreach (var element in doc.Descendants().Where(ElementOrder.IsManagedParent).ToList())
                        {
                            if (ElementOrder.ReorderChildren(element))
                                partChanges++;
                        }

                        if (partChanges > 0)
                        {
                            reorderedCount += partChanges;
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

                if (backup && sameFile)
                    File.Copy(fullInput, fullInput + ".bak", true);

                var outputDir = Path.GetDirectoryName(fullOutput);
                if (!string.IsNullOrEmpty(outputDir))
                    Directory.CreateDirectory(outputDir);

                File.Copy(tempPath, fullOutput, true);

                Console.WriteLine($"Reordered {reorderedCount} element group(s)");
                Console.WriteLine($"Written to: {output}");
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
