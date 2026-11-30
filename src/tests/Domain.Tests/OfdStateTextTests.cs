using Domain.Frontol;

namespace Domain.Tests;

[TestFixture]
public class OfdStateTextTests
{
    [Test]
    public void Parse_берет_кассу_с_серийным_номером_и_пропускает_пустой()
    {
        var states = OfdStateText.Parse(
            "[2159937]\r\n" +
            "SerialNmber=\r\n" +
            "KKMName=\r\n" +
            "\r\n" +
            "[2160045]\r\n" +
            "FNBufferAge=30.12.1899\r\n" +
            "FNExpDate=05.05.2027\r\n" +
            "FNExpDateValid=1\r\n" +
            "SerialNmber=00109321306860\r\n" +
            "State=0\r\n" +
            "FNError=0\r\n" +
            "OFDLastError=2\r\n" +
            "NetworkError=0\r\n" +
            "FNErrorText=\r\n" +
            "OFDLastErrorText=нет связи\r\n" +
            "NetworkErrorText=\r\n" +
            "DocsCount=4\r\n" +
            "NeedNotify=1\r\n" +
            "NeedFNDurationNotify=0\r\n" +
            "MessageCaption=заголовок\r\n" +
            "MessageText=текст\r\n" +
            "MessageFNDurationCaption=\r\n" +
            "MessageFNDurationText=\r\n" +
            "LastErrorDt=30.12.1899\r\n" +
            "MessageFNSended=30.12.1899\r\n" +
            "UserName=ип жарков а.е.\r\n" +
            "Addres=город\r\n" +
            "INN=246104058720\r\n" +
            "KKMName=11\r\n" +
            "KKMModel=АТОЛ 1Ф\r\n" +
            "\r\n" +
            "[11]\r\n" +
            "SerialNmber=   \r\n");

        Assert.That(states, Has.Count.EqualTo(1));
        var state = states[0];
        Assert.That(state.DeviceId, Is.EqualTo(2160045));
        Assert.That(state.SerialNumber, Is.EqualTo("00109321306860"));
        Assert.That(state.FnBufferAge, Is.EqualTo("30.12.1899"));
        Assert.That(state.FnExpDate, Is.EqualTo("05.05.2027"));
        Assert.That(state.FnExpDateValid, Is.EqualTo(1));
        Assert.That(state.State, Is.EqualTo(0));
        Assert.That(state.OfdLastError, Is.EqualTo(2));
        Assert.That(state.OfdLastErrorText, Is.EqualTo("нет связи"));
        Assert.That(state.DocsCount, Is.EqualTo(4));
        Assert.That(state.NeedNotify, Is.EqualTo(1));
        Assert.That(state.MessageCaption, Is.EqualTo("заголовок"));
        Assert.That(state.MessageText, Is.EqualTo("текст"));
        Assert.That(state.UserName, Is.EqualTo("ип жарков а.е."));
        Assert.That(state.Address, Is.EqualTo("город"));
        Assert.That(state.Inn, Is.EqualTo("246104058720"));
        Assert.That(state.KkmName, Is.EqualTo("11"));
        Assert.That(state.KkmModel, Is.EqualTo("АТОЛ 1Ф"));
    }

    [Test]
    public void Parse_пропускает_секцию_без_номера_устройства()
    {
        var states = OfdStateText.Parse("[abc]\r\nSerialNmber=001\r\n");

        Assert.That(states, Is.Empty);
    }

    [Test]
    public void Parse_пустой_текст_дает_пустой_список()
    {
        Assert.That(OfdStateText.Parse(null), Is.Empty);
        Assert.That(OfdStateText.Parse(""), Is.Empty);
    }
}
