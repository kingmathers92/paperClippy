using Microsoft.Data.Sqlite;
using PaperClippy.Infrastructure.Persistence;

namespace PaperClippy.Infrastructure.Tests.Support;

/// <summary>Direct SQL for tests that need to look behind the repository (or deliberately break the database).</summary>
public static class Raw
{
    public static async Task<long> CountAsync(SqliteDatabase db, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    public static async Task ExecAsync(SqliteDatabase db, string sql)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
