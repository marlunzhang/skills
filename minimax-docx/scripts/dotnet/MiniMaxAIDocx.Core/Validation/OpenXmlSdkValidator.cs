using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace MiniMaxAIDocx.Core.Validation;

/// <summary>
/// Validates all XML parts in a DOCX package using OpenXML SDK's official
/// OpenXmlValidator (strict ISO 29500 element ordering and multi-part checks).
/// </summary>
public class OpenXmlSdkValidator
{
    public static bool TryParseVersion(string value, out FileFormatVersions version)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "2007":
            case "office2007":
                version = FileFormatVersions.Office2007;
                return true;
            case "2010":
            case "office2010":
                version = FileFormatVersions.Office2010;
                return true;
            case "2013":
            case "office2013":
                version = FileFormatVersions.Office2013;
                return true;
            case "2016":
            case "office2016":
                version = FileFormatVersions.Office2016;
                return true;
            case "2019":
            case "office2019":
                version = FileFormatVersions.Office2019;
                return true;
            case "2021":
            case "office2021":
                version = FileFormatVersions.Office2021;
                return true;
            case "365":
            case "microsoft365":
            case "m365":
                version = FileFormatVersions.Microsoft365;
                return true;
            default:
                version = FileFormatVersions.None;
                return false;
        }
    }

    public ValidationResult Validate(string docxPath, FileFormatVersions version = FileFormatVersions.Office2019)
    {
        var result = new ValidationResult();
        var validator = new OpenXmlValidator(version);

        try
        {
            using var doc = WordprocessingDocument.Open(docxPath, false);
            foreach (var info in validator.Validate(doc))
            {
                var partUri = info.Part?.Uri?.ToString() ?? "";
                var xpath = info.Path?.XPath ?? "";
                var location = string.IsNullOrEmpty(xpath) ? partUri : $"{partUri} {xpath}";
                var message = string.IsNullOrEmpty(location)
                    ? $"[{info.ErrorType}] {info.Description}"
                    : $"[{info.ErrorType}] {location}: {info.Description}";

                result.Errors.Add(new ValidationError
                {
                    Element = xpath,
                    Message = message,
                    Severity = "Error"
                });
            }
        }
        catch (Exception ex)
        {
            result.Errors.Add(new ValidationError
            {
                Message = $"OpenXML validation error: {ex.Message}",
                Severity = "Error"
            });
        }

        return result;
    }
}
