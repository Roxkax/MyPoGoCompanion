namespace MyPoGoCompanion.Data.Users;

/// <summary>Where an upload is; the upload screen shows the steps.</summary>
public enum ImportStatus
{
    Queued,
    Reading,
    Matching,
    Comparing,
    Saving,
    Done,
    Failed,
    ReadyToReplace,
}

/// <summary>
/// One Poke Genie upload and its report. The uploaded file itself is not kept: its rows become the collection,
/// rows that didn't match are kept as <see cref="UnrecognisedRow"/>, and what changed as <see cref="CollectionChange"/>.
/// </summary>
public class CollectionImport
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public User User { get; set; } = null!;

    public DateTimeOffset UploadedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public string? FileName { get; set; }

    /// <summary>The partial report this attempt tried to recover, if any.</summary>
    public Guid? RetryOfId { get; set; }

    /// <summary>SHA-256 of the original UTF-8 upload, when available for recovery.</summary>
    public string? SourceFingerprint { get; set; }

    /// <summary>The completed import this replacement was compared against.</summary>
    public Guid? ReplacesId { get; set; }

    /// <summary>A digest of the validated collection and the exact changes shown for confirmation.</summary>
    public string? PreviewFingerprint { get; set; }

    public ImportStatus Status { get; set; }

    /// <summary>The code explaining why processing failed.</summary>
    public string? Error { get; set; }

    public int RowCount { get; set; }

    public int ImportedCount { get; set; }

    public int UnrecognisedCount { get; set; }

    public int NewCount { get; set; }

    public int GoneCount { get; set; }

    public int ChangedCount { get; set; }

    public List<UnrecognisedRow> UnrecognisedRows { get; } = [];

    public List<CollectionChange> Changes { get; } = [];
}
