namespace FileIntegrityMonitor.Infrastructure;

public sealed class ProcessLock : IDisposable
{
    private readonly FileStream _stream;

    private ProcessLock(FileStream stream)
    {
        _stream = stream;
    }

    public static ProcessLock Acquire(string stateDirectory)
    {
        Directory.CreateDirectory(stateDirectory);
        var lockPath = Path.Combine(stateDirectory, "fim.lock");

        try
        {
            var stream = new FileStream(
                lockPath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None,
                bufferSize: 1,
                FileOptions.DeleteOnClose);
            return new ProcessLock(stream);
        }
        catch (IOException exception)
        {
            throw new InvalidOperationException(
                $"Другой экземпляр FIM уже использует каталог состояния: {stateDirectory}",
                exception);
        }
    }

    public void Dispose() => _stream.Dispose();
}
