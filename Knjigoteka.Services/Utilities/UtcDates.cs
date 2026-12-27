namespace Knjigoteka.Services.Utilities
{
    public static class UtcDates
    {
        // Postgres accepts only UTC. A date sent without a time zone is taken to be UTC already.
        public static DateTime AsUtc(this DateTime date) =>
            date.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(date, DateTimeKind.Utc)
                : date.ToUniversalTime();
    }
}
