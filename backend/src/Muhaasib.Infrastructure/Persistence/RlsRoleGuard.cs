using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Muhaasib.Infrastructure.Persistence;

public class RlsRoleGuard : IHostedService
{
    private readonly IConfiguration _configuration;

    public RlsRoleGuard(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var connectionStrings = new[]
        {
            ("Default", _configuration.GetConnectionString("Default")),
            ("Reporting", _configuration.GetConnectionString("Reporting"))
        };

        var checkedStrings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, connectionString) in connectionStrings)
        {
            if (string.IsNullOrWhiteSpace(connectionString) || !checkedStrings.Add(connectionString))
            {
                continue;
            }

            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken);

            await using var cmd = new NpgsqlCommand(
                "SELECT rolsuper, rolbypassrls FROM pg_roles WHERE rolname = current_user", conn);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);

            if (await reader.ReadAsync(cancellationToken))
            {
                var isSuperuser = reader.GetBoolean(0);
                var bypassRls = reader.GetBoolean(1);

                if (isSuperuser || bypassRls)
                {
                    throw new InvalidOperationException(
                        $"Refusing to start: the database role for ConnectionStrings:{name} bypasses row level security.");
                }
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
