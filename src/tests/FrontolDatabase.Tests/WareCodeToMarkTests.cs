using Domain.Frontol.Enums;
using Domain.Frontol.Interfaces;
using FrontolDatabase.Entitys;
using FrontolDatabase.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;

namespace FrontolDatabase.Tests;

[TestFixture]
public class WareCodeToMarkTests
{
    private MainDbCtx _db = null!;
    private SettingsRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        var options = new DbContextOptionsBuilder<MainDbCtx>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _db = new MainDbCtx(options);
        _db.Settings = _db.Set<Settings>();
        _repository = new SettingsRepository(
            new Mock<ILogger<SettingsRepository>>().Object,
            _db,
            new Mock<IFrontolMainDb>().Object);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task Нет_строки_режим_0()
    {
        var result = await _repository.WareCodeToMark();

        Assert.That(result.IsSuccess, Is.True);
        Assert.That(result.Value, Is.EqualTo(WareCodeToMarkMode.Code));
    }

    [Test]
    public async Task Повтор_NAME_берётся_у_меньшего_Id()
    {
        _db.Settings!.Add(new Settings { Id = 20, Name = "WareCodeToMark", Value = "1" });
        _db.Settings.Add(new Settings { Id = 5, Name = "WareCodeToMark", Value = "2" });
        await _db.SaveChangesAsync();

        var result = await _repository.WareCodeToMark();

        Assert.That(result.Value, Is.EqualTo(WareCodeToMarkMode.Padded));
    }

    [Test]
    public async Task Пробелы_вокруг_значения_не_мешают()
    {
        _db.Settings!.Add(new Settings { Id = 1, Name = "WareCodeToMark", Value = " 1 " });
        await _db.SaveChangesAsync();

        var result = await _repository.WareCodeToMark();

        Assert.That(result.Value, Is.EqualTo(WareCodeToMarkMode.Mark));
    }

    [Test]
    public async Task Неизвестное_значение_ошибка()
    {
        _db.Settings!.Add(new Settings { Id = 1, Name = "WareCodeToMark", Value = "9" });
        await _db.SaveChangesAsync();

        var result = await _repository.WareCodeToMark();

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error, Does.Contain("9"));
    }

    [Test]
    public async Task Закрытая_таблица_ошибка()
    {
        _db.Settings = null;

        var result = await _repository.WareCodeToMark();

        Assert.That(result.IsSuccess, Is.False);
    }
}
