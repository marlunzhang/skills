namespace MiniMaxAIDocx.Core.Typography;

public record FontConfig(
    string BodyFont,
    string HeadingFont,
    double BodySize,
    double Heading1Size,
    double Heading2Size,
    double Heading3Size,
    double Heading4Size,
    double Heading5Size,
    double Heading6Size,
    double LineSpacing,
    string BodyEastAsia = "SimSun",
    string HeadingEastAsia = "Microsoft YaHei",
    string HeadingColor = "2F5496");

/// <summary>
/// Default font configurations by document type.
/// </summary>
public static class FontDefaults
{
    public static FontConfig Report => new("Calibri", "Calibri Light", 11.0, 26.0, 20.0, 16.0, 14.0, 12.0, 11.0, 1.15,
        BodyEastAsia: "SimSun", HeadingEastAsia: "Microsoft YaHei", HeadingColor: "2F5496");
    public static FontConfig Letter => new("Calibri", "Calibri", 11.0, 16.0, 14.0, 12.0, 11.0, 11.0, 11.0, 1.0,
        BodyEastAsia: "SimSun", HeadingEastAsia: "SimSun", HeadingColor: "000000");
    public static FontConfig Memo => new("Arial", "Arial", 11.0, 16.0, 14.0, 12.0, 11.0, 11.0, 11.0, 1.15,
        BodyEastAsia: "SimSun", HeadingEastAsia: "Microsoft YaHei", HeadingColor: "000000");
    public static FontConfig Academic => new("Times New Roman", "Times New Roman", 12.0, 16.0, 14.0, 13.0, 12.0, 12.0, 12.0, 2.0,
        BodyEastAsia: "SimSun", HeadingEastAsia: "SimSun", HeadingColor: "000000");
}
