using System.Linq.Expressions;
using CSharpFunctionalExtensions;
using Domain.Frontol.Enums;
using Domain.Frontol.Interfaces;
using Domain.Messages.Dto;
using FrontolDatabase.Entitys;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FrontolDatabase.Repositories;

public class SalesDocumentsRepository : IFrontolSalesDocuments
{
    private readonly ILogger<SalesDocumentsRepository> _logger;
    private readonly MainDbCtx _ctx;
    private readonly IFrontolSettings _settings;

    public SalesDocumentsRepository(
        ILogger<SalesDocumentsRepository> logger,
        MainDbCtx ctx,
        IFrontolSettings settings)
    {
        _logger = logger;
        _ctx = ctx;
        _settings = settings;
    }

    public async Task<Result<IReadOnlyList<SalesDocument>>> After(long lastDocumentNumber, int limit)
    {
        if (!TablesReady(out var error))
            return Result.Failure<IReadOnlyList<SalesDocument>>(error);

        if (limit <= 0)
            return Result.Success<IReadOnlyList<SalesDocument>>([]);

        try
        {
            var mode = await _settings.WareCodeToMark();
            if (mode.IsFailure)
                return Result.Failure<IReadOnlyList<SalesDocument>>(mode.Error);

            var today = DateTime.Today;
            var documents = await _ctx.Documents!
                .AsNoTracking()
                .Where(d =>
                    d.State == DocumentStateEnum.Closed &&
                    d.CloseDate >= today &&
                    d.Id > lastDocumentNumber &&
                    (d.ChequeType == ReceiptTypeEnum.Sell ||
                     d.ChequeType == ReceiptTypeEnum.ReturnSell ||
                     d.ChequeType == ReceiptTypeEnum.SellCorrection))
                .OrderBy(d => d.Id)
                .Take(limit)
                .ToListAsync();

            if (documents.Count == 0)
                return Result.Success<IReadOnlyList<SalesDocument>>([]);

            var ids = documents.Select(d => d.Id).ToList();
            var transactions = await FirebirdQuery.Load(ids, FirebirdQuery.KeyBatch, TransactionsByDocumentIdsQuery);
            var byDocument = transactions
                .GroupBy(t => t.DocumentId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var wareCodes = transactions
                .Where(IsPosition)
                .Select(t => t.WareCode)
                .Where(code => code != 0)
                .Distinct()
                .ToList();

            // Продажам нужны только код и наименование товара: берём их проекцией,
            // чтобы nullable-поля справочника Frontol не роняли чтение чеков.
            var waresByCode = new Dictionary<int, SalesWareRow>();

            if (wareCodes.Count > 0)
            {
                var wares = await FirebirdQuery.Load(wareCodes, FirebirdQuery.KeyBatch, WareNamesByCodesQuery);

                waresByCode = wares
                    .GroupBy(ware => ware.Code)
                    .ToDictionary(group => group.Key, group => group.First());
            }

            var parentIds = waresByCode.Values
                .Select(ware => ware.ParentId ?? 0)
                .Where(id => id != 0)
                .Distinct()
                .ToList();

            var groupsById = new Dictionary<int, SalesGroupRow>();
            if (parentIds.Count > 0)
            {
                var groups = await FirebirdQuery.Load(parentIds, FirebirdQuery.KeyBatch, GroupsByIdsQuery);
                groupsById = groups
                    .GroupBy(group => group.Id)
                    .ToDictionary(group => group.Key, group => group.First());
            }

            var cashierIds = documents
                .Select(d => d.CloseUserId ?? 0)
                .Where(id => id != 0)
                .Distinct()
                .ToList();

            var cashiers = cashierIds.Count == 0
                ? []
                : await FirebirdQuery.Load(cashierIds, FirebirdQuery.KeyBatch, CashiersByIdsQuery);
            var cashiersById = cashiers
                .GroupBy(p => p.Id)
                .ToDictionary(g => g.Key, g => g.First());

            var paymentCodes = transactions
                .Where(IsPayment)
                .Select(t => t.Info)
                .Distinct()
                .ToList();

            var paymentKinds = paymentCodes.Count == 0
                ? []
                : await FirebirdQuery.Load(paymentCodes, FirebirdQuery.KeyBatch, PaymentsByCodesQuery);
            var paymentsByCode = paymentKinds
                .GroupBy(p => p.Code)
                .ToDictionary(g => g.Key, g => g.First());

            var docKindIds = documents
                .Select(d => d.DocumentKindId)
                .Where(id => id != 0)
                .Distinct()
                .ToList();

            var docKinds = docKindIds.Count == 0
                ? []
                : await FirebirdQuery.Load(docKindIds, FirebirdQuery.KeyBatch, DocKindsByIdsQuery);
            var docKindsById = docKinds
                .GroupBy(k => k.Id)
                .ToDictionary(g => g.Key, g => g.First());

            IReadOnlyList<SalesDocument> result = documents
                .Select(document => Map(
                    document,
                    byDocument.GetValueOrDefault(document.Id) ?? [],
                    mode.Value,
                    waresByCode,
                    groupsById,
                    cashiersById,
                    paymentsByCode,
                    docKindsById))
                .ToList();

            return Result.Success(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Не удалось прочитать закрытые чеки из GDB");
            return Result.Failure<IReadOnlyList<SalesDocument>>(ex.Message);
        }
    }

    private bool TablesReady(out string error)
    {
        error = string.Empty;

        if (_ctx.Documents == null)
        {
            error = "Не удалось открыть Documents";
            return false;
        }

        if (_ctx.Transactions == null)
        {
            error = "Не удалось открыть TRANZT";
            return false;
        }

        if (_ctx.Wares == null)
        {
            error = "Не удалось открыть SPRT";
            return false;
        }

        if (_ctx.Users == null)
        {
            error = "Не удалось открыть USER";
            return false;
        }

        if (_ctx.Payments == null)
        {
            error = "Не удалось открыть PAYMENT";
            return false;
        }

        if (_ctx.DocKinds == null)
        {
            error = "Не удалось открыть DOCKIND";
            return false;
        }

        return true;
    }

    // Firebird 2.1: Contains даёт WHERE FALSE на пустом списке, булева типа нет.
    internal IQueryable<SprT> WaresByCodesQuery(IReadOnlyList<int> wareCodes)
    {
        var parameter = Expression.Parameter(typeof(SprT), "w");
        var property = Expression.Property(parameter, nameof(SprT.Code));
        return _ctx.Wares!
            .AsNoTracking()
            .Where(FirebirdQuery.OrEquals<SprT, int>(parameter, property, wareCodes));
    }

    // Код, наименование, артикул и родитель. Остальные поля справочника nullable
    // и их чтение роняло сбор продаж (DBNull -> int), поэтому проекцию держим узкой.
    internal IQueryable<SalesWareRow> WareNamesByCodesQuery(IReadOnlyList<int> wareCodes) =>
        WaresByCodesQuery(wareCodes).Select(ware => new SalesWareRow
        {
            Code = ware.Code,
            Name = ware.Name,
            Mark = ware.Mark,
            ParentId = ware.ParentId
        });

    internal sealed class SalesWareRow
    {
        public int Code { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Mark { get; set; }
        public int? ParentId { get; set; }
    }

    internal IQueryable<SalesGroupRow> GroupsByIdsQuery(IReadOnlyList<int> ids)
    {
        var parameter = Expression.Parameter(typeof(SprT), "w");
        var property = Expression.Property(parameter, nameof(SprT.Id));
        return _ctx.Wares!
            .AsNoTracking()
            .Where(FirebirdQuery.OrEquals<SprT, int>(parameter, property, ids))
            .Select(ware => new SalesGroupRow
            {
                Id = ware.Id,
                Code = ware.Code,
                Name = ware.Name,
                Mark = ware.Mark
            });
    }

    internal sealed class SalesGroupRow
    {
        public int Id { get; set; }
        public int Code { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Mark { get; set; }
    }

    internal IQueryable<TranzT> TransactionsByDocumentIdsQuery(IReadOnlyList<long> documentIds)
    {
        var parameter = Expression.Parameter(typeof(TranzT), "t");
        var property = Expression.Property(parameter, nameof(TranzT.DocumentId));
        return _ctx.Transactions!
            .AsNoTracking()
            .Where(FirebirdQuery.OrEquals<TranzT, long>(parameter, property, documentIds));
    }

    internal IQueryable<User> CashiersByIdsQuery(IReadOnlyList<int> userIds)
    {
        var parameter = Expression.Parameter(typeof(User), "u");
        var property = Expression.Property(parameter, nameof(User.Id));
        return _ctx.Users!
            .AsNoTracking()
            .Where(FirebirdQuery.OrEquals<User, int>(parameter, property, userIds));
    }

    internal IQueryable<Payment> PaymentsByCodesQuery(IReadOnlyList<int> paymentCodes)
    {
        var parameter = Expression.Parameter(typeof(Payment), "p");
        var property = Expression.Property(parameter, nameof(Payment.Code));
        return _ctx.Payments!
            .AsNoTracking()
            .Where(FirebirdQuery.OrEquals<Payment, int>(parameter, property, paymentCodes));
    }

    internal IQueryable<DocKind> DocKindsByIdsQuery(IReadOnlyList<int> docKindIds)
    {
        var parameter = Expression.Parameter(typeof(DocKind), "k");
        var property = Expression.Property(parameter, nameof(DocKind.Id));
        return _ctx.DocKinds!
            .AsNoTracking()
            .Where(FirebirdQuery.OrEquals<DocKind, int>(parameter, property, docKindIds));
    }

    private static SalesDocument Map(
        Document document,
        List<TranzT> transactions,
        WareCodeToMarkMode mode,
        Dictionary<int, SalesWareRow> wares,
        Dictionary<int, SalesGroupRow> groups,
        Dictionary<int, User> cashiers,
        Dictionary<int, Payment> payments,
        Dictionary<int, DocKind> docKinds)
    {
        var closeDate = document.CloseDate.Year >= 1900 ? document.CloseDate : document.OpenDate;
        cashiers.TryGetValue(document.CloseUserId ?? 0, out var cashier);
        docKinds.TryGetValue(document.DocumentKindId, out var docKind);

        return new SalesDocument
        {
            DocumentNumber = document.Id,
            DocumentDate = DateOnly.FromDateTime(closeDate),
            DocumentTime = TimeOnly.FromTimeSpan(document.CloseTime.TimeOfDay),
            CheckNumber = document.CheckNumber ?? 0,
            CashierCode = CashierCode(document, cashier),
            CashierName = cashier?.Name ?? string.Empty,
            Sum = document.Summ ?? 0,
            DocumentType = docKind?.Code ?? 0,
            Positions = transactions
                .Where(IsPosition)
                .OrderBy(t => t.PosNumb)
                .ThenBy(t => t.Id)
                .Select(t => MapPosition(t, mode, wares, groups))
                .ToList(),
            Payments = MapPayments(transactions, payments)
        };
    }

    private static string CashierCode(Document document, User? cashier)
    {
        if (cashier != null)
            return cashier.Code.ToString();

        // CLOSEUSERID у документов, созданных интеграцией, может быть NULL.
        return document.CloseUserId is { } userId && userId != 0 ? userId.ToString() : string.Empty;
    }

    private static SalesPosition MapPosition(
        TranzT transaction,
        WareCodeToMarkMode mode,
        Dictionary<int, SalesWareRow> wares,
        Dictionary<int, SalesGroupRow> groups)
    {
        wares.TryGetValue(transaction.WareCode, out var ware);
        SalesGroupRow? group = null;
        if (ware?.ParentId is int parentId && parentId != 0)
            groups.TryGetValue(parentId, out group);

        var storno = IsStorno(transaction);

        return new SalesPosition
        {
            WareCode = transaction.WareCode.ToString(),
            Name = ware != null ? ware.Name : transaction.WareMark,
            Barcode = transaction.Barcode,
            Quantity = storno ? -transaction.Quantity : transaction.Quantity,
            Price = transaction.Price,
            Sum = storno ? -transaction.Summ : transaction.Summ,
            PriceWd = transaction.PriceWd,
            SumWd = storno ? -transaction.SummWd : transaction.SummWd,
            Storno = storno,
            // TRANZT.PRINTGROUPCLOSE — код группы печати, не ID.
            PrintGroupCode = transaction.PrintGroupClose,
            GroupCode = (group?.Code ?? 0).ToString(),
            GroupName = group?.Name ?? string.Empty,
            AccountingWareCode = ware == null ? string.Empty : AccountingCode(mode, ware.Code, ware.Mark),
            AccountingGroupCode = group == null ? string.Empty : AccountingCode(mode, group.Code, group.Mark)
        };
    }

    // Режим 0 оставляет код УС пустым: наружу уходит WareCode.
    // Режим 2 дополняет число до 10 знаков — ведущие нули в SPRT не хранятся.
    private static string AccountingCode(WareCodeToMarkMode mode, int code, string? mark) =>
        mode switch
        {
            WareCodeToMarkMode.Mark => mark ?? string.Empty,
            WareCodeToMarkMode.Padded when code > 0 => code.ToString().PadLeft(10, '0'),
            _ => string.Empty
        };

    private static List<SalesPayment> MapPayments(List<TranzT> transactions, Dictionary<int, Payment> payments)
    {
        var byGroup = transactions
            .Where(t => t.TranzType == TranzTypeEnum.PaymentByPrintGroup)
            .ToList();

        var source = byGroup.Count > 0
            ? byGroup
            : transactions.Where(t => t.TranzType is TranzTypeEnum.Payment or TranzTypeEnum.NonFiscalPayment);

        return source
            .OrderBy(t => t.PosNumb)
            .ThenBy(t => t.Id)
            .Select(t => new SalesPayment
            {
                PaymentCode = t.Info,
                PaymentName = payments.GetValueOrDefault(t.Info)?.Name ?? string.Empty,
                Sum = t.Summ,
                PrintGroupCode = t.PrintGroupClose
            })
            .ToList();
    }

    private static bool IsPosition(TranzT transaction) =>
        IsWare(transaction) || IsStorno(transaction);

    private static bool IsPayment(TranzT transaction) =>
        transaction.TranzType is TranzTypeEnum.Payment
            or TranzTypeEnum.PaymentByPrintGroup
            or TranzTypeEnum.NonFiscalPayment;

    private static bool IsWare(TranzT transaction) =>
        transaction.TranzType is TranzTypeEnum.WareFromCatalog or TranzTypeEnum.WareFreePrice;

    // В TRANZT сторно хранит положительные Quantity/Summ/SummWd — для аналитики инвертируем знак.
    private static bool IsStorno(TranzT transaction) =>
        transaction.TranzType is TranzTypeEnum.StornoFromCatalog or TranzTypeEnum.StornoFreePrice;
}
