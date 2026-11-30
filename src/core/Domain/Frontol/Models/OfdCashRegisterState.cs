namespace Domain.Frontol.Models;

public record OfdCashRegisterState
{
    public int DeviceId { get; set; }
    public string FnBufferAge { get; set; } = string.Empty;
    public string FnExpDate { get; set; } = string.Empty;
    public int FnExpDateValid { get; set; }
    public string SerialNumber { get; set; } = string.Empty;
    public int State { get; set; }
    public int FnError { get; set; }
    public int OfdLastError { get; set; }
    public int NetworkError { get; set; }
    public string FnErrorText { get; set; } = string.Empty;
    public string OfdLastErrorText { get; set; } = string.Empty;
    public string NetworkErrorText { get; set; } = string.Empty;
    public int DocsCount { get; set; }
    public int NeedNotify { get; set; }
    public int NeedFnDurationNotify { get; set; }
    public string MessageCaption { get; set; } = string.Empty;
    public string MessageText { get; set; } = string.Empty;
    public string MessageFnDurationCaption { get; set; } = string.Empty;
    public string MessageFnDurationText { get; set; } = string.Empty;
    public string LastErrorDt { get; set; } = string.Empty;
    public string MessageFnSended { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Inn { get; set; } = string.Empty;
    public string KkmName { get; set; } = string.Empty;
    public string KkmModel { get; set; } = string.Empty;
}
