using System.ComponentModel.DataAnnotations;

namespace StudentEscrow.Application.Jobs;

// Jobs section of appsettings. Development turns on minute durations and a short open period so the flow can be tried in one sitting.
public sealed class JobSettings
{
    // How long a request stays open for offers. 7 days by default.
    public int OpenMinutes { get; set; } = 7 * 24 * 60;
    // Lets a request count its durations in minutes instead of days.
    public bool AllowMinutes { get; set; }
}

public static class JobUnits
{
    public const string Days = "days";
    public const string Minutes = "minutes";
    public static long Seconds(string unit) => unit == Minutes ? 60 : 86_400;
}

public static class JobLimits
{
    // Prices are whole hundreds so the 1% fee is a whole number of đồng (plan 4.2).
    public const long PriceStepVnd = 100;
    public const long MinPriceVnd = 1_000;
    public const long MaxPriceVnd = 10_000_000;
    public const int MaxDays = 90;
    public const int MaxReviewDays = 14;
    // Minute mode is for trying the flow, so it stays within a working day.
    public const int MaxMinutes = 600;
    public const int MaxOpenPosts = 10;
    public const int PageSize = 20;
    // The draft's description is the title, a blank line and this text; together they stay within OrderDraft's 4,000.
    public const int TitleLength = 120;
    public const int DescriptionLength = 3800;
    public const int MessageLength = 2000;
}

public sealed class CreateJobRequest
{
    [Required, StringLength(JobLimits.TitleLength)] public string Title { get; init; } = "";
    [Required, StringLength(JobLimits.DescriptionLength)] public string Description { get; init; } = "";
    [Required, StringLength(4000)] public string AcceptanceCriteria { get; init; } = "";
    [StringLength(16)] public string? ProductType { get; init; }
    [Required, StringLength(32)] public string Category { get; init; } = "";
    public long? BudgetVnd { get; init; }
    public int Duration { get; init; }
    public int ReviewDuration { get; init; }
    [StringLength(16)] public string? DurationUnit { get; init; }
}

public sealed class SubmitOfferRequest
{
    public long PriceVnd { get; init; }
    public int Duration { get; init; }
    [StringLength(JobLimits.MessageLength)] public string? Message { get; init; }
}

// The price and time the Buyer saw, so an offer edited in the meantime is not picked by mistake.
public sealed class AcceptOfferRequest
{
    [Required, StringLength(32)] public string AcceptedTermsVersion { get; init; } = "";
    public long PriceVnd { get; init; }
    public int Duration { get; init; }
}

public sealed record JobSettingsResponse(bool AllowMinutes, int OpenMinutes);

public sealed record JobQuery(string? Search, string? ProductType, long? MaxBudgetVnd, int Skip);

// Price, time and message are shown only to the Buyer and to the Seller who sent the offer.
public sealed record OfferResponse(Guid Id, Guid JobPostId, string JobTitle, string JobStatus, string SellerName,
    long PriceVnd, int Duration, string DurationUnit, string Message, string Status, bool OverBudget,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid? DraftId);

public sealed record JobResponse(Guid Id, string Title, string Description, string AcceptanceCriteria, string ProductType, string Category,
    long? BudgetVnd, int Duration, int ReviewDuration, string DurationUnit, string Status, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    string BuyerName, bool Mine, int OfferCount, OfferResponse? MyOffer, Guid? DraftId,
    // All offers for the Buyer, only the caller's own for a Seller, none for anyone else.
    IReadOnlyList<OfferResponse> Offers);
