using System.Text.Json;
using CSharpFunctionalExtensions;
using Domain.Frontol.Enums;
using Domain.Frontol.Models.Wares;
using FrontolDatabase.Entitys;

namespace FrontolDatabase.Mapping;

// APPENDWARE: режимы 0 и 2 ищут запись по CODE. В режиме 2 нули слева снимаются до поиска.
// Режим 1 ищет по MARK и не меняет CODE живой строки.
internal sealed class WareLoadPlan
{
    private const int MarkLimit = 20;

    private WareLoadPlan(
        WareCodeToMarkMode mode,
        IReadOnlyList<Row> groups,
        IReadOnlyList<Row> wares)
    {
        Mode = mode;
        Groups = groups;
        Wares = wares;
    }

    public WareCodeToMarkMode Mode { get; }
    public IReadOnlyList<Row> Groups { get; }
    public IReadOnlyList<Row> Wares { get; }

    private bool ByMark => Mode == WareCodeToMarkMode.Mark;

    public static Result<WareLoadPlan> Create(
        WareCodeToMarkMode mode,
        IReadOnlyList<WareGroup> groups,
        IReadOnlyList<WareItem> wares)
    {
        var plannedGroups = new List<Row>();
        foreach (var group in groups)
        {
            var planned = PlanGroup(mode, group);
            if (planned.Error != null)
                return Result.Failure<WareLoadPlan>(planned.Error);
            if (planned.Value != null)
                plannedGroups.Add(planned.Value);
        }

        var plannedWares = new List<Row>();
        foreach (var ware in wares)
        {
            var planned = PlanWare(mode, ware);
            if (planned.Error != null)
                return Result.Failure<WareLoadPlan>(planned.Error);
            if (planned.Value != null)
                plannedWares.Add(planned.Value);
        }

        // Повтор в этом же пакете ещё не лежит в списке из базы и создал бы вторую строку.
        var byMark = mode == WareCodeToMarkMode.Mark;
        return Result.Success(new WareLoadPlan(
            mode,
            LastWins(byMark, plannedGroups),
            LastWins(byMark, plannedWares)));
    }

    private static List<Row> LastWins(bool byMark, List<Row> items)
    {
        var indexByKey = new Dictionary<string, int>();
        var result = new List<Row>();
        foreach (var item in items)
        {
            var key = byMark ? item.Mark : item.Code.ToString();
            if (indexByKey.TryGetValue(key, out var index))
            {
                result[index] = item;
                continue;
            }

            indexByKey[key] = result.Count;
            result.Add(item);
        }

        return result;
    }

    public IReadOnlyList<int> Codes()
    {
        return Items()
            .Select(item => item.Code)
            .Concat(Items().Where(item => item.HasParent).Select(item => item.ParentCode))
            .Where(code => code != 0)
            .Distinct()
            .ToList();
    }

    public IReadOnlyList<string> Marks()
    {
        return Items()
            .Select(item => item.Mark)
            .Concat(Items().Where(item => item.HasParent).Select(item => item.ParentMark))
            .Where(mark => mark.Length > 0)
            .Distinct()
            .ToList();
    }

    public string? Reject(IReadOnlyList<SprT> rows) =>
        TypeConflict(rows) ?? MissingParent(rows);

    public SprT? Existing(Row planned, IReadOnlyList<SprT> rows)
    {
        if (!ByMark)
        {
            return rows
                .Where(row => row.Code == planned.Code && SameKind(row, planned.IsWare))
                .MinBy(row => row.Id);
        }

        return rows
            .Where(row => row.Mark == planned.Mark)
            .MinBy(row => row.Id);
    }

    public Dictionary<string, SprT> Parents(IReadOnlyList<SprT> rows)
    {
        var parents = new Dictionary<string, SprT>();
        foreach (var row in rows.Where(row => row.Deleted == 0 && row.IsWare <= 0))
        {
            var key = RowKey(row);
            if (key.Length == 0)
                continue;
            if (!parents.TryGetValue(key, out var current) || row.Id < current.Id)
                parents[key] = row;
        }

        return parents;
    }

    public int Code(Row planned, SprT? existing, Func<int> next)
    {
        var rewrite = existing == null || !ByMark || existing.Deleted != 0;
        if (!rewrite)
            return existing!.Code;
        if (!planned.GenerateCode)
            return planned.Code;

        return next();
    }

    public CodeAllocator Allocator(int maxCode) =>
        new(maxCode, Items().Where(item => !item.GenerateCode && item.Code > 0).Select(item => item.Code));

    public string Key(Row planned) =>
        ByMark ? planned.Mark : planned.Code.ToString();

    public void AssignParent(SprT row, Row planned, IReadOnlyDictionary<string, SprT> parents)
    {
        var key = ByMark ? planned.ParentMark : planned.ParentCode.ToString();
        if (!planned.HasParent || !parents.TryGetValue(key, out var parent))
        {
            row.ParentId = 0;
            row.HierLevel = 0;
            return;
        }

        row.ParentId = parent.Id;
        row.HierLevel = (parent.HierLevel ?? 0) + 1;
    }

    // Родитель из этой пачки получает уровень раньше потомка.
    public List<Row> ParentsFirst()
    {
        var pending = Groups.ToList();
        var ready = new List<Row>();
        while (pending.Count > 0)
        {
            var index = pending.FindIndex(item =>
                !item.HasParent || pending.All(other => Key(other) != ParentKey(item)));
            if (index < 0)
                index = 0;

            ready.Add(pending[index]);
            pending.RemoveAt(index);
        }

        return ready;
    }

    private IEnumerable<Row> Items() => Groups.Concat(Wares);

    private string? TypeConflict(IReadOnlyList<SprT> rows)
    {
        if (!ByMark)
            return null;

        foreach (var planned in Items())
        {
            var row = Existing(planned, rows);
            if (row != null && !SameKind(row, planned.IsWare))
                return $"Нельзя заменить товар группой и группу товаром, артикул {planned.Mark}";
        }

        return null;
    }

    private string? MissingParent(IReadOnlyList<SprT> rows)
    {
        foreach (var planned in Items())
        {
            if (!planned.HasParent)
                continue;

            var key = ParentKey(planned);
            var inBatch = Groups.Any(group => Key(group) == key);
            var inDb = rows.Any(row =>
                row.Deleted == 0 &&
                row.IsWare <= 0 &&
                RowKey(row) == key);
            if (!inBatch && !inDb)
                return $"Родитель \"{key}\" не найден или это товар";
        }

        return null;
    }

    private string ParentKey(Row planned) =>
        ByMark ? planned.ParentMark : planned.ParentCode.ToString();

    private string RowKey(SprT row) =>
        ByMark ? row.Mark : row.Code.ToString();

    private static bool SameKind(SprT row, bool isWare) =>
        isWare ? row.IsWare > 0 : row.IsWare <= 0;

    private static PlanResult PlanGroup(WareCodeToMarkMode mode, WareGroup group)
    {
        var text = group.GroupCode?.Trim() ?? string.Empty;
        if (text.Length == 0)
            return PlanResult.Skip();

        var parent = PlanParent(mode, group.ParentCode);
        if (parent.Error != null)
            return PlanResult.Fail(parent.Error);

        if (mode == WareCodeToMarkMode.Code)
        {
            var code = ParseCode(text);
            if (code == 0)
                return PlanResult.Skip();

            return PlanResult.Ok(CatalogRow(isWare: false, code, string.Empty, false, parent, group.Name, group.Extra));
        }

        if (mode == WareCodeToMarkMode.Padded)
        {
            if (!TryUnpad(text, out var code))
                return PlanResult.Fail($"Код группы не число: {text}");
            if (code <= 0)
                return PlanResult.Skip();

            return PlanResult.Ok(CatalogRow(isWare: false, code, string.Empty, false, parent, group.Name, group.Extra));
        }

        var length = TooLong(text, "Код группы");
        if (length != null)
            return PlanResult.Fail(length);

        var numeric = int.TryParse(text, out var parsed) && parsed > 0;
        return PlanResult.Ok(CatalogRow(
            isWare: false,
            numeric ? parsed : 0,
            text,
            !numeric,
            parent,
            group.Name,
            group.Extra));
    }

    private static PlanResult PlanWare(WareCodeToMarkMode mode, WareItem ware)
    {
        var parent = PlanParent(mode, ware.GroupCode);
        if (parent.Error != null)
            return PlanResult.Fail(parent.Error);

        var text = ware.WareCode?.Trim() ?? string.Empty;

        if (mode == WareCodeToMarkMode.Code)
        {
            var code = ParseCode(text);
            if (code == 0)
                return PlanResult.Skip();

            return PlanResult.Ok(CatalogRow(true, code, string.Empty, false, parent, ware.Name, ware.Extra));
        }

        if (mode == WareCodeToMarkMode.Padded)
        {
            if (text.Length == 0)
                return PlanResult.Skip();
            if (!TryUnpad(text, out var code))
                return PlanResult.Fail($"Код товара не число: {text}");
            if (code <= 0)
                return PlanResult.Skip();

            return PlanResult.Ok(CatalogRow(true, code, string.Empty, false, parent, ware.Name, ware.Extra));
        }

        var mark = MarkOf(ware.Extra);
        var numeric = int.TryParse(text, out var parsed) && parsed > 0;
        if (!numeric && mark.Length == 0)
            return PlanResult.Skip();

        var length = TooLong(mark, "Артикул товара");
        if (length != null)
            return PlanResult.Fail(length);
        if (mark.Length == 0)
            return PlanResult.Fail("Для товара не задан артикул");

        return PlanResult.Ok(CatalogRow(true, numeric ? parsed : 0, mark, !numeric, parent, ware.Name, ware.Extra));
    }

    private static ParentPlan PlanParent(WareCodeToMarkMode mode, string? parentCode)
    {
        var text = parentCode?.Trim() ?? string.Empty;
        if (text.Length == 0)
            return ParentPlan.None();

        if (mode == WareCodeToMarkMode.Code)
        {
            var code = ParseCode(text);
            return code == 0 ? ParentPlan.None() : ParentPlan.Ok(new ParentLink(true, code, string.Empty));
        }

        if (mode == WareCodeToMarkMode.Padded)
        {
            if (!TryUnpad(text, out var code))
                return ParentPlan.Fail($"Код родителя не число: {text}");
            if (code <= 0)
                return ParentPlan.None();

            return ParentPlan.Ok(new ParentLink(true, code, string.Empty));
        }

        var length = TooLong(text, "Код родителя");
        if (length != null)
            return ParentPlan.Fail(length);

        return ParentPlan.Ok(new ParentLink(true, 0, text));
    }

    private static Row CatalogRow(
        bool isWare,
        int code,
        string mark,
        bool generate,
        ParentPlan parent,
        string name,
        JsonElement extra)
    {
        var link = parent.Link;
        return new Row
        {
            IsWare = isWare,
            Code = code,
            Mark = mark,
            GenerateCode = generate,
            HasParent = link.HasParent,
            ParentCode = link.Code,
            ParentMark = link.Mark,
            Name = name,
            Extra = extra
        };
    }

    private static string MarkOf(JsonElement extra)
    {
        if (extra.ValueKind != JsonValueKind.Object || !extra.TryGetProperty("mark", out var value))
            return string.Empty;
        return value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() ?? string.Empty : string.Empty;
    }

    private static int ParseCode(string value) =>
        int.TryParse(value, out var code) ? code : 0;

    private static string? TooLong(string value, string what) =>
        value.Length > MarkLimit ? $"{what} длиннее 20 знаков" : null;

    private static bool TryUnpad(string text, out int code)
    {
        var digits = text.Trim().TrimStart('0');
        if (digits.Length == 0)
        {
            code = 0;
            return true;
        }

        return int.TryParse(digits, out code);
    }

    private readonly record struct PlanResult(Row? Value, string? Error)
    {
        public static PlanResult Skip() => new(null, null);
        public static PlanResult Fail(string error) => new(null, error);
        public static PlanResult Ok(Row value) => new(value, null);
    }

    private readonly record struct ParentPlan(ParentLink Link, string? Error)
    {
        public static ParentPlan None() => new(ParentLink.Empty, null);
        public static ParentPlan Fail(string error) => new(ParentLink.Empty, error);
        public static ParentPlan Ok(ParentLink link) => new(link, null);
    }

    private sealed record ParentLink(bool HasParent, int Code, string Mark)
    {
        public static ParentLink Empty { get; } = new(false, 0, string.Empty);
    }

    internal sealed class Row
    {
        public bool IsWare { get; init; }
        public int Code { get; init; }
        public string Mark { get; init; } = string.Empty;
        public bool GenerateCode { get; init; }
        public bool HasParent { get; init; }
        public int ParentCode { get; init; }
        public string ParentMark { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public JsonElement Extra { get; init; }
    }

    internal sealed class CodeAllocator
    {
        private readonly HashSet<int> _used;
        private int _cursor;

        public CodeAllocator(int maxCode, IEnumerable<int> reserved)
        {
            _cursor = maxCode;
            _used = [.. reserved];
        }

        public int Next()
        {
            do
            {
                _cursor++;
            }
            while (_cursor <= 0 || _used.Contains(_cursor));

            _used.Add(_cursor);
            return _cursor;
        }
    }
}
