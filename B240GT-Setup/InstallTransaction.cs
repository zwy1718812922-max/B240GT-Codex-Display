namespace B240GTSetup;

// Compensations run in reverse order, after stopping any newly started dashboard.
// A failed recovery keeps the backup and reports its location instead of losing it.
internal sealed class InstallTransaction(string backup)
{
    private readonly Stack<Action> _rollback = new();
    private int _fileIndex;

    public void BeforeChange(Action restore) => _rollback.Push(restore);

    public void ProtectFile(string destination)
    {
        if (!File.Exists(destination))
        {
            BeforeChange(() => File.Delete(destination));
            return;
        }

        Directory.CreateDirectory(backup);
        var original = Path.Combine(backup, $"{++_fileIndex:D4}-{Path.GetFileName(destination)}");
        File.Copy(destination, original);
        BeforeChange(() => File.Copy(original, destination, true));
    }

    public void ReplaceFile(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".stage";
        try
        {
            File.Copy(source, temp);
            ProtectFile(destination);
            try { File.Move(temp, destination, true); }
            catch
            {
                // A failed same-directory replacement left the old file in place.
                _rollback.Pop();
                throw;
            }
        }
        finally { File.Delete(temp); }
    }

    public void Run(Action install)
    {
        try { install(); }
        catch (Exception failure)
        {
            var errors = new List<Exception>();
            while (_rollback.TryPop(out var restore))
            {
                try { restore(); }
                catch (Exception ex) { errors.Add(ex); }
            }
            if (errors.Count > 0)
            {
                errors.Insert(0, failure);
                throw new AggregateException($"安装未完成，部分内容无法还原。备份位置：{backup}", errors);
            }
            ClearBackup();
            throw;
        }
        _rollback.Clear();
        ClearBackup();
    }

    private void ClearBackup()
    {
        try { if (Directory.Exists(backup)) Directory.Delete(backup, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
