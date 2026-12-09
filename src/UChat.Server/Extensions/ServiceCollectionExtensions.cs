namespace UChat.Server.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddUChatServer(this IServiceCollection services)
    {
        services.AddControllers();
        services.AddHealthChecks();

        return services;
    }
}