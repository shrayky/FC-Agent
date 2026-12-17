using System.Text.Json;
using CSharpFunctionalExtensions;
using Domain.Frontol.Enums;
using Domain.Frontol.Interfaces;
using Domain.Frontol.Models.Wares;
using FrontolDatabase.Entitys;
using FrontolDatabase.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;

namespace FrontolDatabase.Tests;

[TestFixture]
public class WaresRepositoryTests
{
    private MainDbCtx _db = null!;
    private WaresRepository _repository = null!;
    private Mock<IFrontolSettings> _settings = null!;
    private int _nextId = 9000;

    [SetUp]
    public async Task SetUp()
    {
        var options = new DbContextOptionsBuilder<MainDbCtx>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _db = new MainDbCtx(options);
        _db.Wares = _db.Set<SprT>();
        _db.Remains = _db.Set<Remain>();
        _db.RemainDs = _db.Set<RemainD>();
        _db.PriceDatas = _db.Set<PriceData>();
        _db.BarCodes = _db.Set<BarCode>();
        _db.TaxGroups = _db.Set<TaxGroup>();
        _db.PrintGroups = _db.Set<PrintGroup>();

        _db.Wares.Add(new SprT { Id = 1, Code = 1, Name = "группа", IsWare = 0, Deleted = 0 });
        await _db.SaveChangesAsync();

        _nextId = 9000;
        var mainDb = new Mock<IFrontolMainDb>();
        mainDb.Setup(m => m.NextChangeId()).Returns(() => Task.FromResult(_nextId++));
        _settings = new Mock<IFrontolSettings>();
        _settings.Setup(s => s.WareCodeToMark()).ReturnsAsync(Result.Success(WareCodeToMarkMode.Code));

        _repository = new WaresRepository(
            new Mock<ILogger<WaresRepository>>().Object,
            _db,
            mainDb.Object,
            _settings.Object);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task Apply_группа_и_товар_ставит_ParentId()
    {
        var result = await _repository.Apply(
            [Group("1", "напитки")],
            [Ware(10, "1", "кола")]);

        Assert.That(result.IsSuccess, Is.True);
        var group = _db.Wares!.Single(w => w.Code == 1 && w.IsWare == 0);
        var ware = _db.Wares!.Single(w => w.Code == 10 && w.IsWare == 1);
        Assert.That(ware.ParentId, Is.EqualTo(group.Id));
        Assert.That(group.RewardVal, Is.EqualTo(0));
        Assert.That(ware.RewardVal, Is.EqualTo(0));
    }

    [Test]
    public async Task Apply_повторная_запись_не_затирает_RewardVal()
    {
        _db.Wares!.Add(new SprT { Id = 100, Code = 10, Name = "кола", IsWare = 1, RewardVal = 12.5 });
        await _db.SaveChangesAsync();

        var result = await _repository.Apply([], [Ware(10, "1", "кола новая")]);

        Assert.That(result.IsSuccess, Is.True);
        var ware = _db.Wares!.Single(w => w.Code == 10 && w.IsWare == 1);
        Assert.That(ware.RewardVal, Is.EqualTo(12.5));
        Assert.That(ware.Name, Is.EqualTo("кола новая"));
    }

    [Test]
    public async Task Apply_rewardVal_из_extra_пишется_и_при_обновлении()
    {
        _db.Wares!.Add(new SprT { Id = 100, Code = 10, Name = "кола", IsWare = 1, RewardVal = 12.5 });
        await _db.SaveChangesAsync();

        var extra = Extra("""{"rewardVal":3.5}""");
        var result = await _repository.Apply([], [Ware(10, "1", "кола", extra)]);

        Assert.That(result.IsSuccess, Is.True);
        Assert.That(_db.Wares!.Single(w => w.Code == 10).RewardVal, Is.EqualTo(3.5));
    }

    [Test]
    public async Task Apply_цена_без_остатка_пишет_Remain_и_PriceData()
    {
        var extra = Extra("""{"price":99.5}""");

        var result = await _repository.Apply([], [Ware(10, "1", "кола", extra)]);

        Assert.That(result.IsSuccess, Is.True);
        var ware = _db.Wares!.Single(w => w.Code == 10);
        var remain = _db.Remains!.Single(r => r.WareId == ware.Id);
        Assert.That(remain.UseRemain, Is.EqualTo(0));
        var price = _db.PriceDatas!.Single(p => p.RemainId == remain.Id);
        Assert.That(price.Price, Is.EqualTo(99.5));
        Assert.That(price.ActDateTime, Is.EqualTo(new DateTime(1899, 12, 30)));
    }

    [Test]
    public async Task Apply_loadRemain_пишет_RemainD()
    {
        var extra = Extra("""{"loadRemain":true,"remainQuantity":5}""");

        var result = await _repository.Apply([], [Ware(10, "1", "кола", extra)]);

        Assert.That(result.IsSuccess, Is.True);
        var ware = _db.Wares!.Single(w => w.Code == 10);
        var remain = _db.Remains!.Single(r => r.WareId == ware.Id);
        Assert.That(remain.UseRemain, Is.EqualTo(1));
        var delta = _db.RemainDs!.Single(d => d.RemainId == remain.Id);
        Assert.That(delta.Delta, Is.EqualTo(5));
        Assert.That(delta.DType, Is.EqualTo(1));
        Assert.That(delta.DocumentId, Is.EqualTo(0));
    }

    [Test]
    public async Task Apply_штрихкод_удаляет_старую_строку_по_значению()
    {
        _db.Wares!.Add(new SprT { Id = 100, Code = 1, Name = "старый", IsWare = 1 });
        _db.BarCodes!.Add(new BarCode { Id = 50, WareId = 100, Barcode = "460123", Factor = 1 });
        await _db.SaveChangesAsync();

        var extra = Extra("""{"barcodes":[{"barcode":"460123","factor":1}]}""");
        var result = await _repository.Apply([], [Ware(2, "1", "новый", extra)]);

        Assert.That(result.IsSuccess, Is.True);
        var ware = _db.Wares!.Single(w => w.Code == 2);
        var rows = _db.BarCodes!.Where(b => b.Barcode == "460123").ToList();
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0].WareId, Is.EqualTo(ware.Id));
    }

    [Test]
    public async Task Apply_повтор_кода_в_пакете_оставляет_последний()
    {
        var result = await _repository.Apply(
            [],
            [Ware(10, "1", "первая"), Ware(10, "1", "вторая")]);

        Assert.That(result.IsSuccess, Is.True);
        var wares = _db.Wares!.Where(row => row.Code == 10 && row.IsWare == 1).ToList();
        Assert.That(wares, Has.Count.EqualTo(1));
        Assert.That(wares[0].Name, Is.EqualTo("вторая"));
    }

    [Test]
    public async Task Apply_повтор_артикула_в_пакете_оставляет_последний()
    {
        Mode(WareCodeToMarkMode.Mark);

        var result = await _repository.Apply(
            [],
            [
                Ware(10, "", "первая", Extra("""{"mark":"COLA"}""")),
                Ware(11, "", "вторая", Extra("""{"mark":"COLA"}"""))
            ]);

        Assert.That(result.IsSuccess, Is.True);
        var wares = _db.Wares!.Where(row => row.Mark == "COLA" && row.IsWare == 1).ToList();
        Assert.That(wares, Has.Count.EqualTo(1));
        Assert.That(wares[0].Name, Is.EqualTo("вторая"));
        Assert.That(wares[0].Code, Is.EqualTo(11));
    }

    [Test]
    public async Task Apply_без_родителя_не_записывает_пачку()
    {
        var result = await _repository.Apply([], [Ware(10, "99", "кола")]);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(_db.Wares!.Any(row => row.Code == 10), Is.False);
    }

    [Test]
    public async Task Apply_режим_1_ищет_товар_по_артикулу_и_не_меняет_код()
    {
        Mode(WareCodeToMarkMode.Mark);
        _db.Wares!.Add(new SprT { Id = 100, Code = 15, Mark = "COLA", Name = "старая", IsWare = 1, Deleted = 0 });
        await _db.SaveChangesAsync();

        var result = await _repository.Apply(
            [Group("GRP", "напитки")],
            [Ware(40, "GRP", "кола", Extra("""{"mark":"COLA"}"""))]);

        Assert.That(result.IsSuccess, Is.True);
        var ware = _db.Wares!.Single(row => row.Mark == "COLA" && row.IsWare == 1);
        var group = _db.Wares!.Single(row => row.Mark == "GRP" && row.IsWare == 0);
        Assert.That(ware.Code, Is.EqualTo(15));
        Assert.That(ware.Name, Is.EqualTo("кола"));
        Assert.That(ware.ParentId, Is.EqualTo(group.Id));
    }

    [Test]
    public async Task Apply_режим_1_группе_без_числа_назначает_код()
    {
        Mode(WareCodeToMarkMode.Mark);

        var first = await _repository.Apply([Group("ABC", "чай")], []);
        var created = _db.Wares!.Single(row => row.Mark == "ABC");
        var second = await _repository.Apply([Group("ABC", "чай новый")], []);

        Assert.That(first.IsSuccess, Is.True);
        Assert.That(second.IsSuccess, Is.True);
        Assert.That(_db.Wares!.Count(row => row.Mark == "ABC"), Is.EqualTo(1));
        Assert.That(created.Code, Is.GreaterThan(0));
        Assert.That(created.Name, Is.EqualTo("чай новый"));
    }

    [Test]
    public async Task Apply_режим_1_удалённую_строку_переписывает_кодом()
    {
        Mode(WareCodeToMarkMode.Mark);
        _db.Wares!.Add(new SprT { Id = 100, Code = 15, Mark = "COLA", IsWare = 1, Deleted = 1 });
        await _db.SaveChangesAsync();

        var result = await _repository.Apply([], [Ware(40, "", "кола", Extra("""{"mark":"COLA"}"""))]);

        Assert.That(result.IsSuccess, Is.True);
        var ware = _db.Wares!.Single(row => row.Id == 100);
        Assert.That(ware.Code, Is.EqualTo(40));
        Assert.That(ware.Deleted, Is.EqualTo(0));
    }

    [Test]
    public async Task Apply_режим_2_ищет_по_числу_без_нулей()
    {
        Mode(WareCodeToMarkMode.Padded);
        _db.Wares!.Add(new SprT { Id = 50, Code = 5, Mark = "ART", Name = "старый", IsWare = 0, Deleted = 0 });
        await _db.SaveChangesAsync();

        var first = await _repository.Apply(
            [Group("0000000005", "чай")],
            [Ware(123, "0000000005", "кола")]);
        var second = await _repository.Apply([Group("5", "чай новый")], []);

        Assert.That(first.IsSuccess, Is.True);
        Assert.That(second.IsSuccess, Is.True);
        var group = _db.Wares!.Single(row => row.Id == 50);
        Assert.That(group.Code, Is.EqualTo(5));
        Assert.That(group.Mark, Is.EqualTo("ART"));
        Assert.That(group.Name, Is.EqualTo("чай новый"));
        Assert.That(_db.Wares!.Count(row => row.Code == 5 && row.IsWare == 0), Is.EqualTo(1));
        var ware = _db.Wares!.Single(row => row.Code == 123);
        Assert.That(ware.Mark, Is.Empty);
        Assert.That(ware.ParentId, Is.EqualTo(group.Id));
    }

    [Test]
    public async Task Apply_режим_1_не_меняет_вид_записи()
    {
        Mode(WareCodeToMarkMode.Mark);
        _db.Wares!.Add(new SprT { Id = 100, Code = 9, Mark = "ABC", IsWare = 1, Deleted = 0 });
        await _db.SaveChangesAsync();

        var result = await _repository.Apply([Group("ABC", "группа")], []);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(_db.Wares!.Count(row => row.Mark == "ABC"), Is.EqualTo(1));
    }

    [Test]
    public async Task Apply_артикул_длиннее_20_знаков_не_пишет_пачку()
    {
        Mode(WareCodeToMarkMode.Mark);

        var result = await _repository.Apply([Group(new string('A', 21), "длинная")], []);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(_db.Wares!.Any(row => row.Name == "длинная"), Is.False);
    }

    private void Mode(WareCodeToMarkMode mode) =>
        _settings.Setup(s => s.WareCodeToMark()).ReturnsAsync(Result.Success(mode));

    private static WareGroup Group(string code, string name) => new()
    {
        GroupCode = code,
        Name = name
    };

    private static WareItem Ware(int code, string groupCode, string name, JsonElement extra = default) =>
        Ware(code.ToString(), groupCode, name, extra);

    private static WareItem Ware(string code, string groupCode, string name, JsonElement extra = default) => new()
    {
        WareCode = code,
        GroupCode = groupCode,
        Name = name,
        Extra = extra
    };

    private static JsonElement Extra(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
