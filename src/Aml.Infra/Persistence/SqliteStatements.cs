using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Infra.Persistence;

internal static class SqliteStatements
{
    private const int UniqueViolation = 2067, PrimaryKeyViolation = 1555;

    extension(SqliteDatabase db)
    {
        public async Task<T?> OneAsync<T>(string statement, object? args, CancellationToken ct)
        {
            await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
            return await c.QuerySingleOrDefaultAsync<T>(new CommandDefinition(db.Sql[statement], args, cancellationToken: ct)).ConfigureAwait(false);
        }

        public async Task<List<T>> AllAsync<T>(string statement, object? args, CancellationToken ct)
        {
            await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
            return [.. await c.QueryAsync<T>(new CommandDefinition(db.Sql[statement], args, cancellationToken: ct)).ConfigureAwait(false)];
        }

        public Task<int> ChangeAsync(string statement, object args, CancellationToken ct) => db.WriteAsync(tx => tx.ExecuteAsync(db.Sql[statement], args, ct), ct);
    }

    extension(SqliteTransaction tx)
    {
        public Task<int> ExecuteAsync(string sql, object? args, CancellationToken ct) =>
            tx.Connection!.ExecuteAsync(new CommandDefinition(sql, args, tx, cancellationToken: ct));

        public async Task<bool> InsertsAsync(string sql, object args, CancellationToken ct)
        {
            try
            {
                await tx.ExecuteAsync(sql, args, ct).ConfigureAwait(false);
                return true;
            }
            catch (SqliteException e) when (e.SqliteExtendedErrorCode is UniqueViolation or PrimaryKeyViolation)
            {
                return false;
            }
        }

        public async Task<List<T>> AllAsync<T>(string sql, object args, CancellationToken ct) =>
            [.. await tx.Connection!.QueryAsync<T>(new CommandDefinition(sql, args, tx, cancellationToken: ct)).ConfigureAwait(false)];
    }
}
