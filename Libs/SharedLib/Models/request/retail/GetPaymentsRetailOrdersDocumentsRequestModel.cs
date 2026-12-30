////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

namespace SharedLib;

/// <summary>
/// GetPaymentsRetailOrdersDocumentsRequestModel
/// </summary>
public class GetPaymentsRetailOrdersDocumentsRequestModel
{
    /// <inheritdoc/>
    public int[]? IdsPayments { get; set; }

    /// <inheritdoc/>
    public int[]? IdsOrders { get; set; }
}