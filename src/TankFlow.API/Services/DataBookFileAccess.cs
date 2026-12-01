namespace TankFlow.API.Services;

// Isolates file operations so failures can be exercised without damaging real attachments.
internal class DataBookFileAccess
{
    public virtual Stream OpenAttachment(string path) =>
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);

    public virtual Stream CreateTemporaryZip() =>
        new FileStream(Path.Combine(Path.GetTempPath(), $"tankflow-databook-{Guid.NewGuid():N}.zip"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);
}
