using ImageOrganizer.Core;

namespace ImageOrganizer.Wpf.Ui;

/// <summary>A file in the list of what a copy, move, rename or export will do.</summary>
internal sealed record PlanRow(FileRow File, string Target, string Note)
{
    public static List<PlanRow> For(FilePlan plan) => plan.Files.Select(p => new PlanRow(p.File, p.Target, p.Skip switch
    {
        PlanSkip.AlreadyThere => "already there: skipped",
        PlanSkip.Duplicate => "duplicate: skipped",
        _ => "",
    })).ToList();
}
