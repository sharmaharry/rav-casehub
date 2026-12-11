using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CaseHub.Infrastructure.Data;

/// <summary>
/// Forces every MySQL session to UTC so DEFAULT/ON UPDATE CURRENT_TIMESTAMP(6)
/// columns agree with DateTime.UtcNow written by the application.
/// </summary>
public sealed class UtcSessionInterceptor : DbConnectionInterceptor
{
    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SET time_zone = '+00:00'";
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SET time_zone = '+00:00'";
        cmd.ExecuteNonQuery();
    }
}
