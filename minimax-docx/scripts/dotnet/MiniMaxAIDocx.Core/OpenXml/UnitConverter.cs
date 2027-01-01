namespace MiniMaxAIDocx.Core.OpenXml;

/// <summary>
/// Conversion utilities between OpenXML measurement units (DXA, EMU, points, half-points).
/// </summary>
public static class UnitConverter
{
    // 1 inch = 1440 DXA = 914400 EMU = 72 pt = 144 half-pt

    public static int InchesToDxa(double inches) => (int)Math.Round(inches * 1440.0);
    public static int CmToDxa(double cm) => (int)Math.Round(cm * 1440.0 / 2.54);
    public static int PtToDxa(double pt) => (int)Math.Round(pt * 20.0);
    public static long InchesToEmu(double inches) => (long)Math.Round(inches * 914400.0);
    public static long CmToEmu(double cm) => (long)Math.Round(cm * 360000.0);
    public static int PtToHalfPt(double pt) => (int)Math.Round(pt * 2.0);
    public static string FontSizeToSz(double ptSize) => ((int)Math.Round(ptSize * 2.0)).ToString();

    public static double DxaToInches(int dxa) => dxa / 1440.0;
    public static double DxaToCm(int dxa) => dxa * 2.54 / 1440.0;
    public static double DxaToPt(int dxa) => dxa / 20.0;
    public static double EmuToInches(long emu) => emu / 914400.0;
    public static double EmuToCm(long emu) => emu / 360000.0;
}
