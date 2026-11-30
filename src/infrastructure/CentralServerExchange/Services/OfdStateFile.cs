using System.Text;
using Domain.Frontol;
using Domain.Frontol.Models;

namespace CentralServerExchange.Services;

public static class OfdStateFile
{
    public static List<OfdCashRegisterState> Read(Action<string>? onError = null)
    {
        try
        {
            if (!OperatingSystem.IsWindows())
                return [];

            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "ATOL",
                "Frontol6",
                "OfdState");

            if (!File.Exists(path))
                return [];

            // Frontol держит файл открытым и пишет его в UTF-16.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.Unicode, detectEncodingFromByteOrderMarks: true);
            return OfdStateText.Parse(reader.ReadToEnd());
        }
        catch (Exception ex)
        {
            onError?.Invoke($"Не удалось прочитать OfdState: {ex.Message}");
            return [];
        }
    }
}
