namespace Domain.Agent;

// Логи Atol gRpc лежат в каталоге данных машины, не в профиле кассира.
public static class AtolFptrGrpcLogsSizeReader
{
    public static long TotalBytes(Action<string>? onError = null)
    {
        if (!OperatingSystem.IsWindows())
            return 0;

        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ATOL",
            "AtolFptrGrpcServer",
            "fptr_logs");

        return DriverAto10lLogsSizeReader.DirectorySizeBytes(path, onError);
    }
}
