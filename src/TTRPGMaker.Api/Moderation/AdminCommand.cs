using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Data;

namespace TTRPGMaker.Api.Moderation;

/// <summary>
/// The only way to make someone an admin: run the API with
///   dotnet run --project src/TTRPGMaker.Api -- admin grant USERNAME
///   dotnet run --project src/TTRPGMaker.Api -- admin revoke USERNAME
///   dotnet run --project src/TTRPGMaker.Api -- admin list
/// It changes the database the API is configured for, prints the result and
/// exits without starting the web server. There's deliberately no endpoint.
/// </summary>
public static class AdminCommand
{
    /// <summary>True if the arguments were an admin command (and it ran); the caller then exits.</summary>
    public static async Task<bool> TryRun(WebApplication app, string[] args)
    {
        if (args.Length == 0 || args[0] != "admin")
        {
            return false;
        }

        Environment.ExitCode = await Run(app, args);
        return true;
    }

    private static async Task<int> Run(WebApplication app, string[] args)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TTRPGMakerDbContext>();

        if (args is ["admin", "list"])
        {
            var admins = await db.Users.Where(u => u.IsAdmin).OrderBy(u => u.Username).Select(u => u.Username).ToListAsync();
            Console.WriteLine(admins.Count == 0 ? "There are no admins." : "Admins: " + string.Join(", ", admins));
            return 0;
        }

        if (args is not ["admin", "grant" or "revoke", var username])
        {
            Console.Error.WriteLine("Usage: admin grant USERNAME | admin revoke USERNAME | admin list");
            return 2;
        }

        var grant = args[1] == "grant";
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == username);
        if (user is null)
        {
            Console.Error.WriteLine($"There's no user named '{username}' (usernames are case-sensitive).");
            return 1;
        }

        if (user.IsAdmin == grant)
        {
            Console.WriteLine(grant ? $"'{username}' is already an admin." : $"'{username}' isn't an admin.");
            return 0;
        }

        user.IsAdmin = grant;
        await db.SaveChangesAsync();
        Console.WriteLine(grant ? $"'{username}' is now an admin." : $"'{username}' is no longer an admin.");
        return 0;
    }
}
