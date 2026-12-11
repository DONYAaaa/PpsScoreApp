using PpsScoreApp.Domain;

namespace PpsScoreApp.Services;

/// <summary>
/// Лимиты по формулам бланка за выбранный период.
/// </summary>
public static class ScoringRules
{
    public const decimal SectionCap = 50m;
    public const decimal TotalCap = 100m;
    public const decimal TotalFloor = 0m;

    public static bool UsesForm2026(string academicYear, int semester) =>
        academicYear == "2026/27" && semester == 1;

    public static decimal CapSection(WorkSection section, decimal raw, bool usesForm2026)
    {
        if (usesForm2026 && section == WorkSection.PovyshenieKvalifikacii)
            return raw;

        var capped = Math.Min(raw, SectionCap);
        return usesForm2026 && section == WorkSection.UchebnoMetodicheskaya
            ? Math.Max(capped, 0m)
            : capped;
    }

    public static string TotalLabel(bool usesForm2026) =>
        usesForm2026 ? "ИТОГО (лимит 100)" : "ИТОГО (лимит 100, не менее 0)";

    public static decimal CapTotal(decimal sumOfCappedSections, bool usesForm2026)
    {
        var t = Math.Min(sumOfCappedSections, TotalCap);
        return usesForm2026 ? t : Math.Max(t, TotalFloor);
    }
}
