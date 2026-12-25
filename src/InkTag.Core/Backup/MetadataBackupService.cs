using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InkTag.Core.IO;
using InkTag.Core.Logging;

namespace InkTag.Core.Backup;

public record MetadataBackupEntry(
    string Id,
    string ArchivePath,
    string Timestamp,
    string OperationType,
    string? OriginalFileName,
    string BackupXmlFileName,
    string? BatchJobId = null,
    string? SourceFileHash = null,
    string? CoverDHash = null,
    string? MatchedThumbnailUrl = null,
    double? MatchConfidence = null,
    double? VisualSimilarity = null,
    string? ChangeReason = null,
    List<MetadataDiffItem>? FieldDiffs = null
);

public record BatchJobSummary(
    string BatchJobId,
    string Timestamp,
    string OperationType,
    int TotalBackups,
    List<string> AffectedFiles
);

public record BatchRollbackReport(
    string BatchJobId,
    int Total,
    int Restored,
    int Failed,
    List<string> RestoredFiles,
    List<(string Path, string Error)> Failures,
    string? RedoBatchJobId = null
);

/// <summary>Records that a comic archive changed path (rename or CBR to CBZ conversion).</summary>
public record ArchivePathMove(string From, string To, string Timestamp);

public record BatchRollbackItemPlan(
    string ArchivePath,
    string StagedCbzPath,
    string BackupOriginalPath,
    string? CurrentXml,
    string RestoredXml,
    bool Swapped
);

public record BatchRollbackJournal(
    string BatchJobId,
    string JournalId,
    string Timestamp,
    string State,
    List<BatchRollbackItemPlan> Items
);

/// <summary>
/// Cross-platform automated metadata backup, rich provenance tracker, and rollback manager for InkTag.
/// Saves pre-write snapshots of ComicInfo.xml before any archive write or metadata change.
/// </summary>
public class MetadataBackupService
{
    private static readonly object Lock = new();
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
    private static readonly Dictionary<string, int> UncompactedCounts = new(StringComparer.OrdinalIgnoreCase);
    private static string? _customBackupDir;

    public const int DefaultJournalCompactionThreshold = 50;

    /// <summary>Operation type of the snapshot taken just before a restore, so the restore can be undone by ID.</summary>
    public const string RestoreUndoOperation = "RestoreUndo";

    /// <summary>
    /// Number of newest snapshots always kept. Batches are never split: older snapshots stay while any
    /// snapshot of the same batch is within this window.
    /// </summary>
    public const int MaxRetainedBackups = 1000;

    public static string NewBatchJobId() =>
        "batch_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..6];

    private int _journalCompactionThreshold = DefaultJournalCompactionThreshold;

    /// <summary>
    /// Number of uncompacted journal records before automatic compaction into backups_manifest.json occurs.
    /// Defaults to 50.
    /// </summary>
    public int JournalCompactionThreshold
    {
        get => _journalCompactionThreshold;
        set => _journalCompactionThreshold = Math.Max(1, value);
    }

    public static string DefaultBackupDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InkTag", "backups");

    public string BackupDirectory { get; }
    public string ManifestPath => Path.Combine(BackupDirectory, "backups_manifest.json");
    /// <summary>Append-only log of archive renames, folded into the manifest on compaction.</summary>
    public string PathMovesPath => Path.Combine(BackupDirectory, "path_moves.jsonl");
    public string JournalPath => Path.Combine(BackupDirectory, "backups_journal.jsonl");
    /// <summary>
    /// Lock file held open exclusively while a batch rollback or journal recovery runs, so that separate InkTag
    /// processes (GUI, CLI, MCP server) never act on each other's in-flight rollback journals. The operating
    /// system releases it when its holder exits, even after a crash.
    /// </summary>
    public string RollbackLockPath => Path.Combine(BackupDirectory, "rollback.lock");

    /// <summary>Opens the cross-process rollback lock, or returns null when another handle or process holds it.</summary>
    private FileStream? TryAcquireRollbackLock()
    {
        try
        {
            Directory.CreateDirectory(BackupDirectory);
            return new FileStream(RollbackLockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    public MetadataBackupService(string? customBackupDir = null)
    {
        BackupDirectory = customBackupDir ?? _customBackupDir ?? DefaultBackupDirectory;
        try
        {
            if (!Directory.Exists(BackupDirectory))
            {
                Directory.CreateDirectory(BackupDirectory);
            }
            else
            {
                RecoverPendingBatchJournals();
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogWarning($"Failed to create backup directory '{BackupDirectory}': {ex.Message}");
        }
    }

    /// <summary>
    /// Overrides the global default backup directory (useful for unit testing).
    /// </summary>
    public static void SetGlobalCustomBackupDirectory(string? customDir)
    {
        _customBackupDir = customDir;
    }

    /// <summary>
    /// Creates a pre-write backup of ComicInfo.xml before an edit or overwrite, storing rich provenance metadata.
    /// Appends the entry to an append-oriented journal to avoid O(n) manifest rewrites during batch operations.
    /// </summary>
    public MetadataBackupEntry? CreateBackup(
        string archivePath,
        string? originalXml,
        string operationType,
        string? batchJobId = null,
        string? sourceFileHash = null,
        string? coverDHash = null,
        string? matchedThumbnailUrl = null,
        double? matchConfidence = null,
        double? visualSimilarity = null,
        string? changeReason = null,
        List<MetadataDiffItem>? fieldDiffs = null)
    {
        if (string.IsNullOrEmpty(archivePath)) return null;

        lock (Lock)
        {
            try
            {
                if (!Directory.Exists(BackupDirectory))
                {
                    Directory.CreateDirectory(BackupDirectory);
                }

                string id = Guid.NewGuid().ToString("N")[..12];
                string timestamp = DateTime.UtcNow.ToString("o");
                string fileHash = ComputeShortHash(archivePath);
                string fileName = Path.GetFileName(archivePath);
                string xmlFileName = $"{fileHash}_{id}.xml";
                string fullXmlPath = Path.Combine(BackupDirectory, xmlFileName);

                // Save XML snapshot (or empty if creating fresh metadata) atomically
                AtomicFile.WriteAllText(fullXmlPath, originalXml ?? string.Empty, Encoding.UTF8);

                var entry = new MetadataBackupEntry(
                    Id: id,
                    ArchivePath: Path.GetFullPath(archivePath),
                    Timestamp: timestamp,
                    OperationType: operationType,
                    OriginalFileName: fileName,
                    BackupXmlFileName: xmlFileName,
                    BatchJobId: batchJobId,
                    SourceFileHash: sourceFileHash,
                    CoverDHash: coverDHash,
                    MatchedThumbnailUrl: matchedThumbnailUrl,
                    MatchConfidence: matchConfidence,
                    VisualSimilarity: visualSimilarity,
                    ChangeReason: changeReason,
                    FieldDiffs: fieldDiffs
                );

                AppendJournalEntry(entry);

                int uncompacted = IncrementUncompactedCount();
                if (uncompacted >= JournalCompactionThreshold)
                {
                    CompactJournalInternal();
                }

                AppLogger.LogDebug($"[MetadataBackupService] Created backup '{id}' for '{archivePath}' (Batch: {batchJobId ?? "none"}, Op: {operationType})");
                return entry;
            }
            catch (Exception ex)
            {
                AppLogger.LogWarning($"[MetadataBackupService] Failed to create backup for '{archivePath}': {ex.Message}");
                return null;
            }
        }
    }

    /// <summary>
    /// Best-effort <see cref="RecordPathMove"/> on the default backup store. No-op when the path is unchanged.
    /// </summary>
    internal static void TryRecordPathMove(string fromPath, string toPath)
    {
        if (string.Equals(fromPath, toPath, StringComparison.Ordinal)) return;
        try
        {
            new MetadataBackupService().RecordPathMove(fromPath, toPath);
        }
        catch (Exception ex)
        {
            AppLogger.LogWarning($"[MetadataBackupService] Could not record move '{fromPath}' -> '{toPath}': {ex.Message}");
        }
    }

    /// <summary>
    /// Records that an archive moved, so its existing snapshots can still be found and rolled back.
    /// </summary>
    public void RecordPathMove(string fromPath, string toPath)
    {
        var move = new ArchivePathMove(Path.GetFullPath(fromPath), Path.GetFullPath(toPath), DateTime.UtcNow.ToString("o"));
        lock (Lock)
        {
            File.AppendAllText(PathMovesPath, JsonSerializer.Serialize(move) + Environment.NewLine, Utf8NoBom);
        }
    }

    /// <summary>
    /// Forces a compaction of the append journal into backups_manifest.json.
    /// </summary>
    public void Flush()
    {
        CompactJournal();
    }

    /// <summary>
    /// Compacts pending journal records into backups_manifest.json.
    /// </summary>
    public void CompactJournal()
    {
        lock (Lock)
        {
            CompactJournalInternal();
        }
    }

    /// <summary>
    /// Lists all backup records, optionally filtered by comic archive path.
    /// </summary>
    public IReadOnlyList<MetadataBackupEntry> ListBackups(string? archivePath = null, int limit = 50)
    {
        lock (Lock)
        {
            var manifest = LoadManifestInternal();
            if (!string.IsNullOrEmpty(archivePath))
            {
                string fullPath = Path.GetFullPath(archivePath);
                manifest = manifest.Where(m => string.Equals(m.ArchivePath, fullPath, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            return manifest.Take(limit).ToList();
        }
    }

    /// <summary>
    /// Retrieves a specific backup entry with full provenance details.
    /// </summary>
    public MetadataBackupEntry? GetBackupEntry(string backupId)
    {
        lock (Lock)
        {
            var manifest = LoadManifestInternal();
            return manifest.FirstOrDefault(m => string.Equals(m.Id, backupId, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// Gets the raw XML content of a specific backup snapshot.
    /// </summary>
    public string? GetBackupXml(string backupId)
    {
        lock (Lock)
        {
            var manifest = LoadManifestInternal();
            var entry = manifest.FirstOrDefault(m => string.Equals(m.Id, backupId, StringComparison.OrdinalIgnoreCase));
            if (entry == null) return null;

            string fullXmlPath = ResolveSafeBackupPath(entry.BackupXmlFileName);
            if (!File.Exists(fullXmlPath)) return null;

            return File.ReadAllText(fullXmlPath, Encoding.UTF8);
        }
    }

    /// <summary>
    /// Resolves which snapshot a restore would use, without changing anything. With no ID this is the newest
    /// snapshot for the archive, ignoring those taken as undo points by earlier restores.
    /// </summary>
    /// <exception cref="InvalidOperationException">No snapshot matches, or it belongs to a different comic.</exception>
    public MetadataBackupEntry GetRestoreTarget(string archivePath, string? backupId = null)
    {
        string fullPath = Path.GetFullPath(archivePath);
        bool IsThisArchive(MetadataBackupEntry m) => string.Equals(m.ArchivePath, fullPath, StringComparison.OrdinalIgnoreCase);

        MetadataBackupEntry? entry;
        lock (Lock)
        {
            var manifest = LoadManifestInternal();
            entry = !string.IsNullOrEmpty(backupId)
                ? manifest.FirstOrDefault(m => string.Equals(m.Id, backupId, StringComparison.OrdinalIgnoreCase))
                : manifest.FirstOrDefault(m => IsThisArchive(m) && m.OperationType != RestoreUndoOperation);
        }

        if (entry == null)
        {
            throw new InvalidOperationException($"No backup snapshot found for '{archivePath}'{(backupId != null ? $" with ID '{backupId}'" : "")}.");
        }

        // A comic moved outside InkTag keeps its file name while its recorded path no longer exists
        bool movedExternally = !File.Exists(entry.ArchivePath) &&
            string.Equals(entry.OriginalFileName, Path.GetFileName(fullPath), StringComparison.OrdinalIgnoreCase);
        if (!IsThisArchive(entry) && !movedExternally)
        {
            throw new InvalidOperationException($"Backup '{entry.Id}' belongs to '{entry.ArchivePath}', not '{archivePath}'.");
        }

        return entry;
    }

    /// <summary>
    /// Restores a comic archive's ComicInfo.xml from a backup snapshot.
    /// If backupId is null, the most recent backup for the given archive path is restored.
    /// </summary>
    public bool RestoreBackup(string archivePath, string? backupId = null)
    {
        if (!File.Exists(archivePath))
        {
            throw new FileNotFoundException($"Archive not found: '{archivePath}'");
        }

        MetadataBackupEntry targetEntry = GetRestoreTarget(archivePath, backupId);

        string backupXmlPath = ResolveSafeBackupPath(targetEntry.BackupXmlFileName);
        if (!File.Exists(backupXmlPath))
        {
            throw new FileNotFoundException($"Backup snapshot file '{targetEntry.BackupXmlFileName}' was not found on disk.");
        }

        string restoredXml = File.ReadAllText(backupXmlPath, Encoding.UTF8);
        CreateBackup(archivePath, ComicArchiveHandler.GetSnapshotXml(archivePath), RestoreUndoOperation,
            changeReason: $"State before restoring backup '{targetEntry.Id}'");
        var editor = new MetadataEditor();
        editor.UpdateMetadataXml(archivePath, restoredXml, createBackup: false);
        AppLogger.LogInfo($"[MetadataBackupService] Successfully restored backup '{targetEntry.Id}' onto '{archivePath}'.");
        return true;
    }

    /// <summary>
    /// Lists recent batch jobs grouped by BatchJobId.
    /// </summary>
    public IReadOnlyList<BatchJobSummary> ListBatchJobs(int limit = 20)
    {
        lock (Lock)
        {
            var manifest = LoadManifestInternal();
            var batchGroups = manifest
                .Where(m => !string.IsNullOrEmpty(m.BatchJobId))
                .GroupBy(m => m.BatchJobId!)
                .Select(g => new BatchJobSummary(
                    BatchJobId: g.Key,
                    Timestamp: g.First().Timestamp,
                    OperationType: g.First().OperationType,
                    TotalBackups: g.Count(),
                    AffectedFiles: g.Select(m => m.ArchivePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                ))
                .Take(limit)
                .ToList();

            return batchGroups;
        }
    }

    /// <summary>
    /// Returns all distinct archive file paths associated with the specified batch job ID.
    /// </summary>
    public List<string> GetBatchJobAffectedPaths(string batchJobId)
    {
        if (string.IsNullOrWhiteSpace(batchJobId))
        {
            return new List<string>();
        }

        lock (Lock)
        {
            var manifest = LoadManifestInternal();
            return manifest
                .Where(m => string.Equals(m.BatchJobId, batchJobId, StringComparison.OrdinalIgnoreCase))
                .Select(m => m.ArchivePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    private string ResolveSafeBackupPath(string relativeOrFileName)
    {
        if (string.IsNullOrWhiteSpace(relativeOrFileName))
        {
            throw new InvalidDataException("Backup file path cannot be empty.");
        }

        string canonicalBackupDir = IO.ArchiveSecurity.ResolveRealPath(BackupDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string candidate = IO.ArchiveSecurity.ResolveRealPath(Path.Combine(canonicalBackupDir, relativeOrFileName));
        if (!candidate.StartsWith(canonicalBackupDir, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"Backup path '{relativeOrFileName}' escapes the backup directory.");
        }

        return candidate;
    }

    /// <summary>
    /// Atomically rolls back all files belonging to a specific batch job back to their pre-batch snapshots.
    /// Uses staged swaps and a recovery journal to guarantee that either all archives are restored or none are.
    /// Creates a redo snapshot point so the rollback can itself be reversed.
    /// </summary>
    public BatchRollbackReport RestoreBatchJob(string batchJobId)
    {
        if (string.IsNullOrWhiteSpace(batchJobId))
        {
            throw new ArgumentException("BatchJobId cannot be null or empty.", nameof(batchJobId));
        }

        lock (Lock)
        {
            using var rollbackLock = TryAcquireRollbackLock();
            if (rollbackLock == null)
            {
                throw new InvalidOperationException(
                    "Another InkTag process is currently rolling back or recovering a batch. Try again once it has finished.");
            }

            // First recover any orphaned journals from prior interrupted runs (the lock is already held)
            RecoverPendingBatchJournalsCore();

            var manifest = LoadManifestInternal();
            var allBatchEntries = manifest
                .Where(m => string.Equals(m.BatchJobId, batchJobId, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (allBatchEntries.Count == 0)
            {
                throw new InvalidOperationException($"No batch job found with ID '{batchJobId}'.");
            }

            // Group by distinct archive path and select the oldest entry (the true pre-batch state)
            var targetEntries = allBatchEntries
                .GroupBy(m => m.ArchivePath, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Last())
                .ToList();

            var failures = new List<(string Path, string Error)>();
            var targetsToRestore = new List<(MetadataBackupEntry Entry, string RestoredXml, string? CurrentXml)>();

            // Phase 1: Pre-flight validation (read-only)
            foreach (var entry in targetEntries)
            {
                if (!File.Exists(entry.ArchivePath))
                {
                    failures.Add((entry.ArchivePath, "File does not exist on disk."));
                    continue;
                }

                string backupXmlPath = ResolveSafeBackupPath(entry.BackupXmlFileName);
                if (!File.Exists(backupXmlPath))
                {
                    failures.Add((entry.ArchivePath, $"Backup snapshot file '{entry.BackupXmlFileName}' is missing."));
                    continue;
                }

                string restoredXml;
                try
                {
                    restoredXml = File.ReadAllText(backupXmlPath, Encoding.UTF8);
                }
                catch (Exception ex)
                {
                    failures.Add((entry.ArchivePath, $"Failed to read backup snapshot XML: {ex.Message}"));
                    continue;
                }

                string? currentXml = null;
                try
                {
                    currentXml = ComicArchiveHandler.GetSnapshotXml(entry.ArchivePath);
                }
                catch (Exception ex)
                {
                    failures.Add((entry.ArchivePath, $"Failed to inspect current archive metadata: {ex.Message}"));
                    continue;
                }

                targetsToRestore.Add((entry, restoredXml, currentXml));
            }

            // If ANY file failed validation, abort atomically! Zero files modified.
            if (failures.Count > 0)
            {
                AppLogger.LogWarning($"[MetadataBackupService] Atomic batch rollback aborted for '{batchJobId}': {failures.Count} file(s) failed pre-flight validation.");
                return new BatchRollbackReport(
                    BatchJobId: batchJobId,
                    Total: targetEntries.Count,
                    Restored: 0,
                    Failed: failures.Count,
                    RestoredFiles: new List<string>(),
                    Failures: failures
                );
            }

            // Phase 2: Staging pass (build replacement CBZs in isolated staging dir)
            string stagingId = Guid.NewGuid().ToString("N")[..12];
            string stagingDir = Path.Combine(BackupDirectory, "staging_" + stagingId);
            Directory.CreateDirectory(stagingDir);

            var planItems = new List<BatchRollbackItemPlan>();

            try
            {
                foreach (var item in targetsToRestore)
                {
                    string stagedCbzPath = ArchiveSwapService.CreateStagingPath(item.Entry.ArchivePath);
                    try
                    {
                        ArchiveSwapService.StageMetadataXml(item.Entry.ArchivePath, item.RestoredXml, stagedCbzPath);
                    }
                    catch (Exception ex)
                    {
                        failures.Add((item.Entry.ArchivePath, $"Failed to stage replacement archive: {ex.Message}"));
                        break;
                    }

                    string guidSuffix = Guid.NewGuid().ToString("N");
                    string backupOriginalPath = item.Entry.ArchivePath + ".orig.bak." + guidSuffix;

                    planItems.Add(new BatchRollbackItemPlan(
                        ArchivePath: item.Entry.ArchivePath,
                        StagedCbzPath: stagedCbzPath,
                        BackupOriginalPath: backupOriginalPath,
                        CurrentXml: item.CurrentXml,
                        RestoredXml: item.RestoredXml,
                        Swapped: false
                    ));
                }

                if (failures.Count > 0)
                {
                    DeleteStagedFiles(planItems);
                    try { Directory.Delete(stagingDir, true); } catch { }

                    AppLogger.LogWarning($"[MetadataBackupService] Atomic batch rollback aborted for '{batchJobId}': staging failed. Zero target files modified.");
                    return new BatchRollbackReport(
                        BatchJobId: batchJobId,
                        Total: targetEntries.Count,
                        Restored: 0,
                        Failed: failures.Count,
                        RestoredFiles: new List<string>(),
                        Failures: failures
                    );
                }

                // Phase 3: Recovery Journal creation
                string journalPath = Path.Combine(BackupDirectory, $"batch_rollback_{batchJobId}_{stagingId}.journal.json");
                var journal = new BatchRollbackJournal(
                    BatchJobId: batchJobId,
                    JournalId: stagingId,
                    Timestamp: DateTime.UtcNow.ToString("o"),
                    State: "Swapping",
                    Items: planItems
                );

                string journalJson = JsonSerializer.Serialize(journal, new JsonSerializerOptions { WriteIndented = true });
                AtomicFile.WriteAllText(journalPath, journalJson, Encoding.UTF8);

                // Phase 4: Atomic two-step swap loop guarded by in-process rollback
                try
                {
                    for (int i = 0; i < planItems.Count; i++)
                    {
                        var plan = planItems[i];
                        File.Move(plan.ArchivePath, plan.BackupOriginalPath);
                        File.Move(plan.StagedCbzPath, plan.ArchivePath);
                        planItems[i] = plan with { Swapped = true };
                    }
                }
                catch (Exception swapEx)
                {
                    AppLogger.LogError($"[MetadataBackupService] Swap failed during batch rollback for '{batchJobId}': {swapEx.Message}. Executing immediate rollback of swapped files...", swapEx);

                    bool allReverted = true;
                    foreach (var plan in planItems)
                    {
                        if (File.Exists(plan.BackupOriginalPath))
                        {
                            try
                            {
                                if (File.Exists(plan.ArchivePath)) File.Delete(plan.ArchivePath);
                                File.Move(plan.BackupOriginalPath, plan.ArchivePath);
                            }
                            catch (Exception revertEx)
                            {
                                allReverted = false;
                                AppLogger.LogError($"Failed to revert '{plan.ArchivePath}' from '{plan.BackupOriginalPath}': {revertEx.Message}", revertEx);
                            }
                        }
                    }

                    DeleteStagedFiles(planItems);
                    try { Directory.Delete(stagingDir, true); } catch { }
                    if (allReverted)
                    {
                        try { File.Delete(journalPath); } catch { }
                    }

                    failures.Add((batchJobId, allReverted
                        ? $"Swap failed and was cleanly reverted: {swapEx.Message}"
                        : $"Swap failed and some files could not be reverted yet; recovery will retry automatically: {swapEx.Message}"));
                    return new BatchRollbackReport(
                        BatchJobId: batchJobId,
                        Total: targetEntries.Count,
                        Restored: 0,
                        Failed: failures.Count,
                        RestoredFiles: new List<string>(),
                        Failures: failures
                    );
                }

                // Phase 5: Swaps complete! Create Redo point
                string redoBatchJobId = $"redo_{batchJobId}_{stagingId}";
                foreach (var plan in planItems)
                {
                    try
                    {
                        CreateBackup(
                            archivePath: plan.ArchivePath,
                            originalXml: plan.CurrentXml,
                            operationType: "BatchRollbackRedo",
                            batchJobId: redoBatchJobId,
                            changeReason: $"Redo point prior to rolling back batch '{batchJobId}'"
                        );
                    }
                    catch (Exception redoEx)
                    {
                        AppLogger.LogWarning($"Failed to record redo snapshot for '{plan.ArchivePath}': {redoEx.Message}");
                    }
                }

                // Phase 6: Clean up backup original files, staging directory, and journal
                foreach (var plan in planItems)
                {
                    if (File.Exists(plan.BackupOriginalPath))
                    {
                        try { File.Delete(plan.BackupOriginalPath); } catch { }
                    }
                }

                try { Directory.Delete(stagingDir, true); } catch { }
                try { File.Delete(journalPath); } catch { }

                var restoredPaths = planItems.Select(p => p.ArchivePath).ToList();
                AppLogger.LogInfo($"[MetadataBackupService] Atomic batch rollback completed successfully for '{batchJobId}'. Restored {restoredPaths.Count} file(s). Redo Batch ID: '{redoBatchJobId}'.");

                return new BatchRollbackReport(
                    BatchJobId: batchJobId,
                    Total: targetEntries.Count,
                    Restored: restoredPaths.Count,
                    Failed: 0,
                    RestoredFiles: restoredPaths,
                    Failures: new List<(string, string)>(),
                    RedoBatchJobId: redoBatchJobId
                );
            }
            finally
            {
                if (Directory.Exists(stagingDir))
                {
                    try { Directory.Delete(stagingDir, true); } catch { }
                }
            }
        }
    }

    private static void DeleteStagedFiles(IEnumerable<BatchRollbackItemPlan> items)
    {
        foreach (var item in items)
        {
            try { File.Delete(item.StagedCbzPath); } catch { }
        }
    }

    /// <summary>
    /// Scans the backup directory for any pending recovery journals left from an interrupted batch rollback,
    /// and safely reconciles all files back to their consistent pre-rollback state.
    /// </summary>
    public void RecoverPendingBatchJournals()
    {
        lock (Lock)
        {
            if (!Directory.Exists(BackupDirectory)) return;

            // A held lock means a live rollback in another process owns its journal: leave it alone.
            // After a real crash the operating system has released the lock, so recovery proceeds.
            using var rollbackLock = TryAcquireRollbackLock();
            if (rollbackLock == null)
            {
                AppLogger.LogInfo("[MetadataBackupService] Skipping journal recovery: a batch rollback is in progress in another process.");
                return;
            }

            RecoverPendingBatchJournalsCore();
        }
    }

    private void RecoverPendingBatchJournalsCore()
    {
        lock (Lock)
        {
            if (!Directory.Exists(BackupDirectory)) return;

            string[] journalFiles;
            try
            {
                journalFiles = Directory.GetFiles(BackupDirectory, "batch_rollback_*.journal.json");
            }
            catch
            {
                return;
            }

            foreach (string journalFile in journalFiles)
            {
                try
                {
                    string json = File.ReadAllText(journalFile, Encoding.UTF8);
                    var journal = JsonSerializer.Deserialize<BatchRollbackJournal>(json);
                    if (journal == null || journal.Items == null)
                    {
                        File.Delete(journalFile);
                        continue;
                    }

                    AppLogger.LogWarning($"[MetadataBackupService] Recovering interrupted batch rollback '{journal.BatchJobId}' from journal '{Path.GetFileName(journalFile)}'...");

                    bool allRecovered = true;
                    foreach (var item in journal.Items)
                    {
                        if (!File.Exists(item.BackupOriginalPath))
                        {
                            // Neither copy visible: most likely the drive is not mounted
                            if (!File.Exists(item.ArchivePath)) allRecovered = false;
                        }
                        else
                        {
                            try
                            {
                                if (File.Exists(item.ArchivePath))
                                {
                                    File.Delete(item.ArchivePath);
                                }
                                File.Move(item.BackupOriginalPath, item.ArchivePath);
                                AppLogger.LogInfo($"[MetadataBackupService] Restored '{item.ArchivePath}' from '{item.BackupOriginalPath}'.");
                            }
                            catch (Exception ex)
                            {
                                allRecovered = false;
                                AppLogger.LogError($"[MetadataBackupService] Recovery failed for '{item.ArchivePath}': {ex.Message}", ex);
                            }
                        }

                        if (File.Exists(item.StagedCbzPath))
                        {
                            try { File.Delete(item.StagedCbzPath); } catch { }
                        }
                    }

                    if (!allRecovered)
                    {
                        AppLogger.LogWarning($"[MetadataBackupService] Some files in '{Path.GetFileName(journalFile)}' are unavailable. Keeping the journal to retry later.");
                        continue;
                    }

                    string stagingDir = Path.Combine(BackupDirectory, "staging_" + journal.JournalId);
                    if (Directory.Exists(stagingDir))
                    {
                        try { Directory.Delete(stagingDir, true); } catch { }
                    }

                    File.Delete(journalFile);
                    AppLogger.LogInfo($"[MetadataBackupService] Successfully recovered and cleaned up journal '{Path.GetFileName(journalFile)}'.");
                }
                catch (Exception ex)
                {
                    AppLogger.LogWarning($"[MetadataBackupService] Failed to process recovery journal '{journalFile}': {ex.Message}");
                }
            }
        }
    }

    private void AppendJournalEntry(MetadataBackupEntry entry)
    {
        string jsonLine = JsonSerializer.Serialize(entry);
        File.AppendAllText(JournalPath, jsonLine + Environment.NewLine, Utf8NoBom);
    }

    private int IncrementUncompactedCount()
    {
        if (!UncompactedCounts.TryGetValue(BackupDirectory, out int count))
        {
            try
            {
                count = File.Exists(JournalPath)
                    ? File.ReadLines(JournalPath).Count(l => !string.IsNullOrWhiteSpace(l))
                    : 1;
            }
            catch
            {
                count = 1;
            }
            UncompactedCounts[BackupDirectory] = count;
            return count;
        }

        count++;
        UncompactedCounts[BackupDirectory] = count;
        return count;
    }

    private void ResetUncompactedCount()
    {
        UncompactedCounts[BackupDirectory] = 0;
    }

    private List<MetadataBackupEntry> LoadManifestInternal()
    {
        if (File.Exists(JournalPath) || File.Exists(PathMovesPath))
        {
            return CompactJournalInternal();
        }

        return LoadManifestFileOnly();
    }

    private List<MetadataBackupEntry> LoadManifestFileOnly()
    {
        if (!File.Exists(ManifestPath)) return new List<MetadataBackupEntry>();

        try
        {
            string json = File.ReadAllText(ManifestPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<MetadataBackupEntry>>(json) ?? new List<MetadataBackupEntry>();
        }
        catch (Exception ex)
        {
            AppLogger.LogWarning($"[MetadataBackupService] Failed to load manifest from '{ManifestPath}': {ex.Message}");
            return new List<MetadataBackupEntry>();
        }
    }

    private List<MetadataBackupEntry> LoadJournalEntriesOnly()
    {
        var entries = new List<MetadataBackupEntry>();
        if (!File.Exists(JournalPath)) return entries;

        try
        {
            foreach (string line in File.ReadLines(JournalPath, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var entry = JsonSerializer.Deserialize<MetadataBackupEntry>(line);
                    if (entry != null)
                    {
                        entries.Add(entry);
                    }
                }
                catch (Exception ex)
                {
                    AppLogger.LogWarning($"[MetadataBackupService] Failed to parse journal entry: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogWarning($"[MetadataBackupService] Failed to read journal from '{JournalPath}': {ex.Message}");
        }

        return entries;
    }

    private List<MetadataBackupEntry> CompactJournalInternal()
    {
        var manifest = LoadManifestFileOnly();
        var journalEntries = LoadJournalEntriesOnly();

        var moves = LoadPathMoves();

        if (journalEntries.Count == 0 && moves.Count == 0)
        {
            if (File.Exists(JournalPath))
            {
                try { File.Delete(JournalPath); } catch { }
            }
            ResetUncompactedCount();
            return manifest;
        }

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var merged = new List<MetadataBackupEntry>();

        // Journal records are chronological; reverse so newest is at the front
        for (int i = journalEntries.Count - 1; i >= 0; i--)
        {
            var entry = journalEntries[i];
            if (seenIds.Add(entry.Id))
            {
                merged.Add(entry);
            }
        }

        foreach (var entry in manifest)
        {
            if (seenIds.Add(entry.Id))
            {
                merged.Add(entry);
            }
        }

        ApplyPathMoves(merged, moves);

        // Keep the newest entries, plus the rest of any batch they belong to
        if (merged.Count > MaxRetainedBackups)
        {
            var keptBatches = merged.Take(MaxRetainedBackups)
                .Where(m => !string.IsNullOrEmpty(m.BatchJobId))
                .Select(m => m.BatchJobId!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var tail = merged.Skip(MaxRetainedBackups)
                .ToLookup(m => !string.IsNullOrEmpty(m.BatchJobId) && keptBatches.Contains(m.BatchJobId));
            var excess = tail[false].ToList();
            merged = merged.Take(MaxRetainedBackups).Concat(tail[true]).ToList();

            foreach (var old in excess)
            {
                string oldXml = Path.Combine(BackupDirectory, old.BackupXmlFileName);
                if (File.Exists(oldXml))
                {
                    try { File.Delete(oldXml); } catch { /* Ignore */ }
                }
            }
        }

        bool saved = SaveManifestInternal(merged);
        if (saved && File.Exists(JournalPath))
        {
            try
            {
                File.Delete(JournalPath);
            }
            catch (Exception ex)
            {
                AppLogger.LogWarning($"[MetadataBackupService] Failed to delete journal file after compaction: {ex.Message}");
            }
        }

        // Moves are safe to re-apply, so only drop them once the journal they also apply to is gone
        if (saved && !File.Exists(JournalPath))
        {
            try { File.Delete(PathMovesPath); } catch { /* Re-applied on next load */ }
        }

        ResetUncompactedCount();
        return merged;
    }

    private List<ArchivePathMove> LoadPathMoves()
    {
        var moves = new List<ArchivePathMove>();
        if (!File.Exists(PathMovesPath)) return moves;

        foreach (string line in File.ReadLines(PathMovesPath, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                if (JsonSerializer.Deserialize<ArchivePathMove>(line) is { } move) moves.Add(move);
            }
            catch (JsonException ex)
            {
                AppLogger.LogWarning($"[MetadataBackupService] Failed to parse path move: {ex.Message}");
            }
        }
        return moves;
    }

    /// <summary>
    /// Follows recorded moves for snapshots taken before each move. A snapshot taken later at the old path
    /// belongs to a different file and is left alone.
    /// </summary>
    private static void ApplyPathMoves(List<MetadataBackupEntry> entries, List<ArchivePathMove> moves)
    {
        if (moves.Count == 0) return;

        var byPath = entries.Select((entry, index) => (entry, index))
            .GroupBy(x => x.entry.ArchivePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.index).ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (var move in moves)
        {
            if (!byPath.Remove(move.From, out var indexes)) continue;

            var moved = indexes.Where(i => string.CompareOrdinal(entries[i].Timestamp, move.Timestamp) <= 0).ToList();
            var stayed = indexes.Except(moved).ToList();
            if (stayed.Count > 0) byPath[move.From] = stayed;
            if (moved.Count == 0) continue;

            foreach (int i in moved) entries[i] = entries[i] with { ArchivePath = move.To };
            if (byPath.TryGetValue(move.To, out var existing)) existing.AddRange(moved);
            else byPath[move.To] = moved;
        }
    }

    private bool SaveManifestInternal(List<MetadataBackupEntry> manifest)
    {
        try
        {
            string json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            AtomicFile.WriteAllText(ManifestPath, json, Encoding.UTF8);
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.LogWarning($"[MetadataBackupService] Failed to save manifest: {ex.Message}");
            return false;
        }
    }

    private static string ComputeShortHash(string input)
    {
        using var sha = SHA256.Create();
        byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input.ToLowerInvariant()));
        return Convert.ToHexString(bytes)[..8].ToLowerInvariant();
    }
}
