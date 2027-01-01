using System.IO.Compression;
using System.Xml;
using System.Xml.Schema;

namespace MiniMaxAIDocx.Core.Validation;

public class XsdValidator
{
    public ValidationResult Validate(string docxPath, string xsdPath)
    {
        var result = new ValidationResult();

        if (!File.Exists(docxPath))
        {
            result.Errors.Add(new ValidationError { Message = $"DOCX file not found: {docxPath}", Severity = "Error" });
            return result;
        }
        if (!File.Exists(xsdPath))
        {
            result.Errors.Add(new ValidationError { Message = $"XSD schema file not found: {xsdPath}", Severity = "Error" });
            return result;
        }

        string xmlContent;
        try
        {
            using var zip = ZipFile.OpenRead(docxPath);
            var entry = zip.GetEntry("word/document.xml");
            if (entry == null)
            {
                result.Errors.Add(new ValidationError { Message = "DOCX does not contain word/document.xml", Severity = "Error" });
                return result;
            }

            using var stream = entry.Open();
            using var reader = new StreamReader(stream);
            xmlContent = reader.ReadToEnd();
        }
        catch (Exception ex)
        {
            result.Errors.Add(new ValidationError { Message = $"Cannot open DOCX for XSD validation: {ex.Message}", Severity = "Error" });
            return result;
        }

        return ValidateXml(xmlContent, xsdPath);
    }

    public ValidationResult ValidateXml(string xmlContent, string xsdPath)
    {
        var result = new ValidationResult();
        if (!File.Exists(xsdPath))
        {
            result.Errors.Add(new ValidationError { Message = $"XSD schema file not found: {xsdPath}", Severity = "Error" });
            return result;
        }

        var settings = new XmlReaderSettings();

        settings.ValidationType = ValidationType.Schema;
        settings.ValidationFlags |= XmlSchemaValidationFlags.ReportValidationWarnings;

        settings.ValidationEventHandler += (sender, e) =>
        {
            var error = new ValidationError
            {
                LineNumber = e.Exception?.LineNumber ?? 0,
                LinePosition = e.Exception?.LinePosition ?? 0,
                Message = e.Message,
                Severity = e.Severity == XmlSeverityType.Warning ? "Warning" : "Error"
            };

            if (e.Severity == XmlSeverityType.Warning)
                result.Warnings.Add(error);
            else
                result.Errors.Add(error);
        };

        try
        {
            var fullXsdPath = Path.GetFullPath(xsdPath);
            var schemaSet = new XmlSchemaSet();
            var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var readerSettings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };

            // Resolve xs:import / xs:include schemaLocation recursively relative to the
            // schema file, independent of the schema's file name or working directory.
            void LoadSchema(string path)
            {
                var fullPath = Path.GetFullPath(path);
                if (!loadedPaths.Add(fullPath)) return;

                XmlSchema schema;
                using (var fs = File.OpenRead(fullPath))
                using (var xr = XmlReader.Create(fs, readerSettings))
                {
                    schema = XmlSchema.Read(xr, null)
                        ?? throw new XmlSchemaException($"Unable to read XSD schema: {fullPath}");
                }

                var schemaDir = Path.GetDirectoryName(fullPath) ?? "";
                foreach (var external in schema.Includes.OfType<XmlSchemaExternal>())
                {
                    var location = external.SchemaLocation;
                    if (string.IsNullOrWhiteSpace(location)) continue;
                    if (Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.IsFile)
                        location = uri.LocalPath;
                    var dependencyPath = Path.IsPathRooted(location)
                        ? location
                        : Path.Combine(schemaDir, location);
                    if (File.Exists(dependencyPath))
                        LoadSchema(dependencyPath);
                }

                schemaSet.Add(schema);
            }

            LoadSchema(fullXsdPath);
            schemaSet.Compile();
            settings.Schemas = schemaSet;

            using var stringReader = new StringReader(xmlContent);
            using var xmlReader = XmlReader.Create(stringReader, settings);
            while (xmlReader.Read()) { }
        }
        catch (XmlException ex)
        {
            result.Errors.Add(new ValidationError
            {
                LineNumber = ex.LineNumber,
                LinePosition = ex.LinePosition,
                Message = $"XML parse error: {ex.Message}",
                Severity = "Error"
            });
        }
        catch (XmlSchemaException ex)
        {
            result.Errors.Add(new ValidationError
            {
                Message = $"Schema validation error: {ex.Message}",
                Severity = "Error"
            });
        }
        catch (IOException ex)
        {
            result.Errors.Add(new ValidationError
            {
                Message = $"Schema I/O error: {ex.Message}",
                Severity = "Error"
            });
        }

        return result;
    }
}
