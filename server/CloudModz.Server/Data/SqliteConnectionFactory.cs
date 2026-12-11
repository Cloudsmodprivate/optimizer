using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Data;

/// <summary>
/// Fábrica de conexiones SQLite. Cada operación abre su propia conexión, aplica
/// <c>PRAGMA journal_mode=WAL</c>, <c>PRAGMA busy_timeout=5000</c> y <c>PRAGMA foreign_keys=ON</c>, y la cierra
/// al terminar: nunca se comparte una conexión estática entre peticiones.
/// </summary>
public sealed class SqliteConnectionFactory
{
    public SqliteConnectionFactory(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
            throw new ArgumentException("La ruta de la base de datos no puede estar vacía.", nameof(databasePath));

        DatabasePath = Path.GetFullPath(databasePath);
    }

    public string DatabasePath { get; }

    public string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Private,
        Pooling = true,
        DefaultTimeout = 10
    }.ToString();

    /// <summary>Abre una conexión ya configurada (WAL + busy_timeout + FKs). El llamador la cierra.</summary>
    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);

        var connection = new SqliteConnection(ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;";
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Ejecuta un bloque dentro de una transacción de escritura y hace Commit solo si termina bien.</summary>
    public async Task<T> InTransactionAsync<T>(Func<SqliteConnection, SqliteTransaction, CancellationToken, Task<T>> work, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await work(connection, transaction, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch
        {
            // Si ya se hizo Commit (no es el caso aquí), el rollback es inofensivo.
            try { await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false); } catch (InvalidOperationException) { }
            throw;
        }
    }

    /// <summary>Ejecuta un bloque de lectura sobre una conexión propia.</summary>
    public async Task<T> QueryAsync<T>(Func<SqliteConnection, CancellationToken, Task<T>> work, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        return await work(connection, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ejecuta un bloque de escritura (sin transacción explícita) sobre una conexión propia.</summary>
    public async Task ExecuteAsync(Func<SqliteConnection, CancellationToken, Task> work, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await work(connection, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Helpers de comandos preparados para reducir duplicación sin pérdida de parámetros tipados.</summary>
public static class SqliteExtensions
{
    public static SqliteCommand Command(this SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        return command;
    }

    public static SqliteCommand Add(this SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    public static async Task<int> RunAsync(this SqliteCommand command, CancellationToken cancellationToken = default) =>
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

    public static async Task<T?> ScalarAsync<T>(this SqliteCommand command, CancellationToken cancellationToken = default)
    {
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null or DBNull ? default : (T)Convert.ChangeType(value, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }

    public static async Task<string?> ScalarStringAsync(this SqliteCommand command, CancellationToken cancellationToken = default) =>
        await command.ScalarAsync<string>(cancellationToken).ConfigureAwait(false);

    public static async Task<long> ScalarLongAsync(this SqliteCommand command, CancellationToken cancellationToken = default) =>
        await command.ScalarAsync<long>(cancellationToken).ConfigureAwait(false);
}

/// <summary>Traducción de errores de SQLite con restricciones a códigos de la API.</summary>
public static class SqliteErrors
{
    /// <summary>Detecta violaciones de UNIQUE/PRIMARY KEY (carreras entre comprobación e inserción).</summary>
    public static bool IsUniqueViolation(this Exception exception, string? columnHint = null)
    {
        var error = exception switch
        {
            SqliteException sqlite => sqlite,
            _ when exception.InnerException is SqliteException inner => inner,
            _ => null
        };

        if (error is null || error.SqliteErrorCode != 19) return false; // SQLITE_CONSTRAINT
        return columnHint is null || error.Message.Contains(columnHint, StringComparison.OrdinalIgnoreCase);
    }
}
