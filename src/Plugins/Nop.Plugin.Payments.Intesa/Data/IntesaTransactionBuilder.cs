using FluentMigrator.Builders.Create.Table;
using Nop.Data.Mapping.Builders;
using Nop.Plugin.Payments.Intesa.Domain;

namespace Nop.Plugin.Payments.Intesa.Data;

/// <summary>
/// Represents the <see cref="IntesaTransaction"/> entity builder.
/// OrderId deliberately has NO foreign key: the transaction row is an audit record and must
/// survive deletion of the order it refers to. The remaining string columns are sized to the
/// gateway's short wire values; unmapped members (ErrMsg, MdErrorMsg, Success, CreatedOnUtc)
/// fall through to the automatic mapping (strings become nvarchar(MAX) nullable).
/// </summary>
public class IntesaTransactionBuilder : NopEntityBuilder<IntesaTransaction>
{
    #region Methods

    /// <summary>
    /// Apply entity configuration
    /// </summary>
    /// <param name="table">Create table expression builder</param>
    public override void MapEntity(CreateTableExpressionBuilder table)
    {
        table
            .WithColumn(nameof(IntesaTransaction.OrderId)).AsInt32().NotNullable()
            .WithColumn(nameof(IntesaTransaction.Oid)).AsString(100).Nullable()
            .WithColumn(nameof(IntesaTransaction.AuthCode)).AsString(100).Nullable()
            .WithColumn(nameof(IntesaTransaction.Response)).AsString(400).Nullable()
            .WithColumn(nameof(IntesaTransaction.ProcReturnCode)).AsString(100).Nullable()
            .WithColumn(nameof(IntesaTransaction.TrxDate)).AsString(100).Nullable()
            .WithColumn(nameof(IntesaTransaction.MdStatus)).AsString(100).Nullable()
            .WithColumn(nameof(IntesaTransaction.TransId)).AsString(100).Nullable()
            .WithColumn(nameof(IntesaTransaction.HostRefNum)).AsString(100).Nullable()
            .WithColumn(nameof(IntesaTransaction.MaskedPan)).AsString(100).Nullable()
            .WithColumn(nameof(IntesaTransaction.CardBrand)).AsString(100).Nullable()
            .WithColumn(nameof(IntesaTransaction.Amount)).AsString(100).Nullable()
            .WithColumn(nameof(IntesaTransaction.Currency)).AsString(100).Nullable();
    }

    #endregion
}
