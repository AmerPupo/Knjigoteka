namespace Knjigoteka.Model.Responses
{
    /// <summary>A customer's active points. Blocked is worked out from them each time.</summary>
    public record PenaltyPointsResponse(bool IsBlocked, List<PenaltyPointResponse> Items);

    public record PenaltyPointResponse(int Id, string Reason, DateTime CreatedAt, DateTime EndsAt);
}
