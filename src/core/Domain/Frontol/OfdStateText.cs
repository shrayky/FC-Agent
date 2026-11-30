using System.Globalization;
using Domain.Frontol.Models;

namespace Domain.Frontol;

public static class OfdStateText
{
    public static List<OfdCashRegisterState> Parse(string? text)
    {
        var states = new List<OfdCashRegisterState>();
        if (string.IsNullOrEmpty(text))
            return states;

        OfdCashRegisterState? current = null;

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim('\r', ' ', '\t', '\uFEFF');
            if (line.Length == 0)
                continue;

            if (IsSection(line))
            {
                AddIfHasSerial(states, current);
                current = StartSection(line);
                continue;
            }

            if (current is null)
                continue;

            Apply(current, line);
        }

        AddIfHasSerial(states, current);
        return states;
    }

    // Frontol: пустой SerialNmber — слот без кассы, в fc его не передаём.
    private static void AddIfHasSerial(List<OfdCashRegisterState> states, OfdCashRegisterState? state)
    {
        if (state is null || string.IsNullOrWhiteSpace(state.SerialNumber))
            return;

        states.Add(state);
    }

    private static bool IsSection(string line) =>
        line.Length >= 3 && line[0] == '[' && line[^1] == ']';

    private static OfdCashRegisterState? StartSection(string line)
    {
        var idText = line[1..^1].Trim();
        if (!int.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var deviceId))
            return null;

        return new OfdCashRegisterState { DeviceId = deviceId };
    }

    // В файле опечатки Frontol: SerialNmber и Addres.
    private static void Apply(OfdCashRegisterState state, string line)
    {
        var separator = line.IndexOf('=');
        if (separator <= 0)
            return;

        var key = line[..separator].Trim();
        var value = line[(separator + 1)..].Trim();

        switch (key)
        {
            case "FNBufferAge":
                state.FnBufferAge = value;
                break;
            case "FNExpDate":
                state.FnExpDate = value;
                break;
            case "FNExpDateValid":
                state.FnExpDateValid = Int(value);
                break;
            case "SerialNmber":
                state.SerialNumber = value;
                break;
            case "State":
                state.State = Int(value);
                break;
            case "FNError":
                state.FnError = Int(value);
                break;
            case "OFDLastError":
                state.OfdLastError = Int(value);
                break;
            case "NetworkError":
                state.NetworkError = Int(value);
                break;
            case "FNErrorText":
                state.FnErrorText = value;
                break;
            case "OFDLastErrorText":
                state.OfdLastErrorText = value;
                break;
            case "NetworkErrorText":
                state.NetworkErrorText = value;
                break;
            case "DocsCount":
                state.DocsCount = Int(value);
                break;
            case "NeedNotify":
                state.NeedNotify = Int(value);
                break;
            case "NeedFNDurationNotify":
                state.NeedFnDurationNotify = Int(value);
                break;
            case "MessageCaption":
                state.MessageCaption = value;
                break;
            case "MessageText":
                state.MessageText = value;
                break;
            case "MessageFNDurationCaption":
                state.MessageFnDurationCaption = value;
                break;
            case "MessageFNDurationText":
                state.MessageFnDurationText = value;
                break;
            case "LastErrorDt":
                state.LastErrorDt = value;
                break;
            case "MessageFNSended":
                state.MessageFnSended = value;
                break;
            case "UserName":
                state.UserName = value;
                break;
            case "Addres":
                state.Address = value;
                break;
            case "INN":
                state.Inn = value;
                break;
            case "KKMName":
                state.KkmName = value;
                break;
            case "KKMModel":
                state.KkmModel = value;
                break;
        }
    }

    private static int Int(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;
}
