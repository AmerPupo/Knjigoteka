namespace Knjigoteka.EmailService;

public static class Settings
{
    public static string Required(this IConfiguration config, string name) => config[name] is { Length: > 0 } value
        ? value
        : throw new InvalidOperationException($"{name} is not set.");
}
