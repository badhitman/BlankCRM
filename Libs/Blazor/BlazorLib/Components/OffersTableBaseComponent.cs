////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

using Microsoft.AspNetCore.Components;
using SharedLib;
using MudBlazor;
using BlazorLib;

namespace BlazorCommerceLib.Components;

/// <summary>
/// OffersTableBaseComponent
/// </summary>
public abstract class OffersTableBaseComponent : BlazorRegistersComponent
{
    /// <summary>
    /// ReadOnly
    /// </summary>
    [Parameter]
    public bool ReadOnly { get; set; }

    /// <summary>
    /// DocumentUpdateHandler
    /// </summary>
    [Parameter]
    public Action? DocumentUpdateHandler { get; set; }

    /// <summary>
    /// ContextName
    /// </summary>
    [Parameter]
    public required string? ContextName { get; set; }


    /// <summary>
    /// allOffers
    /// </summary>    
    protected List<OfferModelDB> allOffers = [];

    /// <summary>
    /// editTrigger
    /// </summary>
    protected TableEditTrigger EditTrigger { get; set; } = TableEditTrigger.EditButton;


    /// <summary>
    /// Происходит, когда изменения фиксируются для редактируемой строки.
    /// </summary>
    protected virtual async Task RowEditCommitHandler(object element)
    {
        if (DocumentUpdateHandler is not null)
            DocumentUpdateHandler();
    }

    /// <inheritdoc/>
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        if (!ReadOnly)
            await LoadOffers(0);
    }

    /// <summary>
    /// LoadOffers
    /// </summary>
    public async Task LoadOffers(int page_num)
    {
        if (CurrentUserSession is null)
            throw new Exception("CurrentUserSession is null");

        if (page_num == 0)
            allOffers.Clear();

        TPaginationRequestStandardModel<OffersSelectRequestModel> req = new()
        {
            PageNum = page_num,
            PageSize = 10,
            SortBy = nameof(OfferModelDB.Name),
            SortingDirection = DirectionsEnum.Up,
            Payload = new()
            {
                ContextName = ContextName
            }
        };
        await SetBusyAsync();

        TResponseModel<TPaginationResponseStandardModel<OfferModelDB>> res = await CommerceRepo.OffersSelectAsync(new() { Payload = req, SenderActionUserId = CurrentUserSession.UserId });

        if (res.Response?.Response is not null && res.Response.Response.Count != 0)
        {
            allOffers.AddRange(res.Response.Response);
            if (allOffers.Count < res.Response.TotalRowsCount)
                await LoadOffers(page_num + 1);
        }
        await SetBusyAsync(false);
    }

    /// <summary>
    /// AddingOfferAction
    /// </summary>
    protected abstract Task AddingOfferAction(OfferActionModel off);

    /// <summary>
    /// Происходит до начала редактирования строки.
    /// </summary>
    protected abstract void RowEditPreviewHandler(object element);

    /// <summary>
    /// Происходит, когда изменения отменяются для редактируемой строки.
    /// </summary>
    protected abstract void RowEditCancelHandler(object element);

    /// <summary>
    /// DeleteRow
    /// </summary>
    protected abstract Task DeleteRow(int offerId, bool forceDelete = false);
}