////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

namespace SharedLib;

/// <summary>
/// SelectHistoryElementsRequestModel
/// </summary>
public class SelectHistoryElementsRequestModel : PeriodBaseModel
{
    /// <inheritdoc/>
    public int FilterId { get; set; }
}