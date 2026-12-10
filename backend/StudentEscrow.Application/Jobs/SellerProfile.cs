using System.Globalization;

namespace StudentEscrow.Application.Jobs;

// GĐ 8 (plan 6): what a Buyer sees about a Seller before picking an offer. Counts come from verified chain states, not from what the Seller says.
// Not the risk score, which stays Admin-only.
public sealed record SellerRecentOrder(string? Category, string? ProductType, string State, string AmountWei);

public sealed record SellerProfileResponse(string FullName, DateTimeOffset MemberSince, bool KycVerified, int Orders, int Completed, int Disputed,
    int Refunded, int Cancelled, int Active, int? CompletionPercent, string CompletedVolumeWei, IReadOnlyList<SellerRecentOrder> Recent);

public static class SellerStats
{
    public const int RecentCount = 5;
    private static readonly string[] Running = ["Created", "Accepted", "Funded", "Delivered", "Disputed"];

    // One row per order the person sold on the current chain. Disputed counts every order that reached a dispute, settled or not.
    public static SellerProfileResponse Build(string fullName, DateTimeOffset memberSince, bool kycVerified,
        IReadOnlyList<(string State, bool Disputed, string AmountWei, string? Category, string? ProductType, DateTimeOffset CreatedAt)> orders)
    {
        var completed = orders.Count(order => order.State == "Completed");
        var resolved = orders.Count(order => order.State == "Resolved");
        var refunded = orders.Count(order => order.State == "Refunded");
        // Finished with money changing hands: completed, ruled on, or refunded after a missed deadline. Cancelled orders never held money.
        var finished = completed + resolved + refunded;
        var volume = orders.Where(order => order.State == "Completed")
            .Aggregate(System.Numerics.BigInteger.Zero, (sum, order) => sum + System.Numerics.BigInteger.Parse(order.AmountWei, CultureInfo.InvariantCulture));
        return new(fullName, memberSince, kycVerified, orders.Count, completed, orders.Count(order => order.Disputed || order.State is "Disputed" or "Resolved"),
            refunded, orders.Count(order => order.State == "Cancelled"), orders.Count(order => Running.Contains(order.State)),
            finished == 0 ? null : (int)Math.Round(100.0 * completed / finished), volume.ToString(CultureInfo.InvariantCulture),
            orders.Where(order => order.State is "Completed" or "Resolved" or "Refunded").OrderByDescending(order => order.CreatedAt).Take(RecentCount)
                .Select(order => new SellerRecentOrder(order.Category, order.ProductType, order.State, order.AmountWei)).ToList());
    }
}
