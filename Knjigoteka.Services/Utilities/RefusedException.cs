namespace Knjigoteka.Services.Utilities
{
    /// <summary>A rule says no. The API answers 400 with the message, so it must be one a person can read.</summary>
    public class RefusedException(string message) : Exception(message);
}
