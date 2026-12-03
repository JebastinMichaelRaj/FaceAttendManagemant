using System.Data;
using Microsoft.Data.SqlClient;
using FaceAttend.Services;

namespace FaceAttend.Data;

/// <summary>
/// The ONLY place that touches ADO.NET. Every call executes a stored procedure
/// (CommandType.StoredProcedure) with typed parameters - no inline SQL anywhere.
/// </summary>
public interface IDbHelper
{
    Task<List<T>> QueryAsync<T>(string procedure, Func<SqlDataReader, T> map, params SqlParameter[] parameters);
    Task<T?> QuerySingleAsync<T>(string procedure, Func<SqlDataReader, T> map, params SqlParameter[] parameters) where T : class;
    Task<int> ExecuteAsync(string procedure, params SqlParameter[] parameters);
    Task<T?> ScalarAsync<T>(string procedure, params SqlParameter[] parameters);
    /// <summary>For procedures returning several result sets; the callback advances with NextResultAsync.</summary>
    Task<T> QueryMultipleAsync<T>(string procedure, Func<SqlDataReader, Task<T>> read, params SqlParameter[] parameters);
}

public sealed class DbHelper : IDbHelper
{
    private readonly string _connectionString;
    private readonly ILogger<DbHelper> _log;
    private const int CommandTimeoutSeconds = 30;

    public DbHelper(IConfiguration config, ILogger<DbHelper> log)
    {
        _connectionString = config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is missing in appsettings.json");
        _log = log;
    }

    public static SqlParameter P(string name, object? value) =>
        new(name.StartsWith('@') ? name : "@" + name, value ?? DBNull.Value);

    public static SqlParameter Binary(string name, byte[] value) =>
        new(name.StartsWith('@') ? name : "@" + name, SqlDbType.VarBinary, value.Length) { Value = value };

    public async Task<List<T>> QueryAsync<T>(string procedure, Func<SqlDataReader, T> map, params SqlParameter[] parameters) =>
        await RunAsync(procedure, parameters, async cmd =>
        {
            var list = new List<T>();
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(map(r));
            return list;
        });

    public async Task<T?> QuerySingleAsync<T>(string procedure, Func<SqlDataReader, T> map, params SqlParameter[] parameters) where T : class =>
        await RunAsync(procedure, parameters, async cmd =>
        {
            await using var r = await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow);
            return await r.ReadAsync() ? map(r) : null;
        });

    public async Task<int> ExecuteAsync(string procedure, params SqlParameter[] parameters) =>
        await RunAsync(procedure, parameters, cmd => cmd.ExecuteNonQueryAsync());

    public async Task<T?> ScalarAsync<T>(string procedure, params SqlParameter[] parameters) =>
        await RunAsync(procedure, parameters, async cmd =>
        {
            var o = await cmd.ExecuteScalarAsync();
            if (o is null || o is DBNull) return default;
            var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            return (T)Convert.ChangeType(o, target);
        });

    public async Task<T> QueryMultipleAsync<T>(string procedure, Func<SqlDataReader, Task<T>> read, params SqlParameter[] parameters) =>
        await RunAsync(procedure, parameters, async cmd =>
        {
            await using var r = await cmd.ExecuteReaderAsync();
            return await read(r);
        });

    // ------------------------------------------------------------------ core
    private async Task<T> RunAsync<T>(string procedure, SqlParameter[] parameters, Func<SqlCommand, Task<T>> action)
    {
        try
        {
            await using var conn = await OpenWithRetryAsync();
            await using var cmd = new SqlCommand(procedure, conn)
            {
                CommandType = CommandType.StoredProcedure,
                CommandTimeout = CommandTimeoutSeconds
            };
            // parameters may be reused only once per command
            foreach (var p in parameters) cmd.Parameters.Add(Clone(p));
            return await action(cmd);
        }
        catch (SqlException ex)
        {
            throw Translate(procedure, ex);
        }
    }

    private static SqlParameter Clone(SqlParameter p)
    {
        var c = new SqlParameter(p.ParameterName, p.Value ?? DBNull.Value);
        if (p.SqlDbType == SqlDbType.VarBinary) { c.SqlDbType = SqlDbType.VarBinary; c.Size = p.Size; }
        return c;
    }

    /// <summary>Connection opening is retried (transient network / failover); command execution is never retried (writes!).</summary>
    private async Task<SqlConnection> OpenWithRetryAsync()
    {
        const int attempts = 3;
        for (var i = 1; ; i++)
        {
            var conn = new SqlConnection(_connectionString);
            try { await conn.OpenAsync(); return conn; }
            catch (SqlException ex) when (i < attempts && IsTransient(ex))
            {
                await conn.DisposeAsync();
                _log.LogWarning(ex, "SQL connection attempt {Attempt}/{Max} failed; retrying", i, attempts);
                await Task.Delay(TimeSpan.FromMilliseconds(300 * i));
            }
            catch { await conn.DisposeAsync(); throw; }
        }
    }

    private static bool IsTransient(SqlException ex) =>
        ex.Number is -2 or -1 or 2 or 53 or 64 or 233 or 10053 or 10054 or 10060 or 40197 or 40501 or 40613 or 49918 or 49919 or 49920;

    private AppException Translate(string procedure, SqlException ex)
    {
        switch (ex.Number)
        {
            case 50001: return new AppException(ex.Message, ErrorKind.Conflict, ex);
            case 50002: return new AppException(ex.Message, ErrorKind.NotFound, ex);
            case 50003: return new AppException(ex.Message, ErrorKind.Rule, ex);
            case 50004: return new AppException(ex.Message, ErrorKind.Locked, ex);
            case 2601 or 2627: return new AppException("That record already exists (duplicate value).", ErrorKind.Conflict, ex);
            case 547: return new AppException("The record is referenced by other data and cannot be changed or removed.", ErrorKind.Rule, ex);
        }
        if (ex.Number is 4060 or 18456 || IsTransient(ex) || ex.Number == 208 || ex.Number == 2812)
        {
            // 208 / 2812 = object or procedure missing -> database scripts not executed
            _log.LogError(ex, "Database unavailable or not initialised while running {Procedure}", procedure);
            var hint = ex.Number is 208 or 2812
                ? "The database objects are missing. Run the scripts in the /Database folder (01, 02)."
                : "The database is currently unreachable. Check the SQL Server connection and try again.";
            return new DatabaseUnavailableException(hint, ex);
        }
        _log.LogError(ex, "Unexpected SQL error {Number} in {Procedure}", ex.Number, procedure);
        return new AppException("A database error occurred. Please try again or contact the administrator.", ErrorKind.Unavailable, ex);
    }
}
