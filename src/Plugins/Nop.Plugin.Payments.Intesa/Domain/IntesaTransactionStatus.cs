namespace Nop.Plugin.Payments.Intesa.Domain;

/// <summary>
/// Represents the terminal outcome of a processed bank callback, used to pick the wording of the
/// customer notification. NOT persisted (the transaction row keeps the raw gateway fields instead);
/// the explicit values only keep room for future states, they are never written to the database
/// </summary>
public enum IntesaTransactionStatus
{
    /// <summary>
    /// The payment was approved and the order was marked as paid
    /// </summary>
    Approved = 10,

    /// <summary>
    /// The payment was declined by the gateway (Response/ProcReturnCode/mdStatus check failed)
    /// </summary>
    Declined = 20,

    /// <summary>
    /// The echoed amount/currency could not be reconciled against the redirect attempt; the payment was not processed
    /// </summary>
    ReconciliationFailed = 30,

    /// <summary>
    /// A replayed callback arrived for an order that was already paid; nothing was charged again
    /// </summary>
    AlreadyPaid = 40
}
