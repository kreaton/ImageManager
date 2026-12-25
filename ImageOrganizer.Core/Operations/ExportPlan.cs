namespace ImageOrganizer.Core;

/// <summary>Which files an export takes. The numbers are stored in the settings.</summary>
public enum ExportFiles
{
    Images = 0,
    Videos = 1,
    ImagesAndVideos = 2,

    /// <summary>The files that fit <see cref="ExportRequest.Filter"/>, of any kind.</summary>
    Matching = 3,
    All = 4,
}

/// <summary>What to export, where to and how. Two requests that are equal give the same plan, as long as the files don't change.</summary>
public sealed record ExportRequest(string DatabasePath, string OutputFolder)
{
    /// <summary>The pattern for the folders below the output folder; null or blank puts every file in the output folder itself.</summary>
    public string? Folders { get; init; }

    /// <summary>The pattern for the names; null keeps them exactly (a pattern gives the extension in lower case).</summary>
    public string? Names { get; init; }

    /// <summary>The date the patterns take.</summary>
    public PatternDate Dates { get; init; }

    public ExportFiles Files { get; init; }

    /// <summary>The criteria for <see cref="ExportFiles.Matching"/>; the other choices ignore them.</summary>
    public FileFilter Filter { get; init; } = new();

    /// <summary>Move the files rather than copy them. The plan is the same.</summary>
    public bool Move { get; init; }

    /// <summary>Leave out online-only files, which copying would download.</summary>
    public bool SkipCloudFiles { get; init; }

    /// <summary>Leave out files that the output folder has already (same name and size), so an export can be repeated.</summary>
    public bool SkipExisting { get; init; }

    /// <summary>Of files with identical contents, export only the first.</summary>
    public bool SkipDuplicates { get; init; }
}

/// <summary>The plan of an export: the files it takes from the database, and where each goes.</summary>
public sealed class ExportPlan : FilePlan
{
    public ExportRequest Request { get; }

    /// <summary>Online-only files left out; they aren't in <see cref="FilePlan.Files"/>.</summary>
    public int CloudFiles { get; }

    private ExportPlan(ExportRequest request, IReadOnlyList<PlannedMove> files, int chosen, int cloudFiles) : base(files, chosen)
    {
        Request = request;
        CloudFiles = cloudFiles;
    }

    /// <summary>Finds the files and where each goes. Files already in the output folder stay where they are and aren't in the plan.</summary>
    public static ExportPlan Make(ExportRequest request)
    {
        var output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.OutputFolder)) + Path.DirectorySeparatorChar;
        var filter = request.Files == ExportFiles.Matching ? request.Filter : new FileFilter();
        var files = FileQuery.Find(request.DatabasePath, filter, int.MaxValue).Rows
            .Where(f => IsOfKind(f, request.Files) && !f.Path.StartsWith(output, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var cloudFiles = request.SkipCloudFiles ? files.RemoveAll(f => f.IsCloudFile) : 0;
        var plan = FileOps.PlanTransfer(files, request.OutputFolder, request.Folders, request.Names, request.Dates,
            request.SkipExisting, request.SkipDuplicates);
        return new ExportPlan(request, plan, files.Count, cloudFiles);
    }

    private static bool IsOfKind(FileRow file, ExportFiles files) => files switch
    {
        ExportFiles.Images => file.Kind == FileKinds.Image,
        ExportFiles.Videos => file.Kind == FileKinds.Video,
        ExportFiles.ImagesAndVideos => file.Kind is FileKinds.Image or FileKinds.Video,
        _ => true,
    };
}
