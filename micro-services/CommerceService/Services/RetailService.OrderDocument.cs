////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MongoDB.Driver.Linq;
using System.Reflection;
using Newtonsoft.Json;
using SharedLib;
using DbcLib;

namespace CommerceService;

/// <summary>
/// Розница
/// </summary>
public partial class RetailService : IRetailService
{
    /// <inheritdoc/>
    public async Task<TResponseModel<int>> CreateRetailDocumentAsync(TAuthRequestStandardModel<CreateDocumentRetailRequestModel> req, CancellationToken token = default)
    {
        TResponseModel<int> res = new();
        if (req.Payload is null)
        {
            res.AddError("req.Payload is null");
            return res;
        }

        if (req.Payload.WarehouseId <= 0)
        {
            res.AddError("Не указан склад");
            return res;
        }

        if (string.IsNullOrWhiteSpace(req.Payload.AuthorIdentityUserId))
        {
            res.AddError("Не указан автор/создатель документа");
            return res;
        }

        if (string.IsNullOrWhiteSpace(req.Payload.BuyerIdentityUserId))
        {
            res.AddError("Не указан покупатель");
            return res;
        }
        req.Payload.ExternalDocumentId = string.IsNullOrWhiteSpace(req.Payload.ExternalDocumentId)
            ? null
            : MyRegexSpices().Replace(req.Payload.ExternalDocumentId, "");

        using CommerceContext context = await commerceDbFactory.CreateDbContextAsync(token);

        if (!string.IsNullOrWhiteSpace(req.Payload.ExternalDocumentId) && await context.OrdersRetail.AnyAsync(x => x.ExternalDocumentId == req.Payload.ExternalDocumentId, cancellationToken: token))
            return new() { Messages = [new() { TypeMessage = MessagesTypesEnum.Error, Text = $"Документ [ext #:{req.Payload.ExternalDocumentId}] уже существует" }] };

        TResponseModel<UserInfoModel[]> getUsers = await identityRepo.GetUsersOfIdentityAsync([req.Payload.AuthorIdentityUserId, req.Payload.BuyerIdentityUserId], token);
        if (!getUsers.Success())
        {
            res.AddRangeMessages(getUsers.Messages);
            return res;
        }
        List<RowOfRetailOrderDocumentModelDB> rowsDump = [];
        if (req.Payload.Rows is not null && req.Payload.Rows.Count != 0)
        {
            rowsDump = GlobalTools.CreateDeepCopy(req.Payload.Rows)!;
            req.Payload.Rows.ForEach(r =>
            {
                r.Order = req.Payload;
                r.Offer = null;
                r.Nomenclature = null;
            });
        }

        req.Payload.Version = Guid.NewGuid();
        req.Payload.Name = req.Payload.Name.Trim();
        req.Payload.Description = req.Payload.Description?.Trim();
        req.Payload.CreatedAtUTC = DateTime.UtcNow;
        req.Payload.DateDocument = req.Payload.DateDocument.SetKindUtc();

        using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(token);

        DocumentRetailModelDB docDb = DocumentRetailModelDB.Build(req.Payload);

        await context.OrdersRetail.AddAsync(docDb, token);
        await context.SaveChangesAsync(token);
        res.AddSuccess($"Заказ успешно создан #{docDb.Id}");
        res.Response = docDb.Id;

        if (req.Payload.InjectToPaymentId > 0)
        {
            await context.PaymentsOrdersLinks.AddAsync(new()
            {
                OrderDocumentId = req.Payload.Id,
                PaymentDocumentId = req.Payload.InjectToPaymentId,
                AmountPayment = req.Payload.Rows is null || req.Payload.Rows.Count == 0
                    ? 0
                    : req.Payload.Rows.Sum(x => x.Amount)
            }, token);
            await context.SaveChangesAsync(token);
            res.AddInfo("Создана связь заказа с платежом");
        }

        if (req.Payload.InjectToConversionId > 0)
        {
            await context.ConversionsOrdersLinksRetail.AddAsync(new() { OrderDocumentId = req.Payload.Id, ConversionDocumentId = req.Payload.InjectToConversionId }, token);
            await context.SaveChangesAsync(token);
            res.AddInfo("Создана связь заказа с переводом/конвертацией");
        }

        if (req.Payload.InjectToDeliveryId > 0)
        {
            await context.OrdersDeliveriesLinks.AddAsync(new()
            {
                OrderDocumentId = req.Payload.Id,
                DeliveryDocumentId = req.Payload.InjectToDeliveryId,
                WeightShipping = rowsDump.Count == 0 ? 0 : rowsDump.Sum(x => x.WeightOffer)
            }, token);
            await context.SaveChangesAsync(token);
            res.AddInfo("Создана связь заказа с отгрузкой/доставкой");
        }

        await transaction.CommitAsync(token);

        return res;
    }

    /// <inheritdoc/>
    public async Task<TResponseModel<Guid>> UpdateRetailDocumentAsync(TAuthRequestStandardModel<DocumentRetailModelDB> req, CancellationToken token = default)
    {
        if (req.Payload is null)
            return new() { Messages = [new() { TypeMessage = MessagesTypesEnum.Error, Text = "req.Payload is null" }] };

        if (req.Payload.WarehouseId <= 0)
            return new() { Messages = [new() { TypeMessage = MessagesTypesEnum.Error, Text = "Не указан склад" }] };

        using CommerceContext context = await commerceDbFactory.CreateDbContextAsync(token);
        string msg;
        req.Payload.ExternalDocumentId = req.Payload.ExternalDocumentId?.Trim();
        if (!string.IsNullOrWhiteSpace(req.Payload.ExternalDocumentId) && await context.OrdersRetail.AnyAsync(x => x.Id != req.Payload.Id && x.ExternalDocumentId == req.Payload.ExternalDocumentId, cancellationToken: token))
            return new() { Messages = [new() { TypeMessage = MessagesTypesEnum.Error, Text = $"Документ [ext #:{req.Payload.ExternalDocumentId}] уже существует" }] };

        DocumentRetailModelDB retailOrderDb = await context.OrdersRetail
            .Include(x => x.Rows)
            .FirstAsync(x => x.Id == req.Payload.Id, cancellationToken: token);

        if (retailOrderDb.Version != req.Payload.Version)
            return new() { Messages = [new() { TypeMessage = MessagesTypesEnum.Error, Text = $"Документ уже был кем-то изменён. Обновите документ и попробуйте снова его изменить" }] };
        int[] _offersIds = [.. retailOrderDb.Rows!.Select(x => x.OfferId).Distinct()];
        using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(token);
        IQueryable<OfferAvailabilityModelDB> offerAvailabilityQuery = context.OffersAvailability
                .Where(x => _offersIds.Any(y => y == x.OfferId));
        TraceReceiverRecord trace = TraceReceiverRecord.Build(MethodBase.GetCurrentMethod()!.Name, retailOrderDb.Id.ToString(), await offerAvailabilityQuery.ToListAsync(cancellationToken: token));
        if (!offOrdersStatuses.Contains(retailOrderDb.StatusDocument) && retailOrderDb.WarehouseId != req.Payload.WarehouseId)
        {
            List<LockTransactionModelDB> offersLocked = [];
            foreach (RowOfRetailOrderDocumentModelDB rowDoc in retailOrderDb.Rows!)
            {
                offersLocked.AddRange(new LockTransactionModelDB()
                {
                    LockerName = nameof(OfferAvailabilityModelDB),
                    LockerAreaId = req.Payload.WarehouseId,
                    LockerId = rowDoc.OfferId,
                    Marker = nameof(UpdateRetailDocumentAsync),
                },
                new LockTransactionModelDB()
                {
                    LockerName = nameof(OfferAvailabilityModelDB),
                    LockerAreaId = retailOrderDb.WarehouseId,
                    LockerId = rowDoc.OfferId,
                    Marker = nameof(UpdateRetailDocumentAsync),
                });
            }
            if (offersLocked.Count != 0)
            {
                try
                {
                    await context.LockTransactions.AddRangeAsync(offersLocked, token);
                    await context.SaveChangesAsync(token);
                }
                catch (Exception ex)
                {
                    await transaction.RollbackAsync(token);
                    msg = $"Не удалось выполнить команду блокировки регистров остатков {nameof(UpdateRetailDocumentAsync)}: ";
                    loggerRepo.LogError(ex, $"{msg}{JsonConvert.SerializeObject(req.Payload, Formatting.Indented, GlobalStaticConstants.JsonSerializerSettings)}");
                    return new() { Messages = [new() { TypeMessage = MessagesTypesEnum.Error, Text = $"{msg}{ex.Message}" }] };
                }
            }

            TResponseModel<Guid> res = new();

            List<OfferAvailabilityModelDB> registersOffersDb = await offerAvailabilityQuery
                .Include(x => x.Offer)
                .Include(x => x.Nomenclature)
                .ToListAsync(cancellationToken: token);

            // Резервировать товар (вместо списания)
            // По умолчанию позиции списываются для заказов, но можно изменить поведение так что бы наоборот - зачислялось (вставало в резерв)
            TResponseModel<bool?> res_WarehouseReserveForRetailOrder = await StorageTransmissionRepo
                .ReadParameterAsync<bool?>(GlobalStaticCloudStorageMetadata.WarehouseReserveForRetailOrder, token);

            foreach (RowOfRetailOrderDocumentModelDB rowOfDocument in retailOrderDb.Rows)
            {
                OfferAvailabilityModelDB?
                    registerOffer = registersOffersDb.FirstOrDefault(x => x.OfferId == rowOfDocument.OfferId && x.WarehouseId == req.Payload.WarehouseId),
                    registerOfferWriteOff = registersOffersDb.FirstOrDefault(x => x.OfferId == rowOfDocument.OfferId && x.WarehouseId == retailOrderDb.WarehouseId);

                if (res_WarehouseReserveForRetailOrder.Response == true)
                {
                    if (registerOfferWriteOff is null)
                    {
                        registerOfferWriteOff = new()
                        {
                            WarehouseId = retailOrderDb.WarehouseId,
                            NomenclatureId = rowOfDocument.NomenclatureId,
                            OfferId = rowOfDocument.OfferId,
                            Quantity = rowOfDocument.Quantity,
                        };
                        await context.OffersAvailability.AddAsync(registerOfferWriteOff, token);
                        await context.SaveChangesAsync(token);
                        registersOffersDb.Add(registerOfferWriteOff);
                    }
                    else
                        await context.OffersAvailability
                            .Where(x => x.Id == registerOfferWriteOff.Id)
                            .ExecuteUpdateAsync(x => x.SetProperty(p => p.Quantity, p => p.Quantity + rowOfDocument.Quantity), cancellationToken: token);
                }
                else
                {
                    if (registerOfferWriteOff is not null)
                    {
                        if (registerOfferWriteOff.Quantity < rowOfDocument.Quantity)
                        {
                            msg = $"Количество [offer: #{rowOfDocument.OfferId} '{rowOfDocument.Offer?.GetName()}'] не может быть списано (остаток {registerOfferWriteOff.Quantity})";
                            loggerRepo.LogWarning($"{msg}{JsonConvert.SerializeObject(req.Payload, Formatting.Indented, GlobalStaticConstants.JsonSerializerSettings)}");
                            res.AddError($"{msg}. Баланс не может быть отрицательным");
                            break;
                        }

                        await context.OffersAvailability
                            .Where(y => y.Id == registerOfferWriteOff.Id)
                            .ExecuteUpdateAsync(set =>
                                set.SetProperty(p => p.Quantity, p => p.Quantity - rowOfDocument.Quantity), cancellationToken: token);

                        registerOfferWriteOff.Quantity -= rowOfDocument.Quantity;
                    }
                    else if (retailOrderDb.WarehouseId > 0)
                    {
                        msg = $"Количество [offer: #{rowOfDocument.OfferId} '{rowOfDocument.Offer?.GetName()}'] не может быть списано (остаток отсутствует)";
                        loggerRepo.LogWarning($"{msg}{JsonConvert.SerializeObject(req.Payload, Formatting.Indented, GlobalStaticConstants.JsonSerializerSettings)}");
                        res.AddError($"{msg}. Баланс не может быть отрицательным");
                        break;
                    }
                }

                if (res_WarehouseReserveForRetailOrder.Response == true)
                {
                    if (registerOffer is null)
                    {
                        msg = $"Количество [offer: #{rowOfDocument.OfferId} '{rowOfDocument.Offer?.GetName()}'] не может быть списано (остаток отсутствует)";
                        loggerRepo.LogWarning($"{msg}{JsonConvert.SerializeObject(req.Payload, Formatting.Indented, GlobalStaticConstants.JsonSerializerSettings)}");
                        res.AddError($"{msg}. Баланс не может быть отрицательным");
                        return res;
                    }
                    else if (registerOffer.Quantity < rowOfDocument.Quantity)
                    {
                        msg = $"Количество [offer: #{rowOfDocument.OfferId} '{rowOfDocument.Offer?.GetName()}'] не может быть списано (остаток {registerOffer.Quantity})";
                        loggerRepo.LogWarning($"{msg}{JsonConvert.SerializeObject(req.Payload, Formatting.Indented, GlobalStaticConstants.JsonSerializerSettings)}");
                        res.AddError($"{msg}. Баланс не может быть отрицательным");
                        return res;
                    }
                    else
                        await context.OffersAvailability
                            .Where(x => x.Id == registerOffer.Id)
                            .ExecuteUpdateAsync(set => set
                            .SetProperty(p => p.Quantity, p => p.Quantity - rowOfDocument.Quantity), cancellationToken: token);
                }
                else
                {
                    if (registerOffer is not null)
                    {
                        await context.OffersAvailability
                             .Where(y => y.Id == registerOffer.Id)
                             .ExecuteUpdateAsync(set => set
                                .SetProperty(p => p.Quantity, p => p.Quantity + rowOfDocument.Quantity), cancellationToken: token);

                        registerOffer.Quantity += rowOfDocument.Quantity;
                    }
                    else
                    {
                        registerOffer = new OfferAvailabilityModelDB()
                        {
                            WarehouseId = req.Payload.WarehouseId,
                            NomenclatureId = rowOfDocument.NomenclatureId,
                            OfferId = rowOfDocument.OfferId,
                            Quantity = rowOfDocument.Quantity,
                        };
                        await context.OffersAvailability.AddAsync(registerOffer, cancellationToken: token);
                    }
                }
            }

            if (!res.Success())
            {
                await transaction.RollbackAsync(token);
                msg = $"Не удалось обновить складской документ: ";
                loggerRepo.LogWarning($"{msg}{JsonConvert.SerializeObject(req.Payload, Formatting.Indented, GlobalStaticConstants.JsonSerializerSettings)}");
                res.AddError(msg);
                return res;
            }

            if (offersLocked.Count != 0)
            {
                context.LockTransactions.RemoveRange(offersLocked);
                await context.SaveChangesAsync(token);
            }
        }

        Guid _ver = Guid.NewGuid();
        await context.OrdersRetail
              .Where(x => x.Id == req.Payload.Id)
              .ExecuteUpdateAsync(set => set
                  .SetProperty(p => p.Name, req.Payload.Name.Trim())
                  .SetProperty(p => p.NumWeekOfYear, req.Payload.NumWeekOfYear)
                  .SetProperty(p => p.DateDocument, req.Payload.DateDocument.SetKindUtc())
                  .SetProperty(p => p.BuyerIdentityUserId, req.Payload.BuyerIdentityUserId)
                  .SetProperty(p => p.Version, _ver)
                  .SetProperty(p => p.Description, req.Payload.Description)
                  .SetProperty(p => p.WarehouseId, req.Payload.WarehouseId)
                  .SetProperty(p => p.ExternalDocumentId, req.Payload.ExternalDocumentId)
                  .SetProperty(p => p.LastUpdatedAtUTC, DateTime.UtcNow), cancellationToken: token);

        await transaction.CommitAsync(token);
        await indexingRepo.SaveHistoryForReceiverAsync(trace.SetResponse(await offerAvailabilityQuery.ToListAsync(cancellationToken: token)), token);
        return new() { Messages = [new() { TypeMessage = MessagesTypesEnum.Success, Text = "Документ/заказ обновлён" }], Response = _ver };
    }

    /// <inheritdoc/>
    public async Task<TPaginationResponseStandardModel<DocumentRetailModelDB>> SelectRetailDocumentsAsync(TPaginationRequestStandardModel<SelectRetailDocumentsRequestModel> req, CancellationToken token = default)
    {
        using CommerceContext context = await commerceDbFactory.CreateDbContextAsync(token);
        IQueryable<DocumentRetailModelDB> q = context.OrdersRetail.AsQueryable();

        if (!string.IsNullOrWhiteSpace(req.FindQuery))
            q = q.Where(x =>
                x.Name.Contains(req.FindQuery) ||
                (x.Description != null && x.Description.Contains(req.FindQuery)) ||
                (x.ExternalDocumentId != null && x.ExternalDocumentId.Contains(req.FindQuery)));

        if (req.Payload?.BuyersFilterIdentityId is not null && req.Payload.BuyersFilterIdentityId.Length != 0)
            q = q.Where(x => req.Payload.BuyersFilterIdentityId.Contains(x.BuyerIdentityUserId));

        if (req.Payload?.CreatorsFilterIdentityId is not null && req.Payload.CreatorsFilterIdentityId.Length != 0)
            q = q.Where(x => req.Payload.CreatorsFilterIdentityId.Contains(x.AuthorIdentityUserId));

        if (req.Payload?.ExcludeDeliveryId.HasValue == true && req.Payload.ExcludeDeliveryId > 0)
            q = q.Where(x => !context.OrdersDeliveriesLinks.Any(y => y.OrderDocumentId == x.Id && y.DeliveryDocumentId == req.Payload.ExcludeDeliveryId));

        if (req.Payload?.StatusesFilter is not null && req.Payload.StatusesFilter.Count != 0)
        {
            bool _unsetChecked = req.Payload.StatusesFilter.Contains(null);
            q = q.Where(x => req.Payload.StatusesFilter.Contains(x.StatusDocument) || (_unsetChecked && x.StatusDocument == 0));
        }

        if (req.Payload?.Start is not null && req.Payload.Start != default)
            q = q.Where(x => x.DateDocument >= req.Payload.Start.SetKindUtc());

        if (req.Payload?.End is not null && req.Payload.End != default)
        {
            req.Payload.End = req.Payload.End.Value.AddHours(23).AddMinutes(59).AddSeconds(59).SetKindUtc();
            q = q.Where(x => x.DateDocument <= req.Payload.End);
        }

        if (req.Payload is not null && req.Payload.EqualsSumFilter == true)
            q = q.Where(x => context.RowsOrdersRetails.Where(y => y.OrderId == x.Id).Sum(y => y.Amount) != (context.PaymentsOrdersLinks.Where(y => y.OrderDocumentId == x.Id && context.PaymentsRetailDocuments.Any(z => z.StatusPayment == PaymentsRetailStatusesEnum.Paid && z.Id == y.PaymentDocumentId)).Sum(y => y.AmountPayment) + context.ConversionsOrdersLinksRetail.Where(y => y.OrderDocumentId == x.Id && context.ConversionsDocumentsWalletsRetail.Any(z => z.Id == y.ConversionDocumentId && !z.IsDisabled)).Sum(y => y.AmountPayment)));

        IOrderedQueryable<DocumentRetailModelDB> oq = req.SortingDirection switch
        {
            DirectionsEnum.Up => q.OrderBy(x => x.DateDocument),
            DirectionsEnum.Down => q.OrderByDescending(x => x.DateDocument),
            _ => q.OrderBy(x => x.Name)
        };

        IQueryable<DocumentRetailModelDB> pq = oq
            .Skip(req.PageNum * req.PageSize)
            .Take(req.PageSize);

        List<DocumentRetailModelDB> res = await pq
                .ToListAsync(cancellationToken: token);

        int[] documentsIds = [.. res.Select(x => x.Id)];

        List<RetailOrderDeliveryLinkModelDB> deliveriesLinks = await context.OrdersDeliveriesLinks
            .Where(x => documentsIds.Contains(x.OrderDocumentId))
            .ToListAsync(cancellationToken: token);
        int[] deliveriesDocumentsIds = [.. deliveriesLinks.Select(x => x.DeliveryDocumentId).Distinct()];
        List<DeliveryDocumentRetailModelDB> deliveriesDocumentsDb = deliveriesDocumentsIds.Length == 0
            ? []
            : await context.DeliveryDocumentsRetail
                .Where(x => deliveriesDocumentsIds.Contains(x.Id)).ToListAsync(cancellationToken: token);

        List<ConversionOrderRetailLinkModelDB> conversionsLinks = await context.ConversionsOrdersLinksRetail
            .Where(x => documentsIds.Contains(x.OrderDocumentId))
            .ToListAsync(cancellationToken: token);
        int[] conversionsDocumentsIds = [.. conversionsLinks.Select(x => x.ConversionDocumentId).Distinct()];
        List<WalletConversionRetailDocumentModelDB> conversionsDocumentsDb = conversionsDocumentsIds.Length == 0
            ? []
            : await context.ConversionsDocumentsWalletsRetail
                .Where(x => conversionsDocumentsIds.Contains(x.Id))
                .ToListAsync(cancellationToken: token);

        List<PaymentOrderRetailLinkModelDB> paymentsLinks = await context.PaymentsOrdersLinks
            .Where(x => documentsIds.Contains(x.OrderDocumentId))
            .ToListAsync(cancellationToken: token);
        int[] paymentsDocumentsIds = [.. paymentsLinks.Select(x => x.PaymentDocumentId).Distinct()];
        List<PaymentRetailDocumentModelDB> paymentsDocuments = paymentsDocumentsIds.Length == 0
            ? []
            : await context.PaymentsRetailDocuments
                .Where(x => paymentsDocumentsIds.Contains(x.Id))
                .ToListAsync(cancellationToken: token);

        List<RowOfRetailOrderDocumentModelDB> rowsOfDocuments = await context.RowsOrdersRetails.Where(x => documentsIds.Contains(x.OrderId))
            .ToListAsync(cancellationToken: token);

        List<int> offersIds = [.. rowsOfDocuments.Select(x => x.OfferId)];
        List<OfferModelDB> offersDb = await context.Offers
            .Where(x => offersIds.Contains(x.Id))
            .ToListAsync(cancellationToken: token);

        res.ForEach(order =>
        {
            if (order.StatusDocument == 0 || order.StatusDocument == default)
                order.StatusDocument = null;

            order.Deliveries = [.. deliveriesLinks
                .Where(link => link.OrderDocumentId == order.Id)
                .Select(link => {
                    link.DeliveryDocument = deliveriesDocumentsDb.First(x=>x.Id == link.DeliveryDocumentId);
                    return link;
                })];

            order.Conversions = [.. conversionsLinks
                .Where(link => link.OrderDocumentId == order.Id)
                .Select(link =>
                {
                    link.ConversionDocument = conversionsDocumentsDb.First(x=>x.Id == link.ConversionDocumentId);
                    return link;
                })];

            order.Payments = [.. paymentsLinks
                .Where(link => link.OrderDocumentId == order.Id)
                .Select(link =>
                {
                    link.PaymentDocument = paymentsDocuments.First(x=>x.Id == link.PaymentDocumentId);
                    return link;
                })];

            order.Rows = [.. rowsOfDocuments.Where(row => row.OrderId == order.Id)
                .Select(row =>
                {
                    row.Offer = offersDb.First(o => o.Id == row.OfferId);
                    return row;
                })];
        });

        return new()
        {
            PageNum = req.PageNum,
            PageSize = req.PageSize,
            SortingDirection = req.SortingDirection,
            SortBy = req.SortBy,
            TotalRowsCount = await q.CountAsync(cancellationToken: token),
            Response = res
        };
    }

    /// <inheritdoc/>
    public async Task<TResponseModel<DocumentRetailModelDB[]>> RetailDocumentsGetAsync(RetailDocumentsGetRequestModel req, CancellationToken token = default)
    {
        using CommerceContext context = await commerceDbFactory.CreateDbContextAsync(token);
        IQueryable<DocumentRetailModelDB> q = context.OrdersRetail
            .Where(x => req.Ids.Contains(x.Id));

        TResponseModel<DocumentRetailModelDB[]> res = new()
        {
            Response = !req.IncludeDataExternal
                ? await q.ToArrayAsync(cancellationToken: token)
                : await q.Include(x => x.Rows!)
                         .ThenInclude(x => x.Offer)

                         .Include(x => x.Deliveries!)
                         .ThenInclude(x => x.DeliveryDocument)

                         .Include(x => x.Conversions!)
                         .ThenInclude(x => x.ConversionDocument)

                         .Include(x => x.Payments!)
                         .ThenInclude(x => x.PaymentDocument)

                         .ToArrayAsync(cancellationToken: token)
        };

        if (res.Response.Length != req.Ids.Length)
            res.AddError("Некоторые документы не найдены");

        return res;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex MyRegexSpices();
}