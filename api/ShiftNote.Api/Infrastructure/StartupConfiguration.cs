using MySqlConnector;
using ShiftNote.Api.Auth;

namespace ShiftNote.Api.Infrastructure;

public static class StartupConfiguration
{
    public static void Validate(IConfiguration configuration)
    {
        JwtOptions.FromConfiguration(configuration);
        RequireConnectionString(configuration);
    }

    public static string RequireConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Не задана строка подключения ConnectionStrings:Default (user-secrets или переменная окружения ConnectionStrings__Default).");

        MySqlConnectionStringBuilder builder;
        try
        {
            builder = new MySqlConnectionStringBuilder(connectionString);
        }
        catch (Exception)
        {
            // Парсер может вернуть фрагменты строки подключения в тексте ошибки — наружу только общее сообщение.
            throw new InvalidOperationException("ConnectionStrings:Default имеет некорректный формат (user-secrets или ConnectionStrings__Default).");
        }

        if (string.IsNullOrWhiteSpace(builder.Server) || string.IsNullOrWhiteSpace(builder.Database))
            throw new InvalidOperationException("ConnectionStrings:Default должна задавать Server и Database.");

        return connectionString;
    }
}
