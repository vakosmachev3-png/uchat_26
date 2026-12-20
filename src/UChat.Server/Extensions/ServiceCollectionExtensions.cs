using Microsoft.AspNetCore.Mvc;
using UChat.Data;
using UChat.Security;
using UChat.Server.Auth;
using UChat.Server.Contracts;
using UChat.Server.Realtime;
using UChat.Server.Storage;

namespace UChat.Server.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddUChatServer(this IServiceCollection services)
    {
        services.AddControllers()
            .ConfigureApiBehaviorOptions(options =>
            {
                options.InvalidModelStateResponseFactory = context =>
                {
                    var firstError = context.ModelState.Values
                        .SelectMany(v => v.Errors)
                        .Select(e => e.ErrorMessage)
                        .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m))
                        ?? "The request payload is invalid";

                    return ApiErrorResults.BadRequest("validation_error", firstError);
                };
            });

        services.AddHealthChecks();

        services.AddSingleton<IAvatarStorage, AvatarStorage>();
        services.AddSingleton<IAttachmentStorage, AttachmentStorage>();
        services.AddSingleton<SqliteChatRepository>();
        services.AddSingleton<IUserRepository>(sp => sp.GetRequiredService<SqliteChatRepository>());
        services.AddSingleton<IMessageRepository>(sp => sp.GetRequiredService<SqliteChatRepository>());
        services.AddSingleton<IContactRepository>(sp => sp.GetRequiredService<SqliteChatRepository>());
        services.AddSingleton<IRoomRepository>(sp => sp.GetRequiredService<SqliteChatRepository>());

        services.AddSingleton(TimeProvider.System);

        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<ISessionService, SessionService>();
        services.AddSingleton<IFileValidator, FileValidator>();
        services.AddSingleton<IContactIdentifierValidator, ContactIdentifierValidator>();
        services.AddSingleton<IRoomAccessPolicy, RoomAccessPolicy>();
        services.AddSingleton<ISqlLikeEscaper, SqlLikeEscaper>();
        services.AddSingleton<IFileStorageService, FileStorageService>();

        services.AddScoped<CurrentUserContext>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUserContext>());

        services.AddSignalR();
        services.AddSingleton<HubConnectionTracker>();
        services.AddSingleton<IMessageNotifier, SignalRMessageNotifier>();

        return services;
    }
}
