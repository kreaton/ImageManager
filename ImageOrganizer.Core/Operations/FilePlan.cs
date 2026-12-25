namespace ImageOrganizer.Core;

/// <summary>Where every file of a copy, move or rename goes, before anything is written, and what that adds up to.</summary>
public class FilePlan
{
    /// <summary>The files, those that are skipped included.</summary>
    public IReadOnlyList<PlannedMove> Files { get; }

    /// <summary>How many files will be written, and their size.</summary>
    public int Count { get; }
    public long Size { get; }

    public int AlreadyThere { get; }
    public int Duplicates { get; }

    /// <summary>Files that aren't in the plan, since they are where and what they should be.</summary>
    public int Unchanged { get; }

    protected FilePlan(IReadOnlyList<PlannedMove> files, int chosen)
    {
        Files = files;
        Unchanged = chosen - files.Count;
        foreach (var file in files)
            switch (file.Skip)
            {
                case PlanSkip.AlreadyThere: AlreadyThere++; break;
                case PlanSkip.Duplicate: Duplicates++; break;
                default:
                    Count++;
                    Size += file.File.Size;
                    break;
            }
    }

    /// <summary>A plan to copy or move the files; see <see cref="FileOps.PlanTransfer"/>.</summary>
    public static FilePlan Transfer(IReadOnlyList<FileRow> files, string targetFolder, string? folders, string? names, bool skipExisting) =>
        new(FileOps.PlanTransfer(files, targetFolder, folders, names, skipExisting: skipExisting), files.Count);

    /// <summary>A plan to rename the files where they are; see <see cref="FileOps.PlanRename"/>. Without a pattern every name stays.</summary>
    public static FilePlan Rename(IReadOnlyList<FileRow> files, string? names) =>
        new(string.IsNullOrWhiteSpace(names) ? [] : FileOps.PlanRename(files, names), files.Count);
}
