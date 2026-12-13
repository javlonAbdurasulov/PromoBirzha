using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace PromoBirzha.Infrastructure.Persistence;

/// <summary>Свой SQL через соединение EF: тот же пул и та же строка подключения. Ввод — только параметрами.</summary>
internal static class SqlReader
{
    public static async Task<List<T>> ReadRowsAsync<T>(
        this AppDbContext db,
        string sql,
        NpgsqlParameter[] parameters,
        Func<DbDataReader, T> map,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddRange(parameters);

            var result = new List<T>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                result.Add(map(reader));
            }

            return result;
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }

    public static int Int(this DbDataReader reader, string column) => reader.GetInt32(reader.GetOrdinal(column));

    public static long Long(this DbDataReader reader, string column) => reader.GetInt64(reader.GetOrdinal(column));

    public static Guid Id(this DbDataReader reader, string column) => reader.GetFieldValue<Guid>(reader.GetOrdinal(column));

    public static double? DoubleOrNull(this DbDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);
    }
}
