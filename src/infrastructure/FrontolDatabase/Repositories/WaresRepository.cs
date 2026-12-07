using System.Linq.Expressions;
using System.Text.Json;
using CSharpFunctionalExtensions;
using Domain.Frontol.Enums;
using Domain.Frontol.Interfaces;
using Domain.Frontol.Models.Wares;
using FrontolDatabase.Entitys;
using FrontolDatabase.Mapping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FrontolDatabase.Repositories;

public class WaresRepository : IFrontolWares
{
    private static readonly DateTime EmptyActDateTime = new(1899, 12, 30);

    private readonly ILogger<WaresRepository> _logger;
    private readonly MainDbCtx _ctx;
    private readonly IFrontolMainDb _mainDb;
    private readonly IFrontolSettings _settings;

    public WaresRepository(
        ILogger<WaresRepository> logger,
        MainDbCtx ctx,
        IFrontolMainDb mainDb,
        IFrontolSettings settings)
    {
        _logger = logger;
        _ctx = ctx;
        _mainDb = mainDb;
        _settings = settings;
    }

    public async Task<Result> Apply(IReadOnlyList<WareGroup> groups, IReadOnlyList<WareItem> wares)
    {
        try
        {
            if (_ctx.Wares == null)
                return Result.Failure("Не удалось открыть SPRT");

            var mode = await _settings.WareCodeToMark();
            if (mode.IsFailure)
                return Result.Failure(mode.Error);

            var plan = WareLoadPlan.Create(mode.Value, groups, wares);
            if (plan.IsFailure)
                return Result.Failure(plan.Error);

            var batch = plan.Value;
            var rows = await LoadRows(batch);
            var rejected = batch.Reject(rows);
            if (rejected != null)
                return Result.Failure(rejected);

            var taxByCode = await LoadTaxGroups(groups, wares);
            var printByCode = await LoadPrintGroups(groups, wares);
            var parents = batch.Parents(rows);
            var allocator = await Allocator(batch);

            foreach (var planned in batch.Groups)
            {
                var existing = batch.Existing(planned, rows);
                var code = batch.Code(planned, existing, allocator.Next);
                var row = await UpsertSprT(existing, code, planned, batch.Mode, taxByCode, printByCode);
                parents[batch.Key(planned)] = row;
            }

            foreach (var planned in batch.ParentsFirst())
                batch.AssignParent(parents[batch.Key(planned)], planned, parents);

            foreach (var planned in batch.Wares)
            {
                var existing = batch.Existing(planned, rows);
                var code = batch.Code(planned, existing, allocator.Next);
                var row = await UpsertSprT(existing, code, planned, batch.Mode, taxByCode, printByCode);
                batch.AssignParent(row, planned, parents);
                await ApplyBarcodes(row.Id, planned.Extra);
                await ApplyRemainAndPrice(row.Id, planned.Extra);
            }

            await _ctx.SaveChangesAsync();
            return Result.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Ошибка записи справочника в Frontol");
            return Result.Failure(ex.Message);
        }
    }

    private async Task<WareLoadPlan.CodeAllocator> Allocator(WareLoadPlan plan)
    {
        var needsCode = plan.Groups.Concat(plan.Wares).Any(item => item.GenerateCode);
        if (!needsCode)
            return plan.Allocator(0);

        var max = await _ctx.Wares!.MaxAsync(row => (int?)row.Code) ?? 0;
        return plan.Allocator(max);
    }

    private async Task<SprT> UpsertSprT(
        SprT? existing,
        int code,
        WareLoadPlan.Row planned,
        WareCodeToMarkMode mode,
        Dictionary<int, int> taxByCode,
        Dictionary<int, int> printByCode)
    {
        SprT row;
        var rewriteCode = existing == null || mode != WareCodeToMarkMode.Mark || existing.Deleted != 0;
        if (existing == null)
        {
            var id = await _mainDb.NextChangeId();
            row = new SprT
            {
                Id = id,
                Code = code,
                IsWare = planned.IsWare ? 1 : 0
            };
            _ctx.Wares!.Add(row);
        }
        else
        {
            row = existing;
            if (rewriteCode)
                row.Code = code;
        }

        row.Name = planned.Name;
        row.Mark = mode == WareCodeToMarkMode.Mark
            ? planned.Mark
            : ExtraString(planned.Extra, "mark", row.Mark);
        row.RewardVal = ExtraDouble(planned.Extra, "rewardVal", row.RewardVal);
        row.Flags = ExtraInt(planned.Extra, "flags", planned.IsWare ? 6 : 0);
        row.WareType = ExtraInt(planned.Extra, "wareType", 0);
        row.Measure = ExtraInt(planned.Extra, "measure", 0);
        row.ItemType = ExtraInt(planned.Extra, "itemType", 0);
        row.TaxGroupId = ResolveId(taxByCode, ExtraInt(planned.Extra, "taxGroupCode", 0));
        row.PrintGroupClose = ResolveId(printByCode, ExtraInt(planned.Extra, "printGroupCloseCode", 0));
        row.Deleted = 0;
        return row;
    }

    // Frontol: перед вставкой удаляем BARCODE с тем же значением, иначе касса держит чужой WareID.
    private async Task ApplyBarcodes(int wareId, JsonElement extra)
    {
        if (_ctx.BarCodes == null || extra.ValueKind != JsonValueKind.Object)
            return;
        if (!extra.TryGetProperty("barcodes", out var items) || items.ValueKind != JsonValueKind.Array)
            return;

        foreach (var item in items.EnumerateArray())
        {
            var value = ExtraString(item, "barcode", string.Empty);
            if (value == string.Empty)
                continue;

            var existing = await _ctx.BarCodes.Where(b => b.Barcode == value).ToListAsync();
            _ctx.BarCodes.RemoveRange(existing);

            var id = await _mainDb.NextChangeId();
            _ctx.BarCodes.Add(new BarCode
            {
                Id = id,
                WareId = wareId,
                Barcode = value,
                Factor = ExtraDouble(item, "factor", 1)
            });
        }
    }

    // Frontol: количества нет в Remain; начальный остаток — RemainD с DType=1. Цена всегда через RemainID.
    private async Task ApplyRemainAndPrice(int wareId, JsonElement extra)
    {
        var loadRemain = ExtraBool(extra, "loadRemain");
        var hasPrice = HasNumber(extra, "price");
        if (!loadRemain && !hasPrice)
            return;
        if (_ctx.Remains == null)
            return;

        var remain = await _ctx.Remains.FirstOrDefaultAsync(row =>
            row.WareId == wareId
            && row.AspectValue1Id == 0
            && row.AspectValue2Id == 0
            && row.AspectValue3Id == 0
            && row.AspectValue4Id == 0
            && row.AspectValue5Id == 0);

        if (remain == null)
        {
            var id = await _mainDb.NextChangeId();
            remain = new Remain
            {
                Id = id,
                WareId = wareId
            };
            _ctx.Remains.Add(remain);
        }

        remain.UseRemain = loadRemain ? 1 : 0;
        remain.Deleted = 0;

        if (loadRemain && _ctx.RemainDs != null)
        {
            var delta = ExtraDouble(extra, "remainQuantity", 0);
            var remainD = await _ctx.RemainDs.FirstOrDefaultAsync(row =>
                row.RemainId == remain.Id && row.DType == 1);
            if (remainD == null)
            {
                var id = await _mainDb.NextChangeId();
                remainD = new RemainD
                {
                    Id = id,
                    RemainId = remain.Id,
                    DType = 1,
                    DocumentId = 0
                };
                _ctx.RemainDs.Add(remainD);
            }

            remainD.Delta = delta;
        }

        if (hasPrice && _ctx.PriceDatas != null)
        {
            var act = ActDateTime(extra);
            var price = ExtraDouble(extra, "price", 0);
            var priceRow = await _ctx.PriceDatas.FirstOrDefaultAsync(row =>
                row.RemainId == remain.Id && row.ActDateTime == act);
            if (priceRow == null)
            {
                var id = await _mainDb.NextChangeId();
                priceRow = new PriceData
                {
                    Id = id,
                    RemainId = remain.Id,
                    ActDateTime = act
                };
                _ctx.PriceDatas.Add(priceRow);
            }

            priceRow.Price = price;
        }
    }

    private async Task<List<SprT>> LoadRows(WareLoadPlan plan)
    {
        if (plan.Mode == WareCodeToMarkMode.Mark)
            return await LoadBy(plan.Marks(), nameof(SprT.Mark));

        return await LoadBy(plan.Codes(), nameof(SprT.Code));
    }

    private async Task<List<SprT>> LoadBy<TKey>(IReadOnlyList<TKey> keys, string propertyName)
    {
        if (keys.Count == 0 || _ctx.Wares == null)
            return [];

        return await FirebirdQuery.Load(keys, FirebirdQuery.KeyBatch, batch =>
        {
            var parameter = Expression.Parameter(typeof(SprT), "w");
            var property = Expression.Property(parameter, propertyName);
            return _ctx.Wares.Where(FirebirdQuery.OrEquals<SprT, TKey>(parameter, property, batch));
        });
    }

    private async Task<Dictionary<int, int>> LoadTaxGroups(
        IReadOnlyList<WareGroup> groups,
        IReadOnlyList<WareItem> wares)
    {
        if (_ctx.TaxGroups == null)
            return [];

        var codes = ExtraCodes(groups, wares, "taxGroupCode");
        if (codes.Count == 0)
            return [];

        var rows = await FirebirdQuery.Load(codes, FirebirdQuery.KeyBatch, batch =>
        {
            var parameter = Expression.Parameter(typeof(TaxGroup), "t");
            var property = Expression.Property(parameter, nameof(TaxGroup.Code));
            return _ctx.TaxGroups!.Where(FirebirdQuery.OrEquals<TaxGroup, int>(parameter, property, batch));
        });
        return rows.ToDictionary(row => row.Code, row => row.Id);
    }

    private async Task<Dictionary<int, int>> LoadPrintGroups(
        IReadOnlyList<WareGroup> groups,
        IReadOnlyList<WareItem> wares)
    {
        if (_ctx.PrintGroups == null)
            return [];

        var codes = ExtraCodes(groups, wares, "printGroupCloseCode");
        if (codes.Count == 0)
            return [];

        var rows = await FirebirdQuery.Load(codes, FirebirdQuery.KeyBatch, batch =>
        {
            var parameter = Expression.Parameter(typeof(PrintGroup), "g");
            var property = Expression.Property(parameter, nameof(PrintGroup.Code));
            return _ctx.PrintGroups!.Where(FirebirdQuery.OrEquals<PrintGroup, int>(parameter, property, batch));
        });
        return rows.ToDictionary(row => row.Code, row => row.Id);
    }

    private static int ResolveId(Dictionary<int, int> byCode, int code) =>
        code != 0 && byCode.TryGetValue(code, out var id) ? id : 0;

    private static List<int> ExtraCodes(
        IReadOnlyList<WareGroup> groups,
        IReadOnlyList<WareItem> wares,
        string name)
    {
        return groups.Select(group => ExtraInt(group.Extra, name, 0))
            .Concat(wares.Select(ware => ExtraInt(ware.Extra, name, 0)))
            .Where(code => code != 0)
            .Distinct()
            .ToList();
    }

    private static int ExtraInt(JsonElement extra, string name, int fallback)
    {
        if (!TryProperty(extra, name, out var value))
            return fallback;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;
        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number)
            ? number
            : fallback;
    }

    private static double ExtraDouble(JsonElement extra, string name, double fallback)
    {
        if (!TryProperty(extra, name, out var value))
            return fallback;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : fallback;
    }

    private static bool ExtraBool(JsonElement extra, string name) =>
        TryProperty(extra, name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False && value.GetBoolean();

    private static string ExtraString(JsonElement extra, string name, string fallback)
    {
        if (!TryProperty(extra, name, out var value) || value.ValueKind != JsonValueKind.String)
            return fallback;
        return value.GetString() ?? fallback;
    }

    private static bool HasNumber(JsonElement extra, string name) =>
        TryProperty(extra, name, out var value) && value.ValueKind == JsonValueKind.Number;

    // Frontol: пустой ActDateTime записывается как 1899-12-30.
    private static DateTime ActDateTime(JsonElement extra)
    {
        if (!TryProperty(extra, name: "priceActDateTime", out var value)
            || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return EmptyActDateTime;
        if (value.ValueKind == JsonValueKind.String && DateTime.TryParse(value.GetString(), out var parsed))
            return parsed;
        return EmptyActDateTime;
    }

    private static bool TryProperty(JsonElement extra, string name, out JsonElement value)
    {
        value = default;
        return extra.ValueKind == JsonValueKind.Object && extra.TryGetProperty(name, out value);
    }
}
